using System;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>Media present before startup can identify an arriving version.</summary>
public class KnownMediaTests
{
    [Fact]
    public void ANewMovieInAnExistingMovieFolderIsRecognized()
    {
        var known = new KnownMedia();
        var old = new Movie { Id = Guid.NewGuid(), Path = "/movies/Example/old.mkv" };
        known.Initialize(() => [old]);

        Assert.False(known.Observe(old));
        Assert.True(known.Observe(new Movie { Id = Guid.NewGuid(), Path = "/movies/Example/new.mkv" }));
        Assert.False(known.Observe(new Movie { Id = Guid.NewGuid(), Path = "/movies/Other/new.mkv" }));
    }

    [Fact]
    public void ARemovedMovieIsNotRememberedForever()
    {
        var known = new KnownMedia();
        var old = new Movie { Id = Guid.NewGuid(), Path = "/movies/Example/old.mkv" };
        known.Initialize(() => [old]);
        known.Remove(old);

        Assert.False(known.Observe(new Movie { Id = Guid.NewGuid(), Path = "/movies/Example/new.mkv" }));
    }

    [Fact]
    public void EpisodesMustMatchShowSeasonAndNumber()
    {
        var known = new KnownMedia();
        var show = Guid.NewGuid();
        known.Initialize(() => [new Episode { Id = Guid.NewGuid(), SeriesId = show, ParentIndexNumber = 1, IndexNumber = 2 }]);
        Assert.False(known.Observe(new Episode { Id = Guid.NewGuid(), SeriesId = show, ParentIndexNumber = 2, IndexNumber = 2 }));
        Assert.True(known.Observe(new Episode { Id = Guid.NewGuid(), SeriesId = show, ParentIndexNumber = 1, IndexNumber = 2 }));
    }

    [Fact]
    public void MoviesInASharedFolderAreNotConfused()
    {
        var known = new KnownMedia();
        known.Initialize(() => [new Movie { Id = Guid.NewGuid(), Path = "/movies/one.mkv", IsInMixedFolder = true }]);
        Assert.False(known.Observe(new Movie { Id = Guid.NewGuid(), Path = "/movies/two.mkv", IsInMixedFolder = true }));
    }
}
