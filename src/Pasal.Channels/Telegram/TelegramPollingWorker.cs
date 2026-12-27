using System.Globalization;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pasal.Application;
using Pasal.Application.Inbox;
using Pasal.Domain.Messaging;

namespace Pasal.Channels.Telegram;

/// <summary>Feeds updates into the same path as the webhook when running without a public URL.</summary>
internal sealed partial class TelegramPollingWorker(
    IServiceScopeFactory scopes, StartupGate gate, IOptions<TelegramOptions> options, ILogger<TelegramPollingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.Mode != TelegramMode.Polling || string.IsNullOrEmpty(options.Value.BotToken))
        {
            return;
        }

        await gate.Opened.WaitAsync(stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        LogStarted(logger);
        long offset = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var client = scope.ServiceProvider.GetRequiredService<TelegramClient>();
                var adapter = scope.ServiceProvider.GetRequiredService<TelegramAdapter>();
                var sender = scope.ServiceProvider.GetRequiredService<ISender>();

                foreach (var update in await client.GetUpdatesAsync(offset, stoppingToken))
                {
                    var key = adapter.GetEventKey(update) ?? throw new InvalidOperationException("Telegram update has no id.");
                    await sender.Send(new ReceiveWebhookCommand(ChannelKind.Telegram, key, update), stoppingToken);
                    // Moving the offset tells Telegram to drop the update, so only do it once it's saved.
                    offset = long.Parse(key, CultureInfo.InvariantCulture) + 1;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                LogFailure(logger, ex);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Polling Telegram for updates")]
    private static partial void LogStarted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram polling failed; retrying in 5 seconds")]
    private static partial void LogFailure(ILogger logger, Exception exception);
}
