using System;
using System.Collections.Generic;
using System.Threading;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;

/// <summary>
/// Gathers the episodes of a season added within a minute of each other, so that one
/// notification names them all.
/// </summary>
/// <remarks>
/// The callback runs on a <see cref="ITimer"/>, where an exception nobody catches ends the whole
/// server's process, so it is caught here and handed to <c>failed</c>. The episodes are read by
/// the callback while the library scan may still be adding to them, so both go through a lock,
/// and once the callback has them the batch takes no other.
/// </remarks>
public class EpisodeTimer
{
    private readonly List<Episode> _episodes;
    private readonly TimerCallback _callback;
    private readonly Action<Exception> _failed;
    private readonly object _gate = new();
    private bool _closed;

    /// <summary>
    /// Initializes a new instance of the <see cref="EpisodeTimer"/> class.
    /// </summary>
    /// <param name="episodes">The episodes to start from.</param>
    /// <param name="callback">What to do once no episode arrived for a minute.</param>
    /// <param name="failed">What to do with an exception the callback throws.</param>
    /// <param name="time">The clock the minute is counted on.</param>
    public EpisodeTimer(List<Episode> episodes, TimerCallback callback, Action<Exception> failed, TimeProvider? time = null)
    {
        _episodes = episodes;
        _callback = callback;
        _failed = failed;
        time ??= TimeProvider.System;
        Began = time.GetUtcNow().UtcDateTime;
        Timer = time.CreateTimer(Fire, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// How long a batch waits after its last episode, and so the longest pause between two
    /// episodes that arrive together.
    /// </summary>
    internal static readonly TimeSpan Gathers = TimeSpan.FromSeconds(60);

    // Held the way it always was: it fires once, and goes with the countdown.
    private ITimer Timer { get; }

    /// <summary>
    /// Gets when the run of episodes this batch came in began, which says which awaited title
    /// messages were about this arrival (#289).
    /// </summary>
    public DateTime Began { get; init; }

    /// <summary>
    /// Gets the show the episodes belong to, read as they arrived: nothing has to be read for their
    /// message to enter the queue (#395).
    /// </summary>
    internal Guid Show { get; init; }

    /// <summary>
    /// Adds an episode, or replaces the one with its id, and starts the minute again.
    /// </summary>
    /// <param name="episode">The episode added.</param>
    /// <returns><c>false</c> when the batch is closed: the episode belongs to the next one.</returns>
    public bool Add(Episode episode)
    {
        ArgumentNullException.ThrowIfNull(episode);

        lock (_gate)
        {
            if (_closed)
            {
                return false;
            }

            ResetTimer();
            var index = _episodes.FindIndex(e => e.Id == episode.Id);

            if (index == -1)
            {
                _episodes.Add(episode);
            }
            else
            {
                _episodes[index] = episode;
            }

            return true;
        }
    }

    /// <summary>
    /// Takes an episode it already holds again, and starts the minute again.
    /// </summary>
    /// <param name="episode">The episode added again.</param>
    /// <returns><c>false</c> when the batch is closed or does not hold it: nothing changed.</returns>
    internal bool AddAgain(Episode episode)
    {
        ArgumentNullException.ThrowIfNull(episode);

        lock (_gate)
        {
            return !_closed && _episodes.Exists(e => e.Id == episode.Id) && Add(episode);
        }
    }

    /// <summary>
    /// Closes the batch: it takes no other episode and its countdown never ends again.
    /// </summary>
    /// <returns>The episodes, in the order they arrived; none when it was closed before.</returns>
    public IReadOnlyList<Episode> Close()
    {
        lock (_gate)
        {
            if (_closed)
            {
                return [];
            }

            _closed = true;
            Timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return [.. _episodes];
        }
    }

    /// <summary>
    /// Runs the callback, the way the timer does, handing an exception to <c>failed</c>.
    /// </summary>
    /// <param name="state">The timer's state.</param>
    internal void Fire(object? state)
    {
        try
        {
            _callback(state);
        }
        catch (Exception e)
        {
            _failed(e);
        }
    }

    private void ResetTimer() => Timer.Change(Gathers, Timeout.InfiniteTimeSpan);
}
