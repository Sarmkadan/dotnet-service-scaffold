#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DotnetServiceScaffold.Tests.Infrastructure.Http;

/// <summary>
/// Fixed-clock <see cref="TimeProvider"/> that records the due time of every timer created through it and
/// fires each timer immediately, so retry delays can be asserted without waiting.
/// </summary>
internal sealed class RecordingTimeProvider : TimeProvider
{
    private readonly DateTimeOffset _now;

    public RecordingTimeProvider(DateTimeOffset now)
    {
        _now = now;
    }

    /// <summary>Delays requested through <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/>, in call order.</summary>
    public List<TimeSpan> Delays { get; } = [];

    public override DateTimeOffset GetUtcNow() => _now;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Delays.Add(dueTime);
        _ = Task.Run(() => callback(state));
        return new ImmediateTimer();
    }

    private sealed class ImmediateTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
