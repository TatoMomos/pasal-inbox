using System.Text.Json;
using Pasal.Application.Channels;
using Pasal.Application.Demo;
using Pasal.Domain.Messaging;

namespace Pasal.Channels.Simulator;

/// <summary>The demo's pretend messaging app. Nothing leaves the server, and it has no webhook address.</summary>
internal sealed class SimulatorAdapter : IChannelAdapter
{
    public ChannelKind Kind => ChannelKind.Simulator;

    public bool VerifySignature(Func<string, string?> getHeader, ReadOnlySpan<byte> body) => false;

    public string? GetEventKey(string payload) => Read(payload).Key;

    public IReadOnlyList<InboundMessage> Parse(string payload)
    {
        var message = Read(payload);
        return
        [
            new InboundMessage(
                ExternalMessageKey.Create(Kind, message.Key), $"{message.VisitorId:N}-{message.CustomerName}", message.CustomerName,
                message.Text, message.SentAt, message.IsReceipt ? DemoScript.ReceiptFileId : null, message.VisitorId),
        ];
    }

    public Task<SendResult> SendAsync(OutboundMessage message, CancellationToken cancellationToken) =>
        Task.FromResult(SendResult.Sent(ExternalMessageKey.Create(Kind, Guid.NewGuid().ToString("N"))));

    public Task<DownloadResult> DownloadAsync(string fileId, CancellationToken cancellationToken) =>
        Task.FromResult(new DownloadResult(fileId == DemoScript.ReceiptFileId ? DemoScript.Receipt : null));

    private static SimulatedMessage Read(string payload) =>
        JsonSerializer.Deserialize<SimulatedMessage>(payload) ?? throw new JsonException("Empty message.");
}
