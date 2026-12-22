using System;
using System.Threading;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// What tells that Jellyfin brought a new title's metadata, and whether the title has an id
/// people wait by (#296, #299).
/// </summary>
public class TitleMetadataTests
{
    /// <summary>A title Jellyfin just added has nothing yet: its name is its folder's.</summary>
    [Fact]
    public void ATitleJustAddedHasNoMetadataYet() => Assert.False(TitleMetadata.Came(new Movie()));

    /// <summary>A refresh Jellyfin stamped asked every provider, whatever they brought.</summary>
    [Fact]
    public void AStampedRefreshBroughtTheMetadata() =>
        Assert.True(TitleMetadata.Came(new Movie { DateLastRefreshed = new DateTime(2026, 12, 22, 8, 0, 0, DateTimeKind.Utc) }));

    /// <summary>
    /// A rating came with the rest, also when Jellyfin left the refresh unstamped because another
    /// provider failed.
    /// </summary>
    [Fact]
    public void ARatingBroughtTheMetadata()
    {
        Assert.True(TitleMetadata.Came(new Movie { OfficialRating = "PG-13" }));
        Assert.True(TitleMetadata.Came(new Movie { CustomRating = "R" }));
        Assert.False(TitleMetadata.Came(new Movie { OfficialRating = string.Empty, CustomRating = string.Empty }));
    }

    /// <summary>
    /// An id is not the metadata: Jellyfin reads one in a folder's name as it adds the title,
    /// before any provider answered.
    /// </summary>
    [Fact]
    public void AnIdAloneIsNotTheMetadata()
    {
        var movie = new Movie();
        movie.ProviderIds[nameof(MetadataProvider.Tmdb)] = "603";

        Assert.True(TitleMetadata.HasId(movie));
        Assert.False(TitleMetadata.Came(movie));
    }

    /// <summary>The ids people wait by are TMDB's and TVDB's, and no other.</summary>
    [Theory]
    [InlineData(nameof(MetadataProvider.Tmdb), "603", true)]
    [InlineData(nameof(MetadataProvider.Tvdb), "603", true)]
    [InlineData(nameof(MetadataProvider.Imdb), "tt0133093", false)]
    public void TheIdsPeopleWaitByAreTmdbAndTvdb(string provider, string id, bool expected)
    {
        var movie = new Movie();
        movie.ProviderIds[provider] = id;

        Assert.Equal(expected, TitleMetadata.HasId(movie));
    }

    /// <summary>
    /// A title's ids are read while Jellyfin writes them, on the timer's thread and the
    /// refresh's: the read waits for the write rather than failing.
    /// </summary>
    /// <remarks>
    /// Found by the second review of #294, through a race test of the queue it had then, which
    /// ended the test run about once in a hundred: Jellyfin keeps an item's ids in a plain
    /// dictionary and writes them in place during a refresh, so a read that meets the write
    /// throws "Collection was modified". On a server, that lost the batch of episodes being read.
    /// </remarks>
    [Fact]
    public void ATitlesIdsAreReadWhileJellyfinWritesThem()
    {
        var movie = new Movie { Id = Guid.NewGuid() };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        Exception? failed = null;

        var writing = new Thread(() =>
        {
            for (var i = 0; !stop.IsCancellationRequested; i++)
            {
                movie.ProviderIds[$"Other{i % 64}"] = "1";
                movie.ProviderIds.Remove($"Other{(i + 32) % 64}");
            }
        });

        writing.Start();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                TitleMetadata.HasId(movie);
            }
        }
        catch (Exception e)
        {
            failed = e;
        }

        writing.Join();
        Assert.Null(failed);
    }
}
