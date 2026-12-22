using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;

// One timer for movie arrivals, giving Jellyfin time to report the old file's removal.
internal sealed class ArrivalDelay : IDisposable
{
    private readonly object _gate = new();
    private readonly Queue<(TimeSpan Due, Func<Task> Send)> _waiting = new();
    private readonly HashSet<Task> _inFlight = [];
    private readonly TimeProvider _clock;
    // Counted from a timestamp, which a change of the server's clock does not move.
    private readonly long _origin;
    private readonly ITimer _timer;
    private readonly Action<Exception> _failed;
    private bool _stopped;

    internal ArrivalDelay(TimeProvider clock, Action<Exception> failed)
    {
        _clock = clock;
        _origin = clock.GetTimestamp();
        _failed = failed;
        _timer = clock.CreateTimer(_ => Fire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    internal void Add(Func<Task> send)
    {
        lock (_gate)
        {
            if (!_stopped)
            {
                _waiting.Enqueue((Now() + EpisodeTimer.Gathers, send));
                if (_waiting.Count == 1)
                {
                    Arm();
                }
                return;
            }
        }

        Run(send);
    }

    internal Task SendAll()
    {
        Func<Task>[] sends;
        Task[] inFlight;
        lock (_gate)
        {
            _stopped = true;
            sends = _waiting.Select(entry => entry.Send).ToArray();
            _waiting.Clear();
            inFlight = [.. _inFlight];
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        return Task.WhenAll(inFlight.Concat(sends.Select(Run)));
    }

    private void Fire()
    {
        List<(Func<Task> Send, TaskCompletionSource Completion)> due = [];
        lock (_gate)
        {
            var now = Now();
            while (_waiting.TryPeek(out var entry) && entry.Due <= now)
            {
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _inFlight.Add(completion.Task);
                due.Add((_waiting.Dequeue().Send, completion));
            }

            Arm();
        }

        foreach (var (send, completion) in due)
        {
            _ = Finish(send, completion);
        }
    }

    private async Task Finish(Func<Task> send, TaskCompletionSource completion)
    {
        try
        {
            await Run(send).ConfigureAwait(false);
        }
        finally
        {
            completion.TrySetResult();
            lock (_gate)
            {
                _inFlight.Remove(completion.Task);
            }
        }
    }

    private TimeSpan Now() => _clock.GetElapsedTime(_origin);

    private void Arm()
    {
        if (_waiting.TryPeek(out var entry))
        {
            var delay = entry.Due - Now();
            _timer.Change(delay > TimeSpan.Zero ? delay : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    private Task Run(Func<Task> send)
    {
        try
        {
            return Detached.Observe(send(), _failed);
        }
        catch (Exception e)
        {
            _failed(e);
            return Task.CompletedTask;
        }
    }

    public void Dispose() => _timer.Dispose();
}
