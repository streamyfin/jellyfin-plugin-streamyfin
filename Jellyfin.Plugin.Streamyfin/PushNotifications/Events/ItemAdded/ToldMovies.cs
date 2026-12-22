using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.Entities.Movies;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;

/// <summary>
/// Who was told lately that a movie arrived, so the same movie added again is not news to them
/// (#308).
/// </summary>
/// <remarks>
/// Jellyfin can add one file twice within minutes: when its monitor sees the folder, then in its
/// walk over the library. Known by the file's path, which its first message may be all there is
/// to know it by, and by its ids, which a copy in another library shares.
/// </remarks>
/// <param name="time">The clock the window is counted on.</param>
internal sealed class ToldMovies(TimeProvider time)
{
    private readonly object _gate = new();
    private readonly Dictionary<(string Movie, Guid Person), TimeSpan> _told = [];
    // Counted from a timestamp, which a change of the server's clock does not move.
    private readonly long _origin = time.GetTimestamp();
    private TimeSpan _nextSweep;

    /// <summary>Notes who a message about a movie goes to.</summary>
    /// <param name="movie">The movie.</param>
    /// <param name="people">Who it goes to, by their Jellyfin user id.</param>
    /// <param name="within">How long it is remembered.</param>
    internal void Add(Movie movie, IEnumerable<Guid> people, TimeSpan within)
    {
        var known = KeysOf(movie);
        lock (_gate)
        {
            // At most once a minute: a scan announces many movies in a row.
            var now = Now();
            if (now >= _nextSweep)
            {
                foreach (var old in _told.Where(pair => now - pair.Value > within).Select(pair => pair.Key).ToArray())
                {
                    _told.Remove(old);
                }

                _nextSweep = now + TimeSpan.FromMinutes(1);
            }

            foreach (var person in people)
            {
                foreach (var key in known)
                {
                    _told[(key, person)] = now;
                }
            }
        }
    }

    /// <summary>Forgets a message that did not go.</summary>
    /// <param name="movie">The movie.</param>
    /// <param name="people">Who it was to go to.</param>
    internal void TakeBack(Movie movie, IEnumerable<Guid> people)
    {
        var known = KeysOf(movie);
        lock (_gate)
        {
            foreach (var person in people)
            {
                foreach (var key in known)
                {
                    _told.Remove((key, person));
                }
            }
        }
    }

    /// <summary>Whether a person was told about a movie, this file or a copy of it.</summary>
    /// <param name="movie">The movie.</param>
    /// <param name="person">The person, by their Jellyfin user id.</param>
    /// <param name="within">How long ago still counts; nothing does within no time at all.</param>
    /// <returns><c>true</c> when another message would say the same again.</returns>
    internal bool Knows(Movie movie, Guid person, TimeSpan within)
    {
        if (within <= TimeSpan.Zero)
        {
            return false;
        }

        var known = KeysOf(movie);
        lock (_gate)
        {
            var now = Now();
            return known.Any(key => _told.TryGetValue((key, person), out var at) && now - at <= within);
        }
    }

    private TimeSpan Now() => time.GetElapsedTime(_origin);

    private static List<string> KeysOf(Movie movie)
    {
        var (tmdb, tvdb) = AwaitedTitleAnnouncer.IdsOf(movie);
        List<string> keys = [];
        if (!string.IsNullOrEmpty(movie.Path)) keys.Add($"path:{movie.Path}");
        if (tmdb is not null) keys.Add($"tmdb:{tmdb}");
        if (tvdb is not null) keys.Add($"tvdb:{tvdb}");
        return keys;
    }
}
