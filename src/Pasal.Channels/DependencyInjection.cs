using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pasal.Application.Channels;
using Pasal.Channels.Meta;
using Pasal.Channels.Simulator;
using Pasal.Channels.Telegram;

namespace Pasal.Channels;

public static class DependencyInjection
{
    public static IServiceCollection AddChannels(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<TelegramOptions>(configuration.GetSection(TelegramOptions.Section));
        services.AddHttpClient<TelegramClient>(c => c.Timeout = TimeSpan.FromSeconds(TelegramClient.PollSeconds + 15))
            // The bot token is part of the URL, and the default loggers write URLs.
            .RemoveAllLoggers();
        services.AddTransient<TelegramAdapter>();
        services.AddTransient<IChannelAdapter>(sp => sp.GetRequiredService<TelegramAdapter>());
        services.AddHostedService<TelegramPollingWorker>();

        services.Configure<MetaOptions>(configuration.GetSection(MetaOptions.Section));
        services.AddHttpClient<MetaClient>(c => c.Timeout = TimeSpan.FromSeconds(30))
            // URLs contain customer ids and signed download links.
            .RemoveAllLoggers();
        services.AddTransient<IChannelAdapter, SimulatorAdapter>();
        services.AddTransient<IChannelAdapter, WhatsAppAdapter>();
        services.AddTransient<IChannelAdapter, MessengerAdapter>();
        services.AddTransient<IChannelAdapter, InstagramAdapter>();
        return services;
    }
}
