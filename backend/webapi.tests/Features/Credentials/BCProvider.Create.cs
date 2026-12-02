namespace PidpTests.Features.Credentials;

using FakeItEasy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Graph.Models;
using NodaTime;
using Xunit;

using static Pidp.Features.Credentials.BCProviderCreate;
using Pidp.Infrastructure.Auth;
using Pidp.Infrastructure.HttpClients.BCProvider;
using Pidp.Infrastructure.HttpClients.Keycloak;
using Pidp.Infrastructure.HttpClients.Mail;
using Pidp.Infrastructure.HttpClients.Plr;
using Pidp.Infrastructure.Services;
using Pidp.Models;
using Pidp.Models.Lookups;
using PidpTests.TestingExtensions;

public class BcProviderCreateTests : InMemoryDbTest
{
    [Theory]
    [MemberData(nameof(LicenceTestCases))]
    public async Task CreateBCProvider_VaryingLicenceStatus_ProviderCreatedMatchingFlags(PlrStandingsDigest plrStanding, bool expectedMd, bool expectedRnp)
    {
        var expectedInput = Guid.NewGuid().ToString();
        var expectedHpdid = "AnHpdid1123123";
        var expectedNewUserId = Guid.NewGuid();
        var party = this.CreateEligibleParty(expectedHpdid);

        NewUserRepresentation? capturedNewUser = null;
        var bcProviderClient = A.Fake<IBCProviderClient>();
        A.CallTo(() => bcProviderClient.CreateBCProviderAccountWithDetails(A<NewUserRepresentation>._))
            .Invokes(i => capturedNewUser = i.GetArgument<NewUserRepresentation>(0))
            .Returns(new BCProviderCreationResult(new User { UserPrincipalName = "aname" }, "aname", null));

        var plrClient = A.Fake<IPlrClient>()
            .ReturningAStandingsDigest(plrStanding);

        UserRepresentation? capturedNewKeycloakUser = null;
        var keycloakClient = A.Fake<IKeycloakAdministrationClient>();
        A.CallTo(() => keycloakClient.CreateUser(A<UserRepresentation>._))
            .Invokes(i => capturedNewKeycloakUser = i.GetArgument<UserRepresentation>(0))
            .Returns(expectedNewUserId);
        A.CallTo(() => keycloakClient.UpdateUser(expectedNewUserId, A<Action<UserRepresentation>>._))
            .Returns(true);

        var handler = this.MockDependenciesFor<CommandHandler>(bcProviderClient, plrClient, keycloakClient);

        var result = await handler.HandleAsync(new Command { PartyId = party.Id, Password = expectedInput });

        Assert.True(result.IsSuccess);
        Assert.Equal("aname", result.Value);

        Assert.NotNull(capturedNewUser);
        Assert.Equal(party.Cpn, capturedNewUser.Cpn);
        Assert.Equal(party.FirstName, capturedNewUser.FirstName);
        Assert.Equal(party.LastName, capturedNewUser.LastName);
        Assert.Equal(expectedHpdid, capturedNewUser.Hpdid);
        Assert.Equal(expectedMd, capturedNewUser.IsMd);
        Assert.False(capturedNewUser.IsMoa);
        Assert.Equal(expectedRnp, capturedNewUser.IsRnp);
        Assert.Equal(party.Email, capturedNewUser.PidpEmail);
        Assert.Equal(party.OpId, capturedNewUser.OpId);
        Assert.Equal(expectedInput, capturedNewUser.Password);

        Assert.NotNull(capturedNewKeycloakUser);
        Assert.True(capturedNewKeycloakUser.Enabled);
        Assert.Equal(party.FirstName, capturedNewKeycloakUser.FirstName);
        Assert.Equal(party.LastName, capturedNewKeycloakUser.LastName);

        Assert.Single(party.Credentials, credential => credential.IdentityProvider == IdentityProviders.BCProvider);
        Assert.Equal(expectedNewUserId, party.Credentials.Single(credential => credential.IdentityProvider == IdentityProviders.BCProvider).UserId);

        var createdEvent = await this.TestDb.BusinessEvents.OfType<BCProviderCreated>().SingleAsync();
        Assert.Equal(party.Id, createdEvent.PartyId);
        Assert.Contains("aname", createdEvent.Description);
    }

    [Fact]
    public async Task CreateBCProvider_EntraCreationFails_PersistsBusinessEventWithGraphDetails()
    {
        var party = this.CreateEligibleParty();

        var bcProviderClient = A.Fake<IBCProviderClient>();
        A.CallTo(() => bcProviderClient.CreateBCProviderAccountWithDetails(A<NewUserRepresentation>._))
            .Returns(new BCProviderCreationResult(
                null,
                "partyfirst.partylast@bcprovider.ca",
                "ODataError (HTTP 400, Code: Request_BadRequest): Password complexity requirements not met."));

        var plrClient = A.Fake<IPlrClient>().ReturningAStandingsDigest(PlrStandingsDigest.FromEmpty());
        var handler = this.MockDependenciesFor<CommandHandler>(bcProviderClient, plrClient);

        var result = await handler.HandleAsync(new Command { PartyId = party.Id, Password = Guid.NewGuid().ToString() });

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(this.TestDb.Credentials, c => c.PartyId == party.Id && c.IdentityProvider == IdentityProviders.BCProvider);

        var failureEvent = await this.TestDb.BusinessEvents.OfType<BCProviderCreationFailed>().SingleAsync();
        Assert.Equal(party.Id, failureEvent.PartyId);
        Assert.Equal(LogLevel.Error, failureEvent.Severity);
        Assert.Contains("stage 'Entra'", failureEvent.Description);
        Assert.Contains("partyfirst.partylast@bcprovider.ca", failureEvent.Description);
        Assert.Contains("Request_BadRequest", failureEvent.Description);
    }

    [Fact]
    public async Task CreateBCProvider_KeycloakCreationFails_LeavesEntraUserUntouchedAndPersistsBusinessEvent()
    {
        var party = this.CreateEligibleParty();
        const string createdUpn = "test.user@bcprovider.ca";

        var bcProviderClient = A.Fake<IBCProviderClient>();
        A.CallTo(() => bcProviderClient.CreateBCProviderAccountWithDetails(A<NewUserRepresentation>._))
            .Returns(new BCProviderCreationResult(new User { UserPrincipalName = createdUpn }, createdUpn, null));

        var plrClient = A.Fake<IPlrClient>().ReturningAStandingsDigest(PlrStandingsDigest.FromEmpty());

        var keycloakClient = A.Fake<IKeycloakAdministrationClient>();
        A.CallTo(() => keycloakClient.CreateUser(A<UserRepresentation>._))
            .Returns((Guid?)null);

        var handler = this.MockDependenciesFor<CommandHandler>(bcProviderClient, plrClient, keycloakClient);

        var result = await handler.HandleAsync(new Command { PartyId = party.Id, Password = Guid.NewGuid().ToString() });

        Assert.False(result.IsSuccess);
        A.CallTo(() => bcProviderClient.DeleteBCProviderAccount(A<string>._)).MustNotHaveHappened();
        Assert.DoesNotContain(this.TestDb.Credentials, c => c.PartyId == party.Id && c.IdentityProvider == IdentityProviders.BCProvider);

        var failureEvent = await this.TestDb.BusinessEvents.OfType<BCProviderCreationFailed>().SingleAsync();
        Assert.Equal(party.Id, failureEvent.PartyId);
        Assert.Equal(LogLevel.Error, failureEvent.Severity);
        Assert.Contains("stage 'Keycloak'", failureEvent.Description);
        Assert.Contains(createdUpn, failureEvent.Description);
        Assert.Contains("left in place for admin review/cleanup", failureEvent.Description);
    }

    [Fact]
    public async Task CreateBCProvider_MailServerUnavailable_StillSucceedsAndLogsWarningBusinessEvent()
    {
        var party = this.CreateEligibleParty();
        var expectedNewUserId = Guid.NewGuid();
        const string createdUpn = "test.user@bcprovider.ca";

        var bcProviderClient = A.Fake<IBCProviderClient>();
        A.CallTo(() => bcProviderClient.CreateBCProviderAccountWithDetails(A<NewUserRepresentation>._))
            .Returns(new BCProviderCreationResult(new User { UserPrincipalName = createdUpn }, createdUpn, null));

        var plrClient = A.Fake<IPlrClient>().ReturningAStandingsDigest(PlrStandingsDigest.FromEmpty());

        var keycloakClient = A.Fake<IKeycloakAdministrationClient>();
        A.CallTo(() => keycloakClient.CreateUser(A<UserRepresentation>._)).Returns(expectedNewUserId);
        A.CallTo(() => keycloakClient.UpdateUser(expectedNewUserId, A<Action<UserRepresentation>>._)).Returns(true);

        var emailService = A.Fake<IEmailService>();
        A.CallTo(() => emailService.TrySendAsync(A<Email>._))
            .Returns("SMTP send failed (OperationCanceledException): The operation was canceled.");

        var handler = this.MockDependenciesFor<CommandHandler>(bcProviderClient, plrClient, keycloakClient, emailService);

        var result = await handler.HandleAsync(new Command { PartyId = party.Id, Password = Guid.NewGuid().ToString() });

        // Account creation STILL succeeds so user sees their UPN and no retry is triggered
        Assert.True(result.IsSuccess);
        Assert.Equal(createdUpn, result.Value);
        Assert.Single(this.TestDb.Credentials, c => c.PartyId == party.Id && c.IdentityProvider == IdentityProviders.BCProvider);

        Assert.Single(this.TestDb.BusinessEvents.OfType<BCProviderCreated>());
        var emailWarning = await this.TestDb.BusinessEvents.OfType<BCProviderCreationFailed>().SingleAsync();
        Assert.Equal(LogLevel.Warning, emailWarning.Severity);
        Assert.Contains("stage 'ConfirmationEmail'", emailWarning.Description);
        Assert.Contains("SMTP send failed", emailWarning.Description);
    }

    [Fact]
    public async Task CreateBCProvider_UnhandledExceptionAfterEntraCreation_CatchesAndPersistsBusinessEvent()
    {
        var party = this.CreateEligibleParty();
        const string createdUpn = "test.user@bcprovider.ca";

        var bcProviderClient = A.Fake<IBCProviderClient>();
        A.CallTo(() => bcProviderClient.CreateBCProviderAccountWithDetails(A<NewUserRepresentation>._))
            .Returns(new BCProviderCreationResult(new User { UserPrincipalName = createdUpn }, createdUpn, null));

        var plrClient = A.Fake<IPlrClient>().ReturningAStandingsDigest(PlrStandingsDigest.FromEmpty());

        var keycloakClient = A.Fake<IKeycloakAdministrationClient>();
        A.CallTo(() => keycloakClient.CreateUser(A<UserRepresentation>._))
            .ThrowsAsync(new InvalidOperationException("Keycloak token endpoint unreachable"));

        var handler = this.MockDependenciesFor<CommandHandler>(bcProviderClient, plrClient, keycloakClient);

        var result = await handler.HandleAsync(new Command { PartyId = party.Id, Password = Guid.NewGuid().ToString() });

        Assert.False(result.IsSuccess);
        A.CallTo(() => bcProviderClient.DeleteBCProviderAccount(A<string>._)).MustNotHaveHappened();

        var failureEvent = await this.TestDb.BusinessEvents.OfType<BCProviderCreationFailed>().SingleAsync();
        Assert.Equal(party.Id, failureEvent.PartyId);
        Assert.Contains("stage 'Keycloak'", failureEvent.Description);
        Assert.Contains("InvalidOperationException: Keycloak token endpoint unreachable", failureEvent.Description);
        Assert.Contains(createdUpn, failureEvent.Description);
    }

    private Party CreateEligibleParty(string expectedHpdid = "AnHpdid1123123")
    {
        return this.TestDb.HasAParty(party =>
        {
            party.FirstName = "partyfirst";
            party.LastName = "partylast";
            party.Birthdate = LocalDate.FromDateTime(DateTime.Today);
            party.Email = "partyemail@testemail.com";
            party.Phone = "5555545555";
            party.Cpn = "aCpnn";
            party.Credentials.Add(new Credential
            {
                IdentityProvider = IdentityProviders.BCServicesCard,
                IdpId = expectedHpdid,
                UserId = Guid.NewGuid()
            });
            party.AccessRequests.Add(new AccessRequest
            {
                AccessTypeCode = AccessTypeCode.UserAccessAgreement,
                RequestedOn = Instant.FromDateTimeOffset(DateTimeOffset.Now)
            });
            party.OpId = "anOpId12345";
        });
    }

    public static IEnumerable<object[]> LicenceTestCases()
    {
        yield return new object[] { PlrStandingsDigest.FromEmpty(), false, false };
        yield return new object[] { PlrStandingsDigest.FromError(), false, false };
        yield return new object[] { AMock.StandingsDigest(false, providerRoleType: ProviderRoleType.MedicalDoctor), false, false };
        yield return new object[] { AMock.StandingsDigest(false, providerRoleType: ProviderRoleType.RegisteredNursePractitioner), false, false };

        yield return new object[] { AMock.StandingsDigest(true, providerRoleType: ProviderRoleType.MedicalDoctor), true, false };
        yield return new object[] { AMock.StandingsDigest(true, providerRoleType: ProviderRoleType.RegisteredNursePractitioner), false, true };
        yield return new object[] { AMock.StandingsDigest((true, IdentifierType.PhysiciansAndSurgeons, ProviderRoleType.MedicalDoctor), (true, IdentifierType.Nurse, ProviderRoleType.RegisteredNursePractitioner)), true, true };
    }
}
