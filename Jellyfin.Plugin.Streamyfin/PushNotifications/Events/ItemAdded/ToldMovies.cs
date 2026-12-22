using System;
using System.Collections.Generic;
using System.IO;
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
/// to know it by, and by the movie's ids, which a copy in another library shares. A copy stands
/// beside the file people were told about: once that one is gone, another file replaces it.
/// </remarks>
/// <param name="time">The clock the window is counted on.</param>
/// <param name="there">Whether a file is still there.</param>
internal sealed class ToldMovies(TimeProvider time, Func<string, bool> there)
{
    // The longest a message can be held after its movie came, its minute and the wait for its id,
    // with room to spare: a record is kept that much past the window.
    private static readonly TimeSpan _held = TimeSpan.FromHours(2);
    private readonly object _gate = new();
    private readonly Dictionary<(string Movie, Guid Person), (TimeSpan At, string? File)> _told = [];
    // Counted from a timestamp, which a change of the server's clock does not move.
    private readonly long _origin = time.GetTimestamp();
    private TimeSpan _nextSweep;

    /// <summary>Initializes a new instance of the <see cref="ToldMovies"/> class, on the server's clock and files.</summary>
    internal ToldMovies()
        : this(TimeProvider.System, Path.Exists)
    {
    }

    /// <summary>Notes who a message about a movie goes to.</summary>
    /// <param name="movie">The movie.</param>
    /// <param name="people">Who it goes to, by their Jellyfin user id.</param>
    /// <param name="within">How long it is remembered.</param>
    /// <returns>
    /// Undoes it, for a message that did not go: what was known before is known again.
    /// </returns>
    internal Action Add(Movie movie, IEnumerable<Guid> people, TimeSpan within)
    {
        var known = KeysOf(movie);
        List<((string Movie, Guid Person) Key, (TimeSpan At, string? File)? Before)> noted = [];
        (TimeSpan At, string? File) mine;

        lock (_gate)
        {
            // At most once a minute: a scan announces many movies in a row.
            var now = Now();
            if (now >= _nextSweep)
            {
                foreach (var old in _told.Where(pair => now - pair.Value.At > within + _held).Select(pair => pair.Key).ToArray())
                {
                    _told.Remove(old);
                }

                _nextSweep = now + TimeSpan.FromMinutes(1);
            }

            mine = (now, movie.Path);
            foreach (var person in people)
            {
                foreach (var key in known)
                {
                    noted.Add(((key, person), _told.TryGetValue((key, person), out var before) ? before : null));
                    _told[(key, person)] = mine;
                }
            }
        }

        return () =>
        {
            lock (_gate)
            {
                // Only what still says this message: a later one has its own.
                foreach (var (key, before) in noted.Where(one => _told.TryGetValue(one.Key, out var now) && now == mine))
                {
                    if (before is { } earlier)
                    {
                        _told[key] = earlier;
                    }
                    else
                    {
                        _told.Remove(key);
                    }
                }
            }
        };
    }

    /// <summary>Whether a person was told about a movie, this file or one it is a copy of.</summary>
    /// <param name="movie">The movie.</param>
    /// <param name="person">The person, by their Jellyfin user id.</param>
    /// <param name="within">
    /// How long before the movie came still counts; nothing does within no time at all.
    /// </param>
    /// <param name="held">How long ago the movie came, its message held since.</param>
    /// <returns><c>true</c> when another message would say the same again.</returns>
    internal bool Knows(Movie movie, Guid person, TimeSpan within, TimeSpan held = default)
    {
        if (within <= TimeSpan.Zero)
        {
            return false;
        }

        var known = KeysOf(movie);
        lock (_gate)
        {
            var now = Now();
            return known.Any(key => _told.TryGetValue((key, person), out var told)
                && now - told.At <= within + held
                && (told.File == movie.Path || (told.File is { } file && there(file))));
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
