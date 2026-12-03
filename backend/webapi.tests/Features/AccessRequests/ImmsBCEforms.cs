namespace PidpTests.Features.AccessRequests;

using FakeItEasy;
using NodaTime;
using Xunit;

using Pidp.Features.AccessRequests;
using Pidp.Infrastructure.Auth;
using Pidp.Infrastructure.HttpClients.Keycloak;
using Pidp.Infrastructure.HttpClients.Plr;
using Pidp.Models;
using Pidp.Models.Lookups;
using PidpTests.TestingExtensions;

public class ImmsBCEformsTests : InMemoryDbTest
{
    [Theory]
    [MemberData(nameof(ImmsBCEformsIdentifierTypeTestData))]
    public async Task CreateImmsBCEformsEnrolment_ValidProfileWithVaryingLicence_MatchesAllowedTypes(IdentifierType identifierType, bool expected)
    {
        var party = this.TestDb.HasAParty(party =>
        {
            party.Email = "Email@email.com";
            party.Cpn = "Cpn";
            party.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard }];
        });
        var client = A.Fake<IPlrClient>()
            .ReturningAStandingsDigest(true, identifierType);
        var keycloak = A.Fake<IKeycloakAdministrationClient>()
            .ReturningTrueWhenAssigingClientRoles();
        var handler = this.MockDependenciesFor<ImmsBCEforms.CommandHandler>(client, keycloak);

        var result = await handler.HandleAsync(new ImmsBCEforms.Command { PartyId = party.Id });

        Assert.Equal(expected, result.IsSuccess);
        if (expected)
        {
            A.CallTo(() => keycloak.AssignAccessRoles(party.PrimaryUserId, MohKeycloakEnrolment.ImmsBCEforms)).MustHaveHappened();
            Assert.Contains(this.TestDb.AccessRequests, request => request.PartyId == party.Id
                && request.AccessTypeCode == AccessTypeCode.ImmsBCEforms);
        }
        else
        {
            keycloak.AssertNoRolesAssigned();
            Assert.DoesNotContain(this.TestDb.AccessRequests, request => request.PartyId == party.Id);
        }
    }

    public static TheoryData<IdentifierType, bool> ImmsBCEformsIdentifierTypeTestData()
    {
        var testData = new TheoryData<IdentifierType, bool>();

        foreach (var identifierType in TestData.AllIdentifierTypes)
        {
            testData.Add(identifierType, ImmsBCEforms.AllowedIdentifierTypes.Contains(identifierType));
        }

        return testData;
    }

    [Theory]
    [MemberData(nameof(EndorsementStandingTestData))]
    public async Task CreateImmsBCEformsEnrolment_NoCpn_UsesEndorsementStanding(PlrStandingsDigest endorsementDigest, bool expected)
    {
        var party = this.TestDb.HasAParty(party =>
        {
            party.Email = "Email@email.com";
            party.Cpn = null;
            party.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard }];
        });
        var endorser = this.TestDb.HasAParty(party => party.Cpn = "endorser-cpn");
        this.TestDb.Has(new Endorsement
        {
            Active = true,
            EndorsementRelationships =
            [
                new EndorsementRelationship { PartyId = party.Id },
                new EndorsementRelationship { PartyId = endorser.Id }
            ]
        });

        var client = A.Fake<IPlrClient>().ReturningAStandingsDigest(endorsementDigest);
        var keycloak = A.Fake<IKeycloakAdministrationClient>()
            .ReturningTrueWhenAssigingClientRoles();
        var handler = this.MockDependenciesFor<ImmsBCEforms.CommandHandler>(client, keycloak);

        var result = await handler.HandleAsync(new ImmsBCEforms.Command { PartyId = party.Id });

        Assert.Equal(expected, result.IsSuccess);
        A.CallTo(() => client.GetAggregateStandingsDigestAsync(An<IEnumerable<string?>>.That.IsSameSequenceAs(new[] { endorser.Cpn }))).MustHaveHappened();
        if (expected)
        {
            A.CallTo(() => keycloak.AssignAccessRoles(party.PrimaryUserId, MohKeycloakEnrolment.ImmsBCEforms)).MustHaveHappened();
            Assert.Contains(this.TestDb.AccessRequests, request => request.PartyId == party.Id
                && request.AccessTypeCode == AccessTypeCode.ImmsBCEforms);
        }
        else
        {
            keycloak.AssertNoRolesAssigned();
            Assert.DoesNotContain(this.TestDb.AccessRequests, request => request.PartyId == party.Id);
        }
    }

    public static TheoryData<PlrStandingsDigest, bool> EndorsementStandingTestData() => new()
    {
        { AMock.StandingsDigest(true, providerRoleType: ProviderRoleType.MedicalDoctor), true },
        { AMock.StandingsDigest(true, IdentifierType.Nurse), true },
        { AMock.StandingsDigest(true, IdentifierType.Midwife), true },
        { AMock.StandingsDigest(false, IdentifierType.Midwife), false },
        { AMock.StandingsDigest(true, IdentifierType.Pharmacist), false },
        { AMock.StandingsDigest(false, providerRoleType: ProviderRoleType.MedicalDoctor), false },
        { PlrStandingsDigest.FromEmpty(), false },
    };

    [Fact]
    public async Task CreateImmsBCEformsEnrolment_IneligibleLicenceEndorsedByMidwifeInGoodStanding_Success()
    {
        var party = this.TestDb.HasAParty(party =>
        {
            party.Email = "Email@email.com";
            party.Cpn = "party-cpn";
            party.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard }];
        });
        var midwife = this.TestDb.HasAParty(party => party.Cpn = "midwife-cpn");
        this.TestDb.Has(new Endorsement
        {
            Active = true,
            EndorsementRelationships =
            [
                new EndorsementRelationship { PartyId = party.Id },
                new EndorsementRelationship { PartyId = midwife.Id }
            ]
        });

        var client = A.Fake<IPlrClient>();
        A.CallTo(() => client.GetStandingsDigestAsync("party-cpn"))
            .Returns(AMock.StandingsDigest(true, IdentifierType.Pharmacist));
        A.CallTo(() => client.GetAggregateStandingsDigestAsync(An<IEnumerable<string?>>.That.IsSameSequenceAs(new[] { "midwife-cpn" })))
            .Returns(AMock.StandingsDigest(true, IdentifierType.Midwife));

        var keycloak = A.Fake<IKeycloakAdministrationClient>()
            .ReturningTrueWhenAssigingClientRoles();
        var handler = this.MockDependenciesFor<ImmsBCEforms.CommandHandler>(client, keycloak);

        var result = await handler.HandleAsync(new ImmsBCEforms.Command { PartyId = party.Id });

        Assert.True(result.IsSuccess);
        A.CallTo(() => keycloak.AssignAccessRoles(party.PrimaryUserId, MohKeycloakEnrolment.ImmsBCEforms)).MustHaveHappened();
        Assert.Contains(this.TestDb.AccessRequests, request => request.PartyId == party.Id
            && request.AccessTypeCode == AccessTypeCode.ImmsBCEforms);
    }

    [Fact]
    public async Task CreateImmsBCEformsEnrolment_AlreadyEnroled_Denied()
    {
        var party = this.TestDb.HasAParty(party =>
        {
            party.Email = "Email@email.com";
            party.Cpn = "Cpn";
            party.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard }];
            party.AccessRequests = [new AccessRequest { AccessTypeCode = AccessTypeCode.ImmsBCEforms, RequestedOn = Instant.FromUtc(2026, 1, 1, 0, 0) }];
        });
        var client = A.Fake<IPlrClient>()
            .ReturningAStandingsDigest(true, IdentifierType.PhysiciansAndSurgeons);
        var keycloak = A.Fake<IKeycloakAdministrationClient>()
            .ReturningTrueWhenAssigingClientRoles();
        var handler = this.MockDependenciesFor<ImmsBCEforms.CommandHandler>(client, keycloak);

        var result = await handler.HandleAsync(new ImmsBCEforms.Command { PartyId = party.Id });

        Assert.False(result.IsSuccess);
        keycloak.AssertNoRolesAssigned();
    }
}
