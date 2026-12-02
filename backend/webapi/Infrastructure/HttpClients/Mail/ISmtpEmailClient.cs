namespace Pidp.Infrastructure.HttpClients.Mail;

public interface ISmtpEmailClient
{
    Task SendAsync(Email email);
    Task<string?> TrySendAsync(Email email);
}
