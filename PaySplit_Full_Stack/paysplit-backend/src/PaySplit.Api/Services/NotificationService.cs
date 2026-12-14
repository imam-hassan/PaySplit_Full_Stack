using Microsoft.Extensions.Options;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Integrations.Email;
using PaySplit.Api.Options;

namespace PaySplit.Api.Services;

/// <summary>
/// Writes in-app notifications and queues emails in the SAME DbContext as the business change.
/// Nothing is sent here: if the business change rolls back, the notification disappears with it.
/// The EmailWorker sends queued emails with retries.
/// </summary>
public class NotificationService(AppDbContext db, TimeProvider clock, IOptions<AppOptions> app)
{
    public async Task NotifyAsync(Guid userId, NotificationType type, string title, string message,
        string? link = null, bool email = true, CancellationToken ct = default)
    {
        var now = clock.UtcNow();
        db.Notifications.Add(new Notification
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Type = type,
            Title = title,
            Message = message,
            Link = link,
            CreatedAt = now,
        });

        if (!email) return;
        var user = await db.Users.FindAsync([userId], ct);
        if (user?.Email is null || !WantsEmail(user, type)) return;

        var url = link is null ? null : app.Value.FrontendUrl.TrimEnd('/') + link;
        QueueEmail(user.Email, user.FullName, $"PaySplit: {title}",
            EmailTemplates.Wrap(title, $"<p>Hi {EmailTemplates.Encode(user.FirstName)},</p><p>{EmailTemplates.Encode(message)}</p>",
                url is null ? null : "Open PaySplit", url));
    }

    /// <summary>The profile page's email switches. Security emails always go out.</summary>
    private static bool WantsEmail(AppUser user, NotificationType type) => type switch
    {
        NotificationType.Security => true,
        NotificationType.PayInReceived or NotificationType.CollectionAccountCreated => user.EmailSalaryAlerts,
        NotificationType.SplitCompleted or NotificationType.SplitCompletedWithFailures or NotificationType.SplitSkipped
            or NotificationType.TransferSucceeded or NotificationType.TransferFailed or NotificationType.TransferReversed
            or NotificationType.SavingsWithdrawal => user.EmailSplitAlerts,
        _ => user.EmailAccountAlerts,
    };

    public void QueueEmail(string toEmail, string toName, string subject, string html)
    {
        var now = clock.UtcNow();
        db.EmailOutbox.Add(new EmailOutbox
        {
            Id = Guid.NewGuid(),
            ToEmail = toEmail,
            ToName = toName,
            Subject = subject,
            HtmlBody = html,
            Status = OutboxStatus.Pending,
            NextAttemptAt = now,
            CreatedAt = now,
        });
    }
}
