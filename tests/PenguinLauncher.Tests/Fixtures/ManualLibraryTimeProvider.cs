namespace PenguinLauncher.Tests.Fixtures;

public sealed class ManualLibraryTimeProvider : TimeProvider
{
    private readonly object gate = new();
    private readonly List<ManualTimer> timers = [];
    private DateTimeOffset now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() { lock (gate) return now; }
    public override long GetTimestamp() => GetUtcNow().Ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public bool HasTimerDueAt(DateTimeOffset time) { lock (gate) return timers.Any(t => t.DueAt == time); }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        lock (gate)
        {
            timers.Add(timer);
            timer.Change(dueTime, period);
        }
        return timer;
    }

    public void Advance(TimeSpan amount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(amount, TimeSpan.Zero);
        DateTimeOffset target;
        lock (gate) target = now + amount;
        while (true)
        {
            ManualTimer? timer;
            lock (gate)
            {
                timer = timers.Where(t => t.DueAt.HasValue && t.DueAt <= target).OrderBy(t => t.DueAt).FirstOrDefault();
                if (timer is null) { now = target; return; }
                now = timer.DueAt!.Value;
                timer.DueAt = timer.Period > TimeSpan.Zero ? now + timer.Period : null;
            }
            timer.Callback(timer.State);
        }
    }

    private sealed class ManualTimer(ManualLibraryTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        internal TimerCallback Callback { get; } = callback;
        internal object? State { get; } = state;
        internal DateTimeOffset? DueAt { get; set; }
        internal TimeSpan Period { get; private set; }
        private bool disposed;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime < TimeSpan.Zero && dueTime != Timeout.InfiniteTimeSpan) throw new ArgumentOutOfRangeException(nameof(dueTime));
            if (period < TimeSpan.Zero && period != Timeout.InfiniteTimeSpan) throw new ArgumentOutOfRangeException(nameof(period));
            lock (owner.gate)
            {
                if (disposed) return false;
                Period = period;
                DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : owner.now + dueTime;
                return true;
            }
        }

        public void Dispose()
        {
            lock (owner.gate) { disposed = true; DueAt = null; owner.timers.Remove(this); }
        }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
