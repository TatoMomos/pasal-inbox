using Pasal.Application.Inbox;

namespace Pasal.Infrastructure.Workers;

internal sealed class WorkSignal : IWorkSignal, IDisposable
{
    private readonly SemaphoreSlim _inbound = new(0);
    private readonly SemaphoreSlim _outbound = new(0);

    public void InboundReady() => _inbound.Release();
    public void OutboundReady() => _outbound.Release();

    public Task WaitInboundAsync(TimeSpan timeout, CancellationToken ct) => _inbound.WaitAsync(timeout, ct);
    public Task WaitOutboundAsync(TimeSpan timeout, CancellationToken ct) => _outbound.WaitAsync(timeout, ct);

    public void Dispose()
    {
        _inbound.Dispose();
        _outbound.Dispose();
    }
}
