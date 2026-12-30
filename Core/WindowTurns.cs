namespace DailyFinds;

/// <summary>Runs what syncing brings where the windows run, when nothing is open that could save over it.</summary>
/// <param name="post">Hands something to the thread of the windows.</param>
/// <param name="free">False while a page is open that saves what it showed. Asked on that thread.</param>
public sealed class WindowTurns(Action<Action> post, Func<bool> free) : IDisposable
{
    private readonly CancellationTokenSource closing = new();

    public async Task Run(Action work, bool whenFree)
    {
        while (true)
        {
            closing.Token.ThrowIfCancellationRequested();
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            post(() =>
            {
                try { if (whenFree && !free()) { done.TrySetResult(false); return; } work(); done.TrySetResult(true); }
                catch (Exception error) { done.TrySetException(error); }
            });
            if (await done.Task.WaitAsync(closing.Token).ConfigureAwait(false)) return;
            await Task.Delay(500, closing.Token).ConfigureAwait(false);
        }
    }

    public void Dispose() => closing.Cancel();
}
