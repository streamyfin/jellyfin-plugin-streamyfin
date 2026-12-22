using System;
using System.IO;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>Recognizes a file that takes another's place, and nothing else.</summary>
public class ReplacementsTests
{
    private readonly TestClock _clock = new();
    private readonly Replacements _replacements;

    public ReplacementsTests() => _replacements = new Replacements(_clock);

    [Fact]
    public void ANewFileInAMoviesFolderReplacesTheRemovedOne()
    {
        _replacements.Removed(Film("/movies/Example/old.mkv"));
        _clock.Advance(TimeSpan.FromMinutes(1));

        Assert.True(Replaces(Film("/movies/Example/new.mkv")));
        Assert.False(Replaces(Film("/movies/Other/new.mkv")));
    }

    /// <summary>Jellyfin 12 removes a movie with several versions once the new file is added.</summary>
    [Fact]
    public void ARemovalRightAfterTheArrivalCounts()
    {
        var arrived = Film("/movies/Example/new.mkv");
        _replacements.Arrived(arrived);
        _replacements.Removed(Film("/movies/Example/old.mkv"));
        _replacements.LookAgain(arrived);

        Assert.True(_replacements.Announced(arrived.Id));
    }

    /// <summary>A film that arrives with two versions, or gets a second one, replaces nothing.</summary>
    [Fact]
    public void AVersionBesideAnotherIsNotAReplacement()
    {
        _replacements.Arrived(Film("/movies/Example/1080p.mkv"));

        Assert.False(Replaces(Film("/movies/Example/2160p.mkv")));
    }

    /// <summary>
    /// Jellyfin 10.11 removes the item of a film's main version when a second one, put beside
    /// it, takes its place. Its file is still there, so nothing was replaced.
    /// </summary>
    [Fact]
    public void AVersionThatBecomesTheMainOneReplacesNothing()
    {
        var folder = Directory.CreateTempSubdirectory("streamyfin-");
        try
        {
            var first = Path.Combine(folder.FullName, "1080p.mkv");
            File.WriteAllText(first, string.Empty);
            _replacements.Removed(Film(first));
            Assert.False(Replaces(Film(Path.Combine(folder.FullName, "2160p.mkv"))));

            File.Delete(first);
            _replacements.Removed(Film(first));
            Assert.True(Replaces(Film(Path.Combine(folder.FullName, "720p.mkv"))));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>
    /// Once people were told of the new file, a version put beside it is a new one. What came
    /// before they were told, the other new version of the same upgrade, is still part of it.
    /// </summary>
    [Fact]
    public void ARemovalPeopleWereToldAboutIsNotUsedAgain()
    {
        var other = Film("/movies/Example/720p.mkv");
        _replacements.Removed(Film("/movies/Example/old.mkv"));
        _replacements.Arrived(other);
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(Replaces(Film("/movies/Example/1080p.mkv")));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(Replaces(Film("/movies/Example/2160p.mkv")));
        _replacements.LookAgain(other);
        Assert.True(_replacements.Announced(other.Id));
    }

    /// <summary>
    /// The message about one new file answers the removal that file came after, and not a later
    /// one of the same movie, another of its versions, whose own new file is still to come.
    /// </summary>
    [Fact]
    public void AMessageAnswersOnlyTheRemovalItsFileCameAfter()
    {
        var first = Film("/movies/Example/1080p new.mkv");
        _replacements.Removed(Film("/movies/Example/1080p.mkv"));
        _replacements.Arrived(first);
        _clock.Advance(TimeSpan.FromSeconds(30));
        _replacements.Removed(Film("/movies/Example/2160p.mkv"));
        _clock.Advance(TimeSpan.FromSeconds(30));
        _replacements.LookAgain(first);
        Assert.True(_replacements.Announced(first.Id));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(Replaces(Film("/movies/Example/2160p new.mkv")));
    }

    /// <summary>
    /// A new file that goes before its message leaves nobody told, so the one after it still
    /// replaces the first.
    /// </summary>
    [Fact]
    public void ANewFileGoneBeforeItsMessageToldNobody()
    {
        var gone = Film("/movies/Example/1080p.mkv");
        _replacements.Removed(Film("/movies/Example/old.mkv"));
        _replacements.Arrived(gone);
        _replacements.Removed(gone);
        _clock.Advance(TimeSpan.FromMinutes(1));
        _replacements.Announced(gone.Id);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(Replaces(Film("/movies/Example/2160p.mkv")));
    }

    /// <summary>
    /// A film whose file is replaced before anybody heard of it is still new to them, however
    /// many times that happens.
    /// </summary>
    [Fact]
    public void AFileReplacedBeforeItsMessageLeavesTheNextOneNew()
    {
        var first = Film("/movies/Example/first.mkv");
        var second = Film("/movies/Example/second.mkv");
        _replacements.Arrived(first);
        _replacements.Removed(first);
        _replacements.Announced(first.Id);
        _replacements.Arrived(second);
        Assert.False(_replacements.Announced(second.Id));

        // Announced now, so the one after it is an update.
        _replacements.Removed(second);
        Assert.True(Replaces(Film("/movies/Example/third.mkv")));
    }

    /// <summary>An upgrade that is itself replaced before its message is still an upgrade.</summary>
    [Fact]
    public void AnUpgradeReplacedBeforeItsMessageLeavesAnUpgrade()
    {
        _replacements.Removed(Film("/movies/Example/old.mkv"));
        _clock.Advance(TimeSpan.FromMinutes(9));
        var upgrade = Film("/movies/Example/upgrade.mkv");
        _replacements.Arrived(upgrade);
        _clock.Advance(TimeSpan.FromMinutes(2));
        _replacements.Removed(upgrade);

        Assert.True(Replaces(Film("/movies/Example/repack.mkv")));
    }

    /// <summary>Jellyfin can add a movie twice before its message goes: it gets one, not two.</summary>
    [Fact]
    public void AMovieAddedTwiceIsNotedOnce()
    {
        _replacements.Removed(Film("/movies/Example/old.mkv"));
        var movie = Film("/movies/Example/new.mkv");

        Assert.True(_replacements.Arrived(movie));
        Assert.False(_replacements.Arrived(movie));
        Assert.True(_replacements.Announced(movie.Id));
        Assert.True(_replacements.Arrived(movie));
    }

    /// <summary>
    /// A DVD's or a Blu-ray's path is its own folder: by the folder above, every disc of the
    /// library was the same movie.
    /// </summary>
    /// <param name="disc">What the folder holds.</param>
    [Theory]
    [InlineData(VideoType.Dvd)]
    [InlineData(VideoType.BluRay)]
    public void ADiscIsKnownByItsOwnFolder(VideoType disc)
    {
        _replacements.Removed(Film("/movies/Example", disc));

        Assert.False(Replaces(Film("/movies/Other", disc)));
        Assert.True(Replaces(Film("/movies/Example/new.mkv")));
    }

    [Fact]
    public void AFolderOfSeveralMoviesSaysNothing()
    {
        var old = Film("/movies/old.mkv");
        var arrived = Film("/movies/new.mkv");
        old.IsInMixedFolder = arrived.IsInMixedFolder = true;
        _replacements.Removed(old);

        Assert.False(Replaces(arrived));
    }

    [Fact]
    public void AnEpisodeMatchesByItsSeasonAndNumber()
    {
        var season = Guid.NewGuid();
        _replacements.Removed(Episode(season, 1));

        Assert.True(Replaces(Episode(season, 1)));
        Assert.False(Replaces(Episode(season, 2)));
        Assert.False(Replaces(Episode(Guid.NewGuid(), 1)));
    }

    /// <summary>A scan numbers an episode after it added it: its file's name says it until then.</summary>
    [Fact]
    public void AnEpisodeWithoutItsNumberYetMatchesByItsFilesName()
    {
        var season = Guid.NewGuid();
        _replacements.Removed(Episode(season, 1));

        Assert.False(Replaces(Episode(season, null)));
        Assert.True(Replaces(Episode(season, null), number: 1));
        Assert.False(Replaces(Episode(season, null), number: 2));
    }

    /// <summary>The episode Jellyfin shows as missing goes when its file comes, which is no upgrade.</summary>
    [Fact]
    public void AMissingEpisodeThatArrivesIsNew()
    {
        var season = Guid.NewGuid();
        var missing = Episode(season, 1);
        missing.IsVirtualItem = true;
        _replacements.Removed(missing);

        Assert.False(Replaces(Episode(season, 1)));
    }

    /// <summary>Ten minutes, whether or not another removal swept the old ones meanwhile.</summary>
    [Fact]
    public void AnOldRemovalSaysNothing()
    {
        _replacements.Removed(Film("/movies/Example/old.mkv"));
        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.True(Replaces(Film("/movies/Example/new.mkv")));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(Replaces(Film("/movies/Example/new.mkv")));
        _replacements.Removed(Film("/movies/Other/old.mkv"));
        Assert.False(Replaces(Film("/movies/Example/new.mkv")));
    }

    private bool Replaces(BaseItem item, int? number = null)
    {
        _replacements.Arrived(item, number);
        return _replacements.Announced(item.Id);
    }

    private static Movie Film(string path, VideoType type = VideoType.VideoFile) =>
        new() { Id = Guid.NewGuid(), Path = path, VideoType = type };

    private static Episode Episode(Guid season, int? number) =>
        new() { Id = Guid.NewGuid(), SeasonId = season, IndexNumber = number };
}
