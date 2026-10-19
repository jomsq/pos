using System.Collections.Concurrent;
using Application.Email;

namespace Api.Tests.Infrastructure;

/// <summary>Replaces the background email queue in tests: records what would have been sent.</summary>
public sealed class RecordingEmailQueue : IEmailQueue
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public IReadOnlyList<EmailMessage> Messages => _messages.ToArray();

    public ValueTask EnqueueAsync(EmailMessage message, CancellationToken ct)
    {
        _messages.Enqueue(message);
        return ValueTask.CompletedTask;
    }
}
