namespace EndorsementReminder;

using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

using Pidp;
using Pidp.Data;
using Pidp.Infrastructure.HttpClients.Mail;
using Pidp.Infrastructure.Services;
using Pidp.Models.Lookups;

public class PharmacyAccessReviewReminderService(
    IClock clock,
    IEmailService emailService,
    ILogger<PharmacyAccessReviewReminderService> logger,
    PidpConfiguration config,
    PidpDbContext context) : IPharmacyAccessReviewReminderService
{
    private readonly IClock clock = clock;
    private readonly IEmailService emailService = emailService;
    private readonly ILogger<PharmacyAccessReviewReminderService> logger = logger;
    private readonly string applicationUrl = config.ApplicationUrl;
    private readonly bool reminderOverride = config.Pharmacy.AccessReviewReminderOverride;
    private readonly string reminderOverrideEmailList = config.Pharmacy.AccessReviewReminderEmailList;
    private readonly PidpDbContext context = context;

    public async Task SendAccessReviewReminderEmailsAsync(CancellationToken cancellationToken = default)
    {
        var overrideRecipients = this.ParseOverrideRecipients();
        if (this.reminderOverride && overrideRecipients.Count == 0)
        {
            this.logger.LogOverrideEnabledWithNoValidEmails();
            return;
        }

        var nowUtc = this.clock.GetCurrentInstant().ToDateTimeUtc();
        var todayUtc = nowUtc.Date;
        var windowStart = todayUtc.AddDays(30);
        var windowEnd = windowStart.AddDays(1);

        var pharmaciesDueForNotification = await this.context.Pharmacies
            .Where(pharmacy => pharmacy.Staff.Any(role =>
                (role.EffectiveStartDate == null || role.EffectiveStartDate <= nowUtc)
                && role.EffectiveEndDate != null
                && role.EffectiveEndDate >= windowStart
                && role.EffectiveEndDate < windowEnd))
            .Select(pharmacy => new
            {
                pharmacy.Id,
                pharmacy.Name,
                pharmacy.PharmaCareCode,
                PharmacyEmail = pharmacy.Email,
                ManagerEmail = pharmacy.Manager != null ? pharmacy.Manager.Email : null,
                ActiveStaff = pharmacy.Staff
                    .Where(role => (role.EffectiveStartDate == null || role.EffectiveStartDate <= nowUtc)
                        && (role.EffectiveEndDate == null || role.EffectiveEndDate > nowUtc))
                    .Select(role => new
                    {
                        role.PartyId,
                        FullName = (role.Party.FirstName + " " + role.Party.LastName).Trim(),
                        PartyEmail = role.Party.Email,
                        role.Role,
                        role.EffectiveEndDate
                    })
                    .ToList()
            })
            .ToListAsync(cancellationToken);

        var sentCount = 0;

        foreach (var pharmacy in pharmaciesDueForNotification)
        {
            List<string> recipients;

            if (this.reminderOverride)
            {
                recipients = overrideRecipients;
            }
            else
            {
                var candidateRecipients = new List<string?> { pharmacy.PharmacyEmail, pharmacy.ManagerEmail };
                candidateRecipients.AddRange(
                    pharmacy.ActiveStaff
                        .Where(s => s.Role == PharmacyRole.Lead)
                        .Select(s => s.PartyEmail));

                recipients = candidateRecipients
                    .Where(e => !string.IsNullOrWhiteSpace(e))
                    .Select(e => e!.Trim())
                    .Where(Email.IsValidEmail)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            if (recipients.Count == 0)
            {
                this.logger.LogSkippingPharmacyNoValidEmail(pharmacy.Id, pharmacy.Name);
                continue;
            }

            var expiringWithin30Days = pharmacy.ActiveStaff
                .Where(s => s.EffectiveEndDate != null
                    && s.EffectiveEndDate > nowUtc
                    && s.EffectiveEndDate < windowEnd)
                .OrderBy(s => s.EffectiveEndDate)
                .ThenBy(s => s.FullName, StringComparer.OrdinalIgnoreCase)
                .Select(s => (
                    Name: string.IsNullOrWhiteSpace(s.FullName) ? $"Party #{s.PartyId}" : s.FullName,
                    RoleName: s.Role.ToString(),
                    EndDateFormatted: s.EffectiveEndDate!.Value.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)))
                .ToList();

            var body = this.BuildEmailBody(pharmacy.Name, pharmacy.PharmaCareCode, expiringWithin30Days);
            var email = new Email(
                from: EmailService.PidpEmail,
                to: recipients,
                subject: $"ImmsBC Pharmacy Access Review Required - {pharmacy.Name}",
                body: body);

            this.logger.LogSendingPharmacyAccessReviewEmail(pharmacy.Id, pharmacy.Name, expiringWithin30Days.Count, recipients.Count, this.reminderOverride);
            await this.emailService.SendAsync(email);
            sentCount++;
        }

        this.logger.LogSentPharmacyAccessReviewSummary(sentCount);
    }

    private List<string> ParseOverrideRecipients()
    {
        if (string.IsNullOrWhiteSpace(this.reminderOverrideEmailList))
        {
            return [];
        }

        return this.reminderOverrideEmailList
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Email.IsValidEmail)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private string BuildEmailBody(
        string pharmacyName,
        string pharmaCareCode,
        List<(string Name, string RoleName, string EndDateFormatted)> expiringStaff)
    {
        var baseUrl = string.IsNullOrWhiteSpace(this.applicationUrl)
            ? string.Empty
            : this.applicationUrl.TrimEnd('/');
        var manageUrl = $"{baseUrl}/access/immsbc/manage-pharmacy";
        var manageLink = $"<a href=\"{manageUrl}\" target=\"_blank\" rel=\"noopener noreferrer\">Manage Pharmacy Staff in OneHealthID</a>";
        var supportEmailLink = $"<a href=\"mailto:{EmailService.PidpEmail}\">{EmailService.PidpEmail}</a>";
        var supportPhoneLink = $"<a href=\"tel:{EmailService.PidpSupportPhone}\">{EmailService.PidpSupportPhone}</a>";

        var encodedPharmacyName = WebUtility.HtmlEncode(pharmacyName);
        var encodedCode = WebUtility.HtmlEncode(pharmaCareCode);

        var staffListHtml = string.Join(
            string.Empty,
            expiringStaff.Select(s =>
                $"<li><strong>{WebUtility.HtmlEncode(s.Name)}</strong> ({WebUtility.HtmlEncode(s.RoleName)}) &ndash; expires {WebUtility.HtmlEncode(s.EndDateFormatted)}</li>"));

        return $@"Hello,
<br>
<br>One or more staff members associated with <strong>{encodedPharmacyName}</strong> ({encodedCode}) will lose ImmsBC access within the next 30 days:
<br>
<ul>
{staffListHtml}
</ul>
To review and renew staff expiration dates so uninterrupted ImmsBC access is maintained, please log into OneHealthID with your BC Services Card app and visit: {manageLink}
<br>
<br>If a staff member no longer requires ImmsBC access at this pharmacy, no action is needed and their access will automatically expire on their effective end date.
<br>
<br>For additional assistance, contact the OneHealthID Service desk:
<br>&emsp;&bull; By email at {supportEmailLink}
<br>&emsp;&bull; By phone at {supportPhoneLink}
<br>
<br>Thank you.";
    }
}

public static partial class PharmacyAccessReviewReminderLoggingExtensions
{
    [LoggerMessage(1, LogLevel.Information, "Sending ImmsBC 30-day access review email for Pharmacy #{PharmacyId} ({PharmacyName}): {ExpiringCount} expiring staff member(s), {RecipientCount} recipient(s), OverrideActive={OverrideActive}.")]
    public static partial void LogSendingPharmacyAccessReviewEmail(this ILogger logger, int pharmacyId, string pharmacyName, int expiringCount, int recipientCount, bool overrideActive);

    [LoggerMessage(2, LogLevel.Warning, "Skipping ImmsBC 30-day access review email for Pharmacy #{PharmacyId} ({PharmacyName}): no valid recipient email addresses found.")]
    public static partial void LogSkippingPharmacyNoValidEmail(this ILogger logger, int pharmacyId, string pharmacyName);

    [LoggerMessage(3, LogLevel.Information, "Sent {EmailCount} ImmsBC Pharmacy Access Review Reminder email(s).")]
    public static partial void LogSentPharmacyAccessReviewSummary(this ILogger logger, int emailCount);

    [LoggerMessage(4, LogLevel.Warning, "AccessReviewReminderOverride is true, but AccessReviewReminderEmailList contains no valid email addresses. No pharmacy access review emails were sent.")]
    public static partial void LogOverrideEnabledWithNoValidEmails(this ILogger logger);
}
