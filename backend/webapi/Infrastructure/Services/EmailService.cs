namespace Pidp.Infrastructure.Services;

using Microsoft.EntityFrameworkCore;
using NodaTime;
using System.Linq.Expressions;

using Pidp;
using Pidp.Data;
using Pidp.Infrastructure.HttpClients.Mail;
using Pidp.Models;

public class EmailService(
    IChesClient chesClient,
    IClock clock,
    ISmtpEmailClient smtpEmailClient,
    PidpConfiguration config,
    PidpDbContext context) : IEmailService
{
    public const string PidpEmail = "OneHealthID@gov.bc.ca";
    public const string PidpSupportPhone = "250-448-1262";

    private readonly IChesClient chesClient = chesClient;
    private readonly IClock clock = clock;
    private readonly ISmtpEmailClient smtpEmailClient = smtpEmailClient;
    private readonly PidpConfiguration config = config;
    private readonly PidpDbContext context = context;

    public async Task SendAsync(Email email) => await this.TrySendAsync(email);

    public async Task<string?> TrySendAsync(Email email)
    {
        if (!PidpConfiguration.IsProduction())
        {
            email.Subject = $"THE FOLLOWING EMAIL IS A TEST: {email.Subject}";
        }

        string? chesFailureNote = null;

        if (this.config.ChesClient.Enabled)
        {
            if (await this.chesClient.HealthCheckAsync())
            {
                var msgId = await this.chesClient.SendAsync(email);
                await this.CreateEmailLog(email, SendType.Ches, msgId);

                if (msgId != null)
                {
                    return null;
                }

                chesFailureNote = "CHES SendAsync returned null message ID; fell back to SMTP.";
            }
            else
            {
                chesFailureNote = "CHES HealthCheckAsync failed; fell back to SMTP.";
            }
        }

        // Fall back to SMTP client
        var smtpError = await this.smtpEmailClient.TrySendAsync(email);
        await this.CreateEmailLog(email, SendType.Smtp, statusMessage: smtpError);

        if (!string.IsNullOrWhiteSpace(smtpError))
        {
            return chesFailureNote != null ? $"{chesFailureNote} {smtpError}" : smtpError;
        }

        return null;
    }

    public async Task<int> UpdateEmailLogStatuses(int limit)
    {
        Expression<Func<EmailLog, bool>> predicate = log =>
            log.SendType == SendType.Ches
            && log.MsgId != null
            && log.LatestStatus != ChesStatus.Completed;

        var totalCount = await this.context.EmailLogs
            .Where(predicate)
            .CountAsync();

        var emailLogs = await this.context.EmailLogs
            .Where(predicate)
            .OrderBy(e => e.UpdateCount)
                .ThenBy(e => e.Modified)
            .Take(limit)
            .ToListAsync();

        foreach (var emailLog in emailLogs)
        {
            var status = await this.chesClient.GetStatusAsync(emailLog.MsgId!.Value);
            if (status != null && emailLog.LatestStatus != status)
            {
                emailLog.LatestStatus = status;
            }
            emailLog.UpdateCount++;
        }
        await this.context.SaveChangesAsync();

        return totalCount;
    }

    private async Task CreateEmailLog(Email email, string sendType, Guid? msgId = null, string? statusMessage = null)
    {
        var log = new EmailLog(email, sendType, msgId, this.clock.GetCurrentInstant())
        {
            StatusMessage = statusMessage
        };
        this.context.EmailLogs.Add(log);
        await this.context.SaveChangesAsync();
    }

    private static class SendType
    {
        public const string Ches = "CHES";
        public const string Smtp = "SMTP";
    }
}
