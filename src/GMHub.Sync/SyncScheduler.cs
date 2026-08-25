namespace GMHub.Sync;

public enum SyncTrigger
{
    /// <summary>The one that runs as the app opens, so nobody has to remember to press it.</summary>
    Startup,
    Timer,
    Manual
}

/// <param name="Ran">False when the request was declined because a sync was already in flight.</param>
public sealed record SyncOutcome(bool Ran, SyncRunResult? Result, string? SkippedBecause);

/// <summary>
/// The only thing in the app allowed to start a sync. Everything funnels through one
/// semaphore, so a timer tick landing while someone is holding the Sync button can't run two
/// syncs at the same database — the second is DECLINED rather than queued, because queueing
/// would just re-read the same sheets a moment later.
///
/// The work itself, the clock and the randomness are all injected, which keeps this testable
/// without WPF, without Google, and without waiting ten real minutes.
/// </summary>
public sealed class SyncScheduler
{
    /// <summary>Roughly ten minutes, jittered, so 28 GMs' copies don't all wake together.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan DefaultJitter = TimeSpan.FromSeconds(60);

    private readonly Func<IProgress<SyncProgress>?, CancellationToken, Task<SyncRunResult>> _run;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<double> _random;
    private readonly Func<bool> _automaticEnabled;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _jitter;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SyncScheduler(
        Func<IProgress<SyncProgress>?, CancellationToken, Task<SyncRunResult>> run,
        Func<bool>? automaticEnabled = null,
        TimeSpan? interval = null,
        TimeSpan? jitter = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<double>? random = null)
    {
        _run = run;
        _automaticEnabled = automaticEnabled ?? (() => true);
        _interval = interval ?? DefaultInterval;
        _jitter = jitter ?? DefaultJitter;
        _delay = delay ?? Task.Delay;
        _random = random ?? Random.Shared.NextDouble;
    }

    public event Action<SyncTrigger>? Started;
    public event Action<SyncTrigger, SyncOutcome>? Finished;
    public event Action<SyncTrigger, Exception>? Failed;

    /// <summary>True while a sync is in flight, whoever asked for it.</summary>
    public bool IsRunning => _gate.CurrentCount == 0;

    /// <summary>
    /// Runs one sync unless another is already going. Never throws for an ordinary sync
    /// failure — a background run that blew up must not take the app down with it — the
    /// exception is reported through <see cref="Failed"/> instead.
    /// </summary>
    public async Task<SyncOutcome> RunOnceAsync(
        SyncTrigger trigger, IProgress<SyncProgress>? progress = null, CancellationToken ct = default)
    {
        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(false))
            return new SyncOutcome(false, null, "a sync is already running");

        try
        {
            Started?.Invoke(trigger);
            var result = await _run(progress, ct).ConfigureAwait(false);
            var outcome = new SyncOutcome(true, result, null);
            Finished?.Invoke(trigger, outcome);
            return outcome;
        }
        catch (OperationCanceledException)
        {
            // Closing the window mid-sync is not a failure worth reporting.
            return new SyncOutcome(false, null, "cancelled");
        }
        catch (Exception ex)
        {
            Failed?.Invoke(trigger, ex);
            return new SyncOutcome(false, null, ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Syncs once at startup, then keeps syncing on a jittered interval until cancelled.
    /// Meant to be started and forgotten; it only returns when the token is cancelled.
    /// </summary>
    public async Task RunAutomaticAsync(IProgress<SyncProgress>? progress = null, CancellationToken ct = default)
    {
        if (_automaticEnabled())
            await RunOnceAsync(SyncTrigger.Startup, progress, ct).ConfigureAwait(false);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _delay(NextInterval(), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (ct.IsCancellationRequested) return;
            // Checked per tick rather than up front, so turning the setting off pauses the
            // loop instead of needing it torn down and rebuilt.
            if (!_automaticEnabled()) continue;

            await RunOnceAsync(SyncTrigger.Timer, progress, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The interval spread by ±jitter, never shorter than a second.</summary>
    public TimeSpan NextInterval()
    {
        var offset = (_random() * 2 - 1) * _jitter.TotalSeconds;
        var seconds = _interval.TotalSeconds + offset;
        return TimeSpan.FromSeconds(Math.Max(1, seconds));
    }
}
