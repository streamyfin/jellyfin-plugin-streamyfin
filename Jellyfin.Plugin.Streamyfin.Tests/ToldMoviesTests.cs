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

    public ToldMoviesTests() => _told = new ToldMovies(_clock);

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

    /// <summary>A message that reached nobody leaves them to be told by the next one.</summary>
    [Fact]
    public void AMessageThatDidNotGoToldNobody()
    {
        var film = Film("/movies/Example/film.mkv", tmdb: 19);
        _told.Add(film, [_alex, _dana], _hour);
        _told.TakeBack(film, [_alex]);

        Assert.False(_told.Knows(film, _alex, _hour));
        Assert.True(_told.Knows(film, _dana, _hour));
    }

    private static Movie Film(string path, int? tmdb = null) => new()
    {
        Id = Guid.NewGuid(),
        Path = path,
        ProviderIds = tmdb is { } id ? new Dictionary<string, string> { ["Tmdb"] = $"{id}" } : []
    };
}
