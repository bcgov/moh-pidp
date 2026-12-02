namespace PidpTests.Features.Parties;

using FakeItEasy;
using NodaTime;
using Xunit;

using Pidp.Features.Parties;
using Pidp.Features.Pharmacies;
using Pidp.Infrastructure.Auth;
using Pidp.Infrastructure.HttpClients.Plr;
using Pidp.Models;
using Pidp.Models.Lookups;
using PidpTests.TestingExtensions;
using static Pidp.Features.Parties.ProfileStatus.Model;

public class ProfileStatusImmsBCTests : InMemoryDbTest
{
    [Theory]
    [InlineData(10, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    [InlineData(-1, false)]
    public async Task ImmsBCSection_AndPharmacyProfile_SetsHasExpiringStaffForLeadWithin30Days(int daysUntilExpiry, bool expectedExpiring)
    {
        var nowInstant = Instant.FromUtc(2027, 7, 2, 15, 0);
        var todayUtc = nowInstant.ToDateTimeUtc().Date;

        var lead = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Lead";
            p.LastName = "User";
            p.Cpn = "CPN-LEAD";
            p.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard }];
        });
        var staff = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Staff";
            p.LastName = "User";
            p.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard }];
        });

        var pharmacy = new Pharmacy
        {
            Name = "Test Pharmacy",
            Address = "1 Test Way",
            Email = "pharm@test.ca",
            PharmaCareCode = "BC00000999",
            ManagerId = lead.Id,
            Staff =
            [
                new PharmacyPartyRole
                {
                    PartyId = lead.Id,
                    Role = PharmacyRole.Lead,
                    EffectiveStartDate = todayUtc.AddDays(-60),
                    EffectiveEndDate = todayUtc.AddYears(10)
                },
                new PharmacyPartyRole
                {
                    PartyId = staff.Id,
                    Role = PharmacyRole.EndUser,
                    EffectiveStartDate = todayUtc.AddDays(-30),
                    EffectiveEndDate = todayUtc.AddDays(daysUntilExpiry)
                }
            ]
        };
        this.TestDb.Pharmacies.Add(pharmacy);
        await this.TestDb.SaveChangesAsync();

        var clock = AMock.Clock(nowInstant);
        var plrClient = A.Fake<IPlrClient>().ReturningAStandingsDigest(true, IdentifierType.Pharmacist);

        var profileStatusHandler = this.MockDependenciesFor<ProfileStatus.QueryHandler>(clock, plrClient);
        var leadStatus = await profileStatusHandler.HandleAsync(new ProfileStatus.Query { Id = lead.Id, User = AMock.BcscUser() });
        var leadImmsSection = Assert.IsType<ImmsBCSection>(leadStatus.Status["immsBC"]);
        Assert.True(leadImmsSection.IsLead);
        Assert.Equal(expectedExpiring, leadImmsSection.HasExpiringStaff);

        // Non-lead EndUser must never see HasExpiringStaff = true
        var staffPlr = A.Fake<IPlrClient>().ReturningAStandingsDigest(PlrStandingsDigest.FromEmpty());
        var staffStatusHandler = this.MockDependenciesFor<ProfileStatus.QueryHandler>(clock, staffPlr);
        var staffStatus = await staffStatusHandler.HandleAsync(new ProfileStatus.Query { Id = staff.Id, User = AMock.BcscUser() });
        var staffImmsSection = Assert.IsType<ImmsBCSection>(staffStatus.Status["immsBC"]);
        Assert.False(staffImmsSection.HasExpiringStaff);

        // Pharmacy Profile endpoint also populates AssociationModel.HasExpiringStaff for Lead
        var pharmacyProfileHandler = this.MockDependenciesFor<Profile.QueryHandler>(clock);
        var pharmacyProfile = await pharmacyProfileHandler.Handle(new Profile.Query { PartyId = lead.Id }, CancellationToken.None);
        var assoc = Assert.Single(pharmacyProfile.Associations);
        Assert.Equal(expectedExpiring, assoc.HasExpiringStaff);
    }
}
