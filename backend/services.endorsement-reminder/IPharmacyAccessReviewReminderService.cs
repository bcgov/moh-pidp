namespace EndorsementReminder;

public interface IPharmacyAccessReviewReminderService
{
    Task SendAccessReviewReminderEmailsAsync(CancellationToken cancellationToken = default);
}
