using GMHub.Sync;
using Xunit;

namespace GMHub.Tests;

public class SyncSchedulerTests
{
    private static SyncRunResult Ok() => new([], [], [], null);

    [Fact]
    public async Task ASecondRequestIsDeclinedWhileOneIsInFlight_NotQueued()
    {
        // Two syncs against the same database at once is the thing to prevent. Queueing the
        // second would only re-read the same sheets a moment later, so it's refused.
        var release = new TaskCompletionSource();
        var starts = 0;
        var scheduler = new SyncScheduler(async (_, _) =>
        {
            Interlocked.Increment(ref starts);
            await release.Task;
            return Ok();
        });

        var first = scheduler.RunOnceAsync(SyncTrigger.Manual);
        while (!scheduler.IsRunning) await Task.Delay(5);

        var second = await scheduler.RunOnceAsync(SyncTrigger.Timer);
        Assert.False(second.Ran);
        Assert.Equal("a sync is already running", second.SkippedBecause);

        release.SetResult();
        Assert.True((await first).Ran);
        Assert.Equal(1, starts);
    }

    [Fact]
    public async Task TheGateReopensAfterASync_SoTheNextOneCanRun()
    {
        var runs = 0;
        var scheduler = new SyncScheduler((_, _) => { runs++; return Task.FromResult(Ok()); });

        Assert.True((await scheduler.RunOnceAsync(SyncTrigger.Manual)).Ran);
        Assert.True((await scheduler.RunOnceAsync(SyncTrigger.Manual)).Ran);
        Assert.Equal(2, runs);
        Assert.False(scheduler.IsRunning);
    }

    [Fact]
    public async Task AFailingSyncIsReported_NotThrown()
    {
        // A background sync that throws must not take the app down, and must not leave the
        // gate shut so every later sync is refused.
        Exception? seen = null;
        var scheduler = new SyncScheduler(
            (_, _) => throw new InvalidOperationException("sheets unreachable"));
        scheduler.Failed += (_, ex) => seen = ex;

        var outcome = await scheduler.RunOnceAsync(SyncTrigger.Timer);

        Assert.False(outcome.Ran);
        Assert.Equal("sheets unreachable", outcome.SkippedBecause);
        Assert.IsType<InvalidOperationException>(seen);
        Assert.False(scheduler.IsRunning);
    }

    [Fact]
    public async Task StartupSyncRunsImmediately_ThenOnTheInterval()
    {
        var triggers = new List<SyncTrigger>();
        var ticks = 0;
        using var cts = new CancellationTokenSource();

        var scheduler = new SyncScheduler(
            (_, _) => Task.FromResult(Ok()),
            // Fake clock: return instantly, and stop the loop after three waits.
            delay: (_, _) =>
            {
                if (++ticks >= 3) cts.Cancel();
                return Task.CompletedTask;
            });
        scheduler.Started += triggers.Add;

        await scheduler.RunAutomaticAsync(ct: cts.Token);

        Assert.Equal(SyncTrigger.Startup, triggers[0]);
        Assert.All(triggers.Skip(1), t => Assert.Equal(SyncTrigger.Timer, t));
        Assert.True(triggers.Count >= 2, "the loop should sync again after the first wait");
    }

    [Fact]
    public async Task TurningAutomaticOffPausesTheLoop_WithoutTearingItDown()
    {
        var enabled = false;
        var runs = 0;
        var ticks = 0;
        using var cts = new CancellationTokenSource();

        var scheduler = new SyncScheduler(
            (_, _) => { runs++; return Task.FromResult(Ok()); },
            automaticEnabled: () => enabled,
            delay: (_, _) =>
            {
                // Off for tick 1, switched on from tick 2, cancelled on tick 4 — so ticks 2
                // and 3 are the only ones that get to sync.
                if (++ticks == 2) enabled = true;
                if (ticks >= 4) cts.Cancel();
                return Task.CompletedTask;
            });

        await scheduler.RunAutomaticAsync(ct: cts.Token);

        // No startup sync (it was off) and nothing on tick 1, then one each on ticks 2 and 3.
        Assert.Equal(2, runs);
    }

    [Fact]
    public void JitterKeepsTheIntervalWithinBounds()
    {
        var interval = TimeSpan.FromMinutes(10);
        var jitter = TimeSpan.FromSeconds(60);

        foreach (var r in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
        {
            var scheduler = new SyncScheduler(
                (_, _) => Task.FromResult(Ok()), interval: interval, jitter: jitter, random: () => r);

            var next = scheduler.NextInterval();
            Assert.InRange(next, interval - jitter, interval + jitter);
        }
    }

    [Fact]
    public void AnIntervalIsNeverShorterThanASecond()
    {
        // Guards against a config where jitter exceeds the interval and produces a negative
        // delay, which would spin the loop flat out.
        var scheduler = new SyncScheduler(
            (_, _) => Task.FromResult(Ok()),
            interval: TimeSpan.FromSeconds(5),
            jitter: TimeSpan.FromSeconds(60),
            random: () => 0.0);

        Assert.True(scheduler.NextInterval() >= TimeSpan.FromSeconds(1));
    }
}
