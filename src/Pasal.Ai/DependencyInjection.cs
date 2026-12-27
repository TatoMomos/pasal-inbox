using Anthropic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pasal.Application.Ai;

namespace Pasal.Ai;

public static class DependencyInjection
{
    public static IServiceCollection AddAi(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(AiOptions.Section);
        services.Configure<AiOptions>(section);
        if (!section.GetValue<bool>(nameof(AiOptions.Enabled)))
        {
            return services.AddSingleton<IAiAssistant, DisabledAssistant>();
        }

        // Finds its credentials itself: ANTHROPIC_API_KEY, or an `ant auth login` sign-in on a developer's machine.
        services.AddSingleton(_ => new AnthropicClient { Timeout = TimeSpan.FromSeconds(60) });
        return services.AddSingleton<IAiAssistant, ClaudeAssistant>();
    }
}
