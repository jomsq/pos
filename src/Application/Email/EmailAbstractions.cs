namespace Application.Email;

/// <summary>One transactional email. Category groups messages in Mailtrap's stats.</summary>
public sealed record EmailMessage(
    string ToEmail,
    string? ToName,
    string Subject,
    string HtmlBody,
    string TextBody,
    string Category);

/// <summary>All email goes through this interface (implemented with Mailtrap in Infrastructure).</summary>
public interface IEmailService
{
    /// <summary>Sends now. Throws when the provider rejects the message; callers in the background log and continue.</summary>
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

/// <summary>Queues an email to be sent in the background so requests don't wait for the provider.</summary>
public interface IEmailQueue
{
    ValueTask EnqueueAsync(EmailMessage message, CancellationToken ct);
}
