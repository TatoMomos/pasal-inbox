using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pasal.Application;
using Pasal.Application.Inbox;

namespace Pasal.Infrastructure.Workers;

/// <summary>Drains a database-backed queue, then waits for a signal or the next poll.</summary>
internal abstract partial class QueueWorker(IServiceScopeFactory scopes, StartupGate gate, ILogger logger) : BackgroundService
{
    protected static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    protected abstract IRequest<bool> NextCommand { get; }
    protected virtual IRequest? StartupCommand => null;
    protected abstract Task WaitForWorkAsync(CancellationToken stoppingToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await gate.Opened.WaitAsync(stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var started = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!started && StartupCommand is { } startup)
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<ISender>().Send(startup, stoppingToken);
                }

                started = true;
                while (await RunNextAsync(stoppingToken))
                {
                }

                await WaitForWorkAsync(stoppingToken);
            }
            catch (Exception) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                LogFailure(logger, GetType().Name, ex);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task<bool> RunNextAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(NextCommand, stoppingToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Worker} failed; retrying in 5 seconds")]
    private static partial void LogFailure(ILogger logger, string worker, Exception exception);
}

internal sealed class InboundWorker(IServiceScopeFactory scopes, StartupGate gate, WorkSignal signal, ILogger<InboundWorker> logger)
    : QueueWorker(scopes, gate, logger)
{
    protected override IRequest<bool> NextCommand { get; } = new ProcessNextWebhookCommand();
    protected override Task WaitForWorkAsync(CancellationToken stoppingToken) => signal.WaitInboundAsync(PollInterval, stoppingToken);
}

internal sealed class OutboundWorker(IServiceScopeFactory scopes, StartupGate gate, WorkSignal signal, ILogger<OutboundWorker> logger)
    : QueueWorker(scopes, gate, logger)
{
    protected override IRequest<bool> NextCommand { get; } = new SendNextMessageCommand();
    protected override IRequest? StartupCommand { get; } = new RecoverInterruptedSendsCommand();
    protected override Task WaitForWorkAsync(CancellationToken stoppingToken) => signal.WaitOutboundAsync(PollInterval, stoppingToken);
}

internal sealed class SortingWorker(IServiceScopeFactory scopes, StartupGate gate, WorkSignal signal, ILogger<SortingWorker> logger)
    : QueueWorker(scopes, gate, logger)
{
    protected override IRequest<bool> NextCommand { get; } = new SortNextMessageCommand();
    protected override Task WaitForWorkAsync(CancellationToken stoppingToken) => signal.WaitSortingAsync(PollInterval, stoppingToken);
}

internal sealed class DownloadWorker(IServiceScopeFactory scopes, StartupGate gate, WorkSignal signal, ILogger<DownloadWorker> logger)
    : QueueWorker(scopes, gate, logger)
{
    protected override IRequest<bool> NextCommand { get; } = new DownloadNextAttachmentCommand();
    protected override Task WaitForWorkAsync(CancellationToken stoppingToken) => signal.WaitDownloadsAsync(PollInterval, stoppingToken);
}

internal sealed class ImageReadingWorker(IServiceScopeFactory scopes, StartupGate gate, WorkSignal signal, ILogger<ImageReadingWorker> logger)
    : QueueWorker(scopes, gate, logger)
{
    protected override IRequest<bool> NextCommand { get; } = new ReadNextImageCommand();
    protected override Task WaitForWorkAsync(CancellationToken stoppingToken) => signal.WaitReadingAsync(PollInterval, stoppingToken);
}
