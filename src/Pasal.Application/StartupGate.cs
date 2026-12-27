namespace Pasal.Application;

/// <summary>
/// Opens once the database is ready. A cloud database that was paused takes about a minute to wake up; until then
/// the site is already served, and requests and workers that need data wait here.
/// </summary>
public sealed class StartupGate
{
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Opened => _opened.Task;

    public void Open() => _opened.TrySetResult();
}
