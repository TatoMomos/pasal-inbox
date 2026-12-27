using Pasal.Application.Inbox;

namespace Pasal.Infrastructure.Workers;

internal sealed class WorkSignal : IWorkSignal, IDisposable
{
    private readonly SemaphoreSlim _inbound = new(0);
    private readonly SemaphoreSlim _outbound = new(0);
    private readonly SemaphoreSlim _sorting = new(0);
    private readonly SemaphoreSlim _downloads = new(0);
    private readonly SemaphoreSlim _reading = new(0);

    public void InboundReady() => _inbound.Release();
    public void OutboundReady() => _outbound.Release();
    public void SortingReady() => _sorting.Release();
    public void DownloadsReady() => _downloads.Release();
    public void ReadingReady() => _reading.Release();

    public Task WaitInboundAsync(TimeSpan timeout, CancellationToken ct) => _inbound.WaitAsync(timeout, ct);
    public Task WaitOutboundAsync(TimeSpan timeout, CancellationToken ct) => _outbound.WaitAsync(timeout, ct);
    public Task WaitSortingAsync(TimeSpan timeout, CancellationToken ct) => _sorting.WaitAsync(timeout, ct);
    public Task WaitDownloadsAsync(TimeSpan timeout, CancellationToken ct) => _downloads.WaitAsync(timeout, ct);
    public Task WaitReadingAsync(TimeSpan timeout, CancellationToken ct) => _reading.WaitAsync(timeout, ct);

    public void Dispose()
    {
        _inbound.Dispose();
        _outbound.Dispose();
        _sorting.Dispose();
        _downloads.Dispose();
        _reading.Dispose();
    }
}
