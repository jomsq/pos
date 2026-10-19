using System.Threading.Channels;
using Application.Email;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Email;

/// <summary>In-memory queue of emails waiting to be sent by <see cref="EmailBackgroundService"/>.</summary>
public sealed class ChannelEmailQueue : IEmailQueue
{
    public const int Capacity = 500;

    private readonly Channel<EmailMessage> _channel = Channel.CreateBounded<EmailMessage>(
        new BoundedChannelOptions(Capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

    public ChannelReader<EmailMessage> Reader => _channel.Reader;

    public ValueTask EnqueueAsync(EmailMessage message, CancellationToken ct) => _channel.Writer.WriteAsync(message, ct);
}

/// <summary>Sends queued emails one by one. Failures are logged and never reach the request that queued them.</summary>
public sealed class EmailBackgroundService(
    ChannelEmailQueue queue,
    IServiceScopeFactory scopes,
    ILogger<EmailBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<IEmailService>().SendAsync(message, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Sending {Category} email \"{Subject}\" failed", message.Category, message.Subject);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down; anything still queued is dropped (it is logged by the request that queued it).
        }
    }
}
