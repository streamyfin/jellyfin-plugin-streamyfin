using System;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>Recognizes recent replacements without mistaking other titles for them.</summary>
public class RemovedMediaTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>A vanished arrival does not consume the removal needed by its replacement.</summary>
    [Fact]
    public void ADeletedEpisodeLeavesTheRemovalForTheNextArrival()
    {
        var removed = new RemovedMedia();
        var known = new KnownMedia();
        var season = Guid.NewGuid();
        var old = new Episode { Id = Guid.NewGuid(), SeasonId = season, IndexNumber = 1 };
        var replacement = new Episode { Id = Guid.NewGuid(), SeasonId = season, IndexNumber = 1 };
        removed.Remember(old, Now);

        Assert.False(ItemAddedService.EpisodeWasReplaced(old, null, false, removed, known, Now));
        Assert.True(ItemAddedService.EpisodeWasReplaced(old, null, true, removed, known, Now));
        Assert.True(ItemAddedService.EpisodeWasReplaced(replacement, replacement, false, removed, known, Now));
    }

    /// <summary>Less frequent cleanup never extends the matching window.</summary>
    [Fact]
    public void ExpiredRemovalDoesNotMatchBetweenSweeps()
    {
        var removed = new RemovedMedia();
        removed.Remember(new Movie { Path = "/movies/Example/old.mkv" }, Now);
        removed.Remember(new Movie { Path = "/movies/Other/old.mkv" }, Now.AddMinutes(10));
        Assert.False(removed.Take(new Movie { Path = "/movies/Example/new.mkv" }, Now.AddMinutes(10).AddSeconds(1)));
    }

    [Fact]
    public void ANewFileInTheSameMovieFolderReplacesTheRemovedOne()
    {
        var removed = new RemovedMedia();
        removed.Remember(new Movie { Path = "/movies/Example/old.mkv" }, Now);
        Assert.True(removed.Take(new Movie { Path = "/movies/Example/new.mkv" }, Now.AddMinutes(1)));
        Assert.False(removed.Take(new Movie { Path = "/movies/Example/new.mkv" }, Now.AddMinutes(1)));
    }

    [Fact]
    public void AReplacementMustBeRecentAndMatchTheEpisode()
    {
        var removed = new RemovedMedia();
        var season = Guid.NewGuid();
        removed.Remember(new Episode { SeasonId = season, IndexNumber = 1 }, Now);
        Assert.False(removed.Take(new Episode { SeasonId = season, IndexNumber = 2 }, Now));
        Assert.False(removed.Take(new Episode { SeasonId = season, IndexNumber = 1 }, Now.AddMinutes(11)));
    }

    [Fact]
    public void ASharedMovieFolderDoesNotIdentifyAReplacement()
    {
        var removed = new RemovedMedia();
        removed.Remember(new Movie { Path = "/movies/old.mkv", IsInMixedFolder = true }, Now);
        Assert.False(removed.Take(new Movie { Path = "/movies/new.mkv", IsInMixedFolder = true }, Now));
    }
}
