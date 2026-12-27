using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Pasal.Application.Channels;
using Pasal.Domain.Messaging;

namespace Pasal.Channels.Meta;

/// <summary>What WhatsApp, Messenger and Instagram have in common.</summary>
public abstract class MetaAdapter(MetaClient client, IOptions<MetaOptions> options) : IChannelAdapter
{
    public const string SignatureHeader = "X-Hub-Signature-256";
    private const string SignaturePrefix = "sha256=";

    public abstract ChannelKind Kind { get; }

    protected MetaClient Client { get; } = client;
    protected MetaAccount Account => options.Value.AccountFor(Kind);

    public bool VerifySignature(Func<string, string?> getHeader, ReadOnlySpan<byte> body)
    {
        var secret = Account.AppSecret is { Length: > 0 } own ? own : options.Value.AppSecret;
        if (string.IsNullOrEmpty(secret)
            || getHeader(SignatureHeader) is not { } header
            || !header.StartsWith(SignaturePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(header[SignaturePrefix.Length..]));
    }

    /// <summary>Meta's events have no id, so identical bodies count as one event. Message ids catch the rest.</summary>
    public string? GetEventKey(string payload)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            return json.RootElement.GetText("object") is null
                ? null
                : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public IReadOnlyList<InboundMessage> Parse(string payload)
    {
        using var json = JsonDocument.Parse(payload);
        // Meta doesn't promise to deliver in order.
        return [.. Read(json.RootElement).OrderBy(m => m.SentAt)];
    }

    public virtual IReadOnlyList<DeliveryFailure> ParseFailures(string payload) => [];

    public abstract Task<SendResult> SendAsync(OutboundMessage message, CancellationToken cancellationToken);

    public async Task<DownloadResult> DownloadAsync(string fileId, CancellationToken cancellationToken)
    {
        try
        {
            return await FetchAsync(fileId, cancellationToken);
        }
        catch (Exception ex) when (IsConnectionProblem(ex, cancellationToken))
        {
            return new DownloadResult(null, CanRetry: true);
        }
    }

    public virtual Task<string?> GetCustomerNameAsync(string platformChatId, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(null);

    protected abstract IEnumerable<InboundMessage> Read(JsonElement root);

    protected abstract Task<DownloadResult> FetchAsync(string fileId, CancellationToken cancellationToken);

    protected static bool IsConnectionProblem(Exception ex, CancellationToken cancellationToken) =>
        ex is HttpRequestException or IOException or JsonException
        || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested);
}
