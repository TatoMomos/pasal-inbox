using System.Text.Json;
using System.Text.Json.Serialization;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pasal.Application.Ai;
using Pasal.Domain.Messaging;

namespace Pasal.Ai;

/// <summary>Calls Claude for JSON only. It gives the model no tools.</summary>
public sealed partial class ClaudeAssistant(AnthropicClient client, IOptions<AiOptions> options, ILogger<ClaudeAssistant> logger)
    : IAiAssistant
{
    private const int MaxTokens = 8000;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };

    private static readonly Dictionary<string, JsonElement> SortSchema = Schema(new
    {
        category = EnumOf<MessageCategory>(),
        is_urgent = new { type = "boolean" },
        language = EnumOf<CustomerLanguage>(),
        confidence = EnumOf<LabelConfidence>(),
    }, "category", "is_urgent", "language", "confidence");

    private static readonly Dictionary<string, JsonElement> ReplySchema = Schema(new
    {
        reply = new { type = "string" },
        source_ids = new { type = "array", items = new { type = "string" } },
        fully_answered = new { type = "boolean" },
    }, "reply", "source_ids", "fully_answered");

    public bool IsEnabled => true;

    public async Task<MessageLabel> SortAsync(IReadOnlyList<ChatLine> conversation, CancellationToken cancellationToken) =>
        await AskAsync<MessageLabel>("sort", Prompts.Sort, conversation, SortSchema, Effort.Low, cancellationToken);

    public async Task<DraftReply> DraftReplyAsync(
        IReadOnlyList<ChatLine> conversation, ShopKnowledge shop, CancellationToken cancellationToken)
    {
        var answer = await AskAsync<ReplyAnswer>(
            "reply", Prompts.Reply(shop), conversation, ReplySchema, Effort.Medium, cancellationToken);
        return string.IsNullOrWhiteSpace(answer.Reply)
            ? throw new AiException("Claude returned an empty reply.", canRetry: true)
            : new DraftReply(answer.Reply.Trim(), answer.SourceIds, answer.FullyAnswered);
    }

    private async Task<T> AskAsync<T>(
        string task, string system, IReadOnlyList<ChatLine> conversation,
        Dictionary<string, JsonElement> schema, Effort effort, CancellationToken cancellationToken)
    {
        BetaMessage response;
        try
        {
            response = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = options.Value.Model,
                MaxTokens = MaxTokens,
                // The instructions and catalog are the same for every customer, so cache them.
                System = new List<BetaTextBlockParam>
                {
                    new() { Text = system, CacheControl = new BetaCacheControlEphemeral() },
                },
                Messages = [new BetaUserMessageParam { Content = Prompts.Conversation(conversation) }],
                OutputConfig = new BetaOutputConfig { Effort = effort, Format = new BetaJsonOutputFormat { Schema = schema } },
                // If a safety filter wrongly declines a message, another model answers in the same call.
                Fallbacks = new Default(),
                Betas = ["server-side-fallback-2026-07-01"],
            }, cancellationToken);
        }
        catch (Exception ex) when (ex is AnthropicRateLimitException or Anthropic5xxException or AnthropicIOException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogFailed(logger, task, ex.GetType().Name);
            throw new AiException("Claude is unavailable.", canRetry: true, ex);
        }
        catch (AnthropicException ex)
        {
            // Usually a setup problem such as a missing key or no credit.
            LogFailed(logger, task, ex.GetType().Name);
            throw new AiException("Claude rejected the request.", canRetry: false, ex);
        }

        LogUsage(logger, task, response.Usage.InputTokens, response.Usage.CacheReadInputTokens ?? 0,
            response.Usage.CacheCreationInputTokens ?? 0, response.Usage.OutputTokens);

        if (response.StopReason != "end_turn")
        {
            var reason = response.StopReason?.Raw() ?? "none";
            LogFailed(logger, task, reason);
            throw new AiException($"Claude stopped early ({reason}).", canRetry: reason != "refusal");
        }

        string? json = null;
        foreach (var block in response.Content)
        {
            if (block.TryPickText(out var text))
            {
                json = text.Text;
            }
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json ?? "", Json) ?? throw new JsonException("The answer was null.");
        }
        catch (JsonException ex)
        {
            LogFailed(logger, task, "invalid JSON");
            throw new AiException("Claude's answer didn't match the schema.", canRetry: true, ex);
        }
    }

    private static Dictionary<string, JsonElement> Schema(object properties, params string[] required) => new()
    {
        ["type"] = JsonSerializer.SerializeToElement("object"),
        ["properties"] = JsonSerializer.SerializeToElement(properties),
        ["required"] = JsonSerializer.SerializeToElement(required),
        ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
    };

    private static Dictionary<string, object> EnumOf<TEnum>() where TEnum : struct, Enum => new()
    {
        ["type"] = "string",
        ["enum"] = Enum.GetNames<TEnum>().Select(JsonNamingPolicy.SnakeCaseLower.ConvertName).ToArray(),
    };

    private sealed record ReplyAnswer(string Reply, IReadOnlyList<string> SourceIds, bool FullyAnswered);

    // Never log prompts or answers: they contain customer messages.
    [LoggerMessage(Level = LogLevel.Information,
        Message = "Claude {Task}: {Input} input, {CacheRead} cache read, {CacheWrite} cache write, {Output} output tokens")]
    private static partial void LogUsage(ILogger logger, string task, long input, long cacheRead, long cacheWrite, long output);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Claude {Task} failed: {Reason}")]
    private static partial void LogFailed(ILogger logger, string task, string reason);
}

internal sealed class DisabledAssistant : IAiAssistant
{
    public bool IsEnabled => false;

    public Task<MessageLabel> SortAsync(IReadOnlyList<ChatLine> conversation, CancellationToken cancellationToken) =>
        throw new AiException("AI is turned off.");

    public Task<DraftReply> DraftReplyAsync(
        IReadOnlyList<ChatLine> conversation, ShopKnowledge shop, CancellationToken cancellationToken) =>
        throw new AiException("AI is turned off.");
}
