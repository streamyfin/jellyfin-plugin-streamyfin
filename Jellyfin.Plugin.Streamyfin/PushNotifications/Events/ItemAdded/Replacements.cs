using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;

/// <summary>
/// Which of the movies and episodes that arrive take the place of a file people already heard of.
/// </summary>
/// <remarks>
/// Jellyfin removes the item of a file that is gone and adds one for the file that took its
/// place, in one pass over the folder: the removal first, or right after for a movie with
/// several versions. So the removals of the last minutes are all there is to remember, and a
/// second version put beside a file that stays replaces nothing.
/// </remarks>
/// <param name="time">The clock removals are counted on.</param>
internal sealed class Replacements(TimeProvider time)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private readonly object _gate = new();
    // What arrived and has no message yet, by id: when, and the removal it answers, if any.
    private readonly Dictionary<Guid, (TimeSpan At, (string Key, TimeSpan At)? Replaces)> _arrived = [];
    // What was removed: when, and when people were told of the file that took its place.
    private readonly Dictionary<string, (TimeSpan At, TimeSpan? Told)> _removed = new(StringComparer.Ordinal);
    // Counted from a timestamp, which a change of the server's clock does not move.
    private readonly long _origin = time.GetTimestamp();
    private TimeSpan _nextSweep;

    /// <summary>Notes a movie or an episode that arrived, until its message goes.</summary>
    /// <param name="item">What arrived.</param>
    /// <param name="number">An episode's number, when Jellyfin has not given it one yet.</param>
    /// <returns><c>false</c> when it was noted already, and its message has not gone.</returns>
    internal bool Arrived(BaseItem item, int? number = null)
    {
        lock (_gate)
        {
            var first = _arrived.TryAdd(item.Id, (Now(), null));
            Look(item, number);
            return first;
        }
    }

    /// <summary>Looks again for the file an arrival replaces, as its message is written.</summary>
    /// <param name="item">What arrived.</param>
    /// <param name="number">An episode's number, when Jellyfin has not given it one yet.</param>
    internal void LookAgain(BaseItem item, int? number = null)
    {
        lock (_gate)
        {
            Look(item, number);
        }
    }

    /// <summary>Whether an arrival whose message has not gone replaces a file. Changes nothing.</summary>
    /// <param name="id">What arrived.</param>
    /// <returns>Whether it replaces a file.</returns>
    internal bool Replaces(Guid id)
    {
        lock (_gate)
        {
            return _arrived.TryGetValue(id, out var arrival) && arrival.Replaces is not null;
        }
    }

    /// <summary>Takes an arrival off, as its message goes or once it never will.</summary>
    /// <param name="id">What arrived.</param>
    /// <returns>Whether it replaces a file.</returns>
    internal bool Announced(Guid id)
    {
        lock (_gate)
        {
            if (!_arrived.Remove(id, out var arrival) || arrival.Replaces is not { } answered)
            {
                return false;
            }

            // Answered: what arrives from now on stands beside the new file. A later removal,
            // another version of the movie, waits for its own.
            if (_removed.TryGetValue(answered.Key, out var removal) && removal.At == answered.At)
            {
                _removed[answered.Key] = removal with { Told = Now() };
            }

            return true;
        }
    }

    /// <summary>Remembers what was removed, if anybody heard of it.</summary>
    /// <param name="item">What was removed.</param>
    internal void Removed(BaseItem item)
    {
        // A file still there was not replaced: on 10.11 a second version put beside a movie's
        // first removes the first one's item when it becomes the main one.
        if (item.IsVirtualItem || Key(item, null) is not { } key || Path.Exists(item.Path))
        {
            return;
        }

        lock (_gate)
        {
            // Replaced before its message went, it leaves its place to a file that is still new
            // to everybody, unless it had replaced one itself.
            if (_arrived.TryGetValue(item.Id, out var arrival))
            {
                if (arrival.Replaces is null)
                {
                    return;
                }

                // Nobody will be told of this one: the removal below waits for the next.
                _arrived[item.Id] = arrival with { Replaces = null };
            }

            // At most once a minute: a whole library can go at once.
            var now = Now();
            if (now >= _nextSweep)
            {
                foreach (var old in _removed.Where(pair => now - pair.Value.At > Window).Select(pair => pair.Key).ToArray())
                {
                    _removed.Remove(old);
                }

                _nextSweep = now + TimeSpan.FromMinutes(1);
            }

            _removed[key] = (now, null);
        }
    }

    // Under the lock.
    private void Look(BaseItem item, int? number)
    {
        if (_arrived.TryGetValue(item.Id, out var arrival)
            && arrival.Replaces is null
            && Key(item, number) is { } key
            && _removed.TryGetValue(key, out var removal)
            && Now() - removal.At <= Window
            && !(removal.Told < arrival.At))
        {
            _arrived[item.Id] = arrival with { Replaces = (key, removal.At) };
        }
    }

    private TimeSpan Now() => time.GetElapsedTime(_origin);

    // A movie by its own folder, which a DVD or a Blu-ray is, and an episode by its number in
    // its season. A folder that holds several movies says nothing about which one arrived.
    private static string? Key(BaseItem item, int? number) => item switch
    {
        Movie { IsInMixedFolder: false, Path.Length: > 0 } movie => $"movie:{movie.ContainingFolderPath}",
        Episode { SeasonId: var season } episode when season != Guid.Empty && (episode.IndexNumber ?? number) is { } known => $"episode:{season:N}:{known}",
        _ => null
    };
}
