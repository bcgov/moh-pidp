namespace EndorsementReminderTests;

using FakeItEasy;
using Microsoft.Extensions.Logging;
using NodaTime;
using Xunit;

using EndorsementReminder;
using Pidp.Infrastructure.HttpClients.Mail;
using Pidp.Models;
using Pidp.Models.Lookups;
using PidpTests;
using PidpTests.TestingExtensions;

public class PharmacyAccessReviewReminderServiceTests : InMemoryDbTest
{
    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    [InlineData(-1, false)]
    public async Task SendAccessReviewReminderEmailsAsync_FiresOnlyAt30DayMark(int daysFromToday, bool emailExpected)
    {
        // July 2, 2027 -> +30 days = August 1, 2027
        var scheduleInstant = Instant.FromUtc(2027, 7, 2, 15, 0);
        var todayUtc = scheduleInstant.ToDateTimeUtc().Date;

        var leadParty = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Lead";
            p.LastName = "Pharmacist";
            p.Email = "lead@pharmacy.ca";
        });
        var staffParty = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Alex";
            p.LastName = "Staff";
            p.Email = "staff@pharmacy.ca";
        });

        this.TestDb.Pharmacies.Add(new Pharmacy
        {
            Name = "Downtown Pharmacy #101",
            Address = "101 Main St",
            Email = "contact@downtownpharmacy.ca",
            PharmaCareCode = "BC00000101",
            ManagerId = leadParty.Id,
            Staff =
            [
                new PharmacyPartyRole
                {
                    PartyId = leadParty.Id,
                    Role = PharmacyRole.Lead,
                    EffectiveStartDate = todayUtc.AddDays(-60),
                    EffectiveEndDate = todayUtc.AddYears(10)
                },
                new PharmacyPartyRole
                {
                    PartyId = staffParty.Id,
                    Role = PharmacyRole.EndUser,
                    EffectiveStartDate = todayUtc.AddDays(-30),
                    EffectiveEndDate = todayUtc.AddDays(daysFromToday)
                }
            ]
        });
        await this.TestDb.SaveChangesAsync();

        var clockMock = AMock.Clock(scheduleInstant);
        var emailServiceMock = AMock.EmailService();
        var service = this.MockDependenciesFor<PharmacyAccessReviewReminderService>(clockMock, emailServiceMock);

        await service.SendAccessReviewReminderEmailsAsync();

        if (emailExpected)
        {
            A.CallTo(() => emailServiceMock.SendAsync(An<Email>._)).MustHaveHappenedOnceExactly();
            var sent = Assert.Single(emailServiceMock.SentEmails);
            Assert.Contains("Downtown Pharmacy #101", sent.Subject);
            Assert.Contains("Alex Staff", sent.Body);
            Assert.Contains("August 1, 2027", sent.Body);
            Assert.Contains("/access/immsbc/manage-pharmacy", sent.Body);
            Assert.Equal(2, sent.To.Count());
            Assert.Contains("contact@downtownpharmacy.ca", sent.To);
            Assert.Contains("lead@pharmacy.ca", sent.To);
            Assert.DoesNotContain("staff@pharmacy.ca", sent.To);
        }
        else
        {
            Assert.Empty(emailServiceMock.SentEmails);
        }
    }

    [Fact]
    public async Task SendAccessReviewReminderEmailsAsync_ConsolidatesMultipleStaffAndDeduplicatesRecipients()
    {
        var scheduleInstant = Instant.FromUtc(2027, 7, 2, 15, 0);
        var augustFirst = new DateTime(2027, 8, 1, 0, 0, 0, DateTimeKind.Utc);

        var lead1 = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Primary";
            p.LastName = "Lead";
            p.Email = "Contact@SameEmail.ca";
        });
        var lead2 = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Co";
            p.LastName = "Lead";
            p.Email = "colead@pharmacy.ca";
        });
        var staff1 = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Sam";
            p.LastName = "Tech";
            p.Email = "sam@pharmacy.ca";
        });
        var staff2 = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Taylor";
            p.LastName = "Clerk";
            p.Email = "taylor@pharmacy.ca";
        });

        this.TestDb.Pharmacies.Add(new Pharmacy
        {
            Name = "Harbour Pharmacy #202",
            Address = "202 Wharf St",
            Email = "contact@sameemail.ca",
            PharmaCareCode = "BC00000202",
            ManagerId = lead1.Id,
            Staff =
            [
                new PharmacyPartyRole
                {
                    PartyId = lead1.Id,
                    Role = PharmacyRole.Lead,
                    EffectiveStartDate = augustFirst.AddDays(-100),
                    EffectiveEndDate = augustFirst.AddYears(10)
                },
                new PharmacyPartyRole
                {
                    PartyId = lead2.Id,
                    Role = PharmacyRole.Lead,
                    EffectiveStartDate = augustFirst.AddDays(-100),
                    EffectiveEndDate = augustFirst
                },
                new PharmacyPartyRole
                {
                    PartyId = staff1.Id,
                    Role = PharmacyRole.EndUser,
                    EffectiveStartDate = augustFirst.AddDays(-50),
                    EffectiveEndDate = augustFirst
                },
                new PharmacyPartyRole
                {
                    PartyId = staff2.Id,
                    Role = PharmacyRole.EndUser,
                    EffectiveStartDate = augustFirst.AddDays(-50),
                    EffectiveEndDate = augustFirst
                }
            ]
        });
        await this.TestDb.SaveChangesAsync();

        var clockMock = AMock.Clock(scheduleInstant);
        var emailServiceMock = AMock.EmailService();
        var service = this.MockDependenciesFor<PharmacyAccessReviewReminderService>(clockMock, emailServiceMock);

        await service.SendAccessReviewReminderEmailsAsync();

        // Only ONE consolidated email sent for the pharmacy
        var sent = Assert.Single(emailServiceMock.SentEmails);
        Assert.Equal(2, sent.To.Count());
        Assert.Contains(sent.To, r => string.Equals(r, "contact@sameemail.ca", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(sent.To, r => string.Equals(r, "colead@pharmacy.ca", StringComparison.OrdinalIgnoreCase));

        Assert.Contains("Co Lead", sent.Body);
        Assert.Contains("Sam Tech", sent.Body);
        Assert.Contains("Taylor Clerk", sent.Body);
    }

    [Fact]
    public async Task SendAccessReviewReminderEmailsAsync_WhenOverrideEnabled_SendsOnlyToSemicolonSeparatedOverrideList()
    {
        var scheduleInstant = Instant.FromUtc(2027, 7, 2, 15, 0);
        var augustFirst = new DateTime(2027, 8, 1, 0, 0, 0, DateTimeKind.Utc);

        var lead = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Lead";
            p.LastName = "Pharmacist";
            p.Email = "real-lead@pharmacy.ca";
        });
        var staff = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Expiring";
            p.LastName = "Staff";
            p.Email = "staff@pharmacy.ca";
        });

        this.TestDb.Pharmacies.Add(new Pharmacy
        {
            Name = "Override Test Pharmacy",
            Address = "10 Main St",
            Email = "real-contact@pharmacy.ca",
            PharmaCareCode = "BC00000303",
            ManagerId = lead.Id,
            Staff =
            [
                new PharmacyPartyRole
                {
                    PartyId = lead.Id,
                    Role = PharmacyRole.Lead,
                    EffectiveStartDate = augustFirst.AddDays(-60),
                    EffectiveEndDate = augustFirst.AddYears(10)
                },
                new PharmacyPartyRole
                {
                    PartyId = staff.Id,
                    Role = PharmacyRole.EndUser,
                    EffectiveStartDate = augustFirst.AddDays(-30),
                    EffectiveEndDate = augustFirst
                }
            ]
        });
        await this.TestDb.SaveChangesAsync();

        var config = new Pidp.PidpConfiguration();
        config.Pharmacy.AccessReviewReminderOverride = true;
        config.Pharmacy.AccessReviewReminderEmailList = "override1@example.com; override2@example.com ; override1@example.com";

        var clockMock = AMock.Clock(scheduleInstant);
        var emailServiceMock = AMock.EmailService();
        var service = new PharmacyAccessReviewReminderService(
            clockMock,
            emailServiceMock,
            A.Fake<ILogger<PharmacyAccessReviewReminderService>>(),
            config,
            this.TestDb);

        await service.SendAccessReviewReminderEmailsAsync();

        var sent = Assert.Single(emailServiceMock.SentEmails);
        Assert.Equal(2, sent.To.Count());
        Assert.Contains("override1@example.com", sent.To);
        Assert.Contains("override2@example.com", sent.To);
        Assert.DoesNotContain("real-lead@pharmacy.ca", sent.To);
        Assert.DoesNotContain("real-contact@pharmacy.ca", sent.To);
    }
}
