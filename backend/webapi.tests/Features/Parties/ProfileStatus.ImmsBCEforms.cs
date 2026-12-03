namespace PidpTests.Features.Parties;

using FakeItEasy;
using Xunit;

using Pidp.Features.AccessRequests;
using Pidp.Infrastructure.Auth;
using Pidp.Infrastructure.HttpClients.Plr;
using PidpTests.TestingExtensions;
using static Pidp.Features.Parties.ProfileStatus;
using static Pidp.Features.Parties.ProfileStatus.Model;

public class ProfileStatusImmsBCEformsTests : ProfileStatusTest
{
    [Theory]
    [MemberData(nameof(EndorsementStandingTestData))]
    public async Task HandleAsync_EndorsedParty_IncompleteOnlyWhenEndorserIsEligibleAndInGoodStanding(PlrStandingsDigest endorsementDigest, bool expectedEligible)
    {
        var party = this.TestDb.Has(AParty.WithNoLicenceDeclared(IdentityProviders.BCServicesCard));
        var handler = this.MockDependenciesFor<QueryHandler>(
            A.Fake<IPlrClient>().ReturningMultipleStandingsDigests(PlrStandingsDigest.FromEmpty(), endorsementDigest));

        var profile = await handler.HandleAsync(new Query { Id = party.Id, User = AMock.BcscUser() });

        var section = profile.Section<ImmsBCEformsSection>();
        section.AssertNoAlerts();
        Assert.Equal(expectedEligible ? StatusCode.Incomplete : StatusCode.Locked, section.StatusCode);
    }

    public static TheoryData<PlrStandingsDigest, bool> EndorsementStandingTestData() => new()
    {
        { AMock.StandingsDigest(true, providerRoleType: ProviderRoleType.MedicalDoctor), true },
        { AMock.StandingsDigest(true, IdentifierType.Nurse), true },
        { AMock.StandingsDigest(true, IdentifierType.Midwife), true },
        { AMock.StandingsDigest(false, IdentifierType.Midwife), false },
        { AMock.StandingsDigest(true, IdentifierType.Pharmacist), false },
        { PlrStandingsDigest.FromEmpty(), false },
    };
}
