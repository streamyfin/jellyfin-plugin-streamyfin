using System;
using System.Collections.Generic;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;
using MediaBrowser.Controller.Entities.Movies;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>A movie Jellyfin adds twice is announced once to each person (#308).</summary>
public class ToldMoviesTests
{
    private static readonly TimeSpan _hour = TimeSpan.FromHours(1);
    private readonly TestClock _clock = new();
    private readonly ToldMovies _told;
    private readonly Guid _alex = Guid.NewGuid();
    private readonly Guid _dana = Guid.NewGuid();

    private readonly HashSet<string> _gone = [];

    public ToldMoviesTests() => _told = new ToldMovies(_clock, file => !_gone.Contains(file));

    /// <summary>The same file, added again, with or without the id its metadata brought since.</summary>
    [Fact]
    public void TheSameFileAddedAgainLeavesOutWhoWasTold()
    {
        _told.Add(Film("/movies/Example/film.mkv"), [_alex], _hour);

        Assert.True(_told.Knows(Film("/movies/Example/film.mkv", tmdb: 19), _alex, _hour));
        Assert.False(_told.Knows(Film("/movies/Example/film.mkv"), _dana, _hour));
        Assert.False(_told.Knows(Film("/movies/Other/film.mkv"), _alex, _hour));
    }

    /// <summary>A copy in another library is another file: the movie's id tells it is the same.</summary>
    [Fact]
    public void ACopyElsewhereIsKnownByTheMoviesId()
    {
        _told.Add(Film("/movies/Example/film.mkv", tmdb: 19), [_alex], _hour);

        Assert.True(_told.Knows(Film("/movies-4k/Example/film.mkv", tmdb: 19), _alex, _hour));
        Assert.False(_told.Knows(Film("/movies-4k/Example/film.mkv", tmdb: 20), _alex, _hour));
    }

    /// <summary>After the window, and with a window of nothing, everybody is told again.</summary>
    [Fact]
    public void TheWindowEnds()
    {
        var film = Film("/movies/Example/film.mkv", tmdb: 19);
        _told.Add(film, [_alex], _hour);
        Assert.False(_told.Knows(film, _alex, TimeSpan.Zero));

        _clock.Advance(_hour);
        Assert.True(_told.Knows(film, _alex, _hour));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_told.Knows(film, _alex, _hour));
    }

    /// <summary>The window is counted to when the copy came, not to when its message goes.</summary>
    [Fact]
    public void ACopyHeldForItsIdKeepsItsWindow()
    {
        var film = Film("/movies/Example/film.mkv", tmdb: 19);
        _told.Add(film, [_alex], _hour);
        _clock.Advance(TimeSpan.FromMinutes(62));
        _told.Add(Film("/movies/Other/film.mkv"), [_alex], _hour);

        Assert.True(_told.Knows(film, _alex, _hour, held: TimeSpan.FromMinutes(10)));
        Assert.False(_told.Knows(film, _alex, _hour, held: TimeSpan.FromMinutes(1)));
    }

    /// <summary>
    /// A message that did not go leaves them to be told by the next one, unless an earlier one
    /// had told them.
    /// </summary>
    [Fact]
    public void AMessageThatDidNotGoToldNobody()
    {
        var film = Film("/movies/Example/film.mkv", tmdb: 19);
        _told.Add(film, [_dana], _hour);
        _clock.Advance(TimeSpan.FromMinutes(50));
        _told.Add(film, [_alex, _dana], _hour)();

        Assert.False(_told.Knows(film, _alex, _hour));
        Assert.True(_told.Knows(film, _dana, _hour));
        _clock.Advance(TimeSpan.FromMinutes(11));
        Assert.False(_told.Knows(film, _dana, _hour));
    }

    /// <summary>
    /// Another file of a movie whose first is gone is no copy: it is told, also where Jellyfin
    /// says nothing of a replacement, as with several movies in one folder.
    /// </summary>
    [Fact]
    public void AFileThatTakesThePlaceOfOneGoneIsNews()
    {
        _told.Add(Film("/movies/film.mkv", tmdb: 19), [_alex], _hour);
        Assert.True(_told.Knows(Film("/movies/film-4k.mkv", tmdb: 19), _alex, _hour));

        _gone.Add("/movies/film.mkv");
        Assert.False(_told.Knows(Film("/movies/film-4k.mkv", tmdb: 19), _alex, _hour));
    }

    /// <summary>
    /// Two messages in flight that both fail tell nobody, whichever fails first.
    /// </summary>
    /// <param name="earlierFirst">Whether the earlier one is the first to fail.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TwoMessagesThatDidNotGoToldNobody(bool earlierFirst)
    {
        var film = Film("/movies/Example/film.mkv", tmdb: 19);
        var earlier = _told.Add(film, [_alex], _hour);
        _clock.Advance(TimeSpan.FromSeconds(1));
        var later = _told.Add(film, [_alex], _hour);

        (earlierFirst ? earlier : later)();
        Assert.True(_told.Knows(film, _alex, _hour));
        (earlierFirst ? later : earlier)();
        Assert.False(_told.Knows(film, _alex, _hour));
    }

    /// <summary>
    /// A file told about before its id was known, then added again with it, makes a copy known by
    /// that id, for as long as the first message counts and unless it did not go.
    /// </summary>
    [Fact]
    public void AnIdThatCameWithTheSecondArrivalFindsACopy()
    {
        var undo = _told.Add(Film("/movies/Example/film.mkv"), [_alex], _hour);
        _clock.Advance(TimeSpan.FromMinutes(50));
        var copy = Film("/movies-4k/Example/film.mkv", tmdb: 19);
        Assert.False(_told.Knows(copy, _alex, _hour));

        Assert.True(_told.Knows(Film("/movies/Example/film.mkv", tmdb: 19), _alex, _hour));
        Assert.True(_told.Knows(copy, _alex, _hour));
        Assert.False(_told.Knows(copy, _dana, _hour));

        undo();
        Assert.False(_told.Knows(copy, _alex, _hour));
    }

    /// <summary>
    /// The id also finds a copy when an earlier file had it, gone since or announced too long ago.
    /// </summary>
    /// <param name="gone">Whether the earlier file is gone, rather than its window over.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnIdFindsACopyPastAnEarlierFileThatNoLongerCounts(bool gone)
    {
        _told.Add(Film("/movies/earlier.mkv", tmdb: 19), [_alex], _hour);
        _clock.Advance(TimeSpan.FromMinutes(gone ? 1 : 61));
        if (gone)
        {
            _gone.Add("/movies/earlier.mkv");
        }

        _told.Add(Film("/movies/film.mkv"), [_alex], _hour);

        Assert.True(_told.Knows(Film("/movies/film.mkv", tmdb: 19), _alex, _hour));
        Assert.True(_told.Knows(Film("/movies-4k/film.mkv", tmdb: 19), _alex, _hour));
    }

    private static Movie Film(string path, int? tmdb = null) => new()
    {
        Id = Guid.NewGuid(),
        Path = path,
        ProviderIds = tmdb is { } id ? new Dictionary<string, string> { ["Tmdb"] = $"{id}" } : []
    };
}
