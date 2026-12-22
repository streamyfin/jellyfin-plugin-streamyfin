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
    private readonly Dictionary<(string Movie, Guid Person), Told> _told = [];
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
        List<Told> noted = [];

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

            foreach (var person in people)
            {
                foreach (var key in known)
                {
                    var told = new Told(now, movie.Path, _told.GetValueOrDefault((key, person)));
                    noted.Add(told);
                    _told[(key, person)] = told;
                }
            }
        }

        return () =>
        {
            lock (_gate)
            {
                noted.ForEach(told => told.Failed = true);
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
            var told = known
                .Select(key => Standing(key, person))
                .FirstOrDefault(told => told is not null
                    && now - told.At <= within + held
                    && (told.File == movie.Path || (told.File is { } file && there(file))));
            if (told is null)
            {
                return false;
            }

            // An id this file got since its message is one more thing to know a later copy by.
            foreach (var key in known.Where(key => told.File == movie.Path && Standing(key, person) is null))
            {
                _told[(key, person)] = told;
            }

            return true;
        }
    }

    // The last message about it that went, or may still go.
    private Told? Standing(string movie, Guid person)
    {
        var told = _told.GetValueOrDefault((movie, person));
        while (told is { Failed: true })
        {
            told = told.Before;
        }

        return told;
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

    private sealed class Told(TimeSpan at, string? file, Told? before)
    {
        internal TimeSpan At { get; } = at;

        internal string? File { get; } = file;

        internal Told? Before { get; } = before;

        internal bool Failed { get; set; }
    }
}
