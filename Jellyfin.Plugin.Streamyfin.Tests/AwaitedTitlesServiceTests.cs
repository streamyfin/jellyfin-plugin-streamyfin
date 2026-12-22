using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// Which update settles a title added before it had its ids (#225).
/// </summary>
[Collection(StaticLibrary.Name)]
public class AwaitedTitlesServiceTests
{
    private static readonly DateTime Now = new(2026, 10, 8, 2, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// A show waits under its own id, from its first episode. Its ids come with its own
    /// update, and an episode's update stands for the show too, as when it was added.
    /// </summary>
    [Fact]
    public void AShowIsSettledByItsOwnUpdateOrAnEpisodes()
    {
        var show = new Series { Id = Guid.NewGuid() };
        var episode = new Episode { Id = Guid.NewGuid(), SeriesId = show.Id };
        var pending = new PendingTitles(TimeSpan.FromHours(24));
        pending.Add(show.Id, Now);

        Assert.Same(show, AwaitedTitleAnnouncer.SettledBy(pending, show, Now));
        Assert.Same(show, MediaNotificationTests.WithLibrary([show], () => AwaitedTitleAnnouncer.SettledBy(pending, episode, Now)));
    }

    /// <summary>
    /// A movie is settled by its own update.
    /// </summary>
    [Fact]
    public void AMovieIsSettledByItsOwnUpdate()
    {
        var movie = new Movie { Id = Guid.NewGuid() };
        var pending = new PendingTitles(TimeSpan.FromHours(24));
        pending.Add(movie.Id, Now);

        Assert.Same(movie, AwaitedTitleAnnouncer.SettledBy(pending, movie, Now));
    }

    /// <summary>
    /// An update of a title nobody waits for settles nothing.
    /// </summary>
    [Fact]
    public void AnUpdateNobodyWaitsForSettlesNothing()
    {
        var pending = new PendingTitles(TimeSpan.FromHours(24));
        pending.Add(Guid.NewGuid(), Now);

        Assert.Null(AwaitedTitleAnnouncer.SettledBy(pending, new Movie { Id = Guid.NewGuid() }, Now));
        Assert.Null(AwaitedTitleAnnouncer.SettledBy(pending, new Season { Id = Guid.NewGuid() }, Now));
    }

    /// <summary>
    /// A title added before a restart, whose ids had not come, is still settled by the update that
    /// brings them (#295).
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATitleWithoutIdsIsWatchedAgainAfterARestart()
    {
        var movie = new Movie { Id = Guid.NewGuid() };
        var announcer = await Started(() => [movie.Id]);

        Assert.Same(movie, announcer.SettledBy(movie, DateTime.UtcNow));
        Assert.Null(announcer.SettledBy(new Movie { Id = Guid.NewGuid() }, DateTime.UtcNow));
    }

    /// <summary>
    /// A library that cannot be read does not keep the server from starting.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ALibraryThatCannotBeReadDoesNotStopTheStart()
    {
        var announcer = await Started(() => throw new InvalidOperationException("no library"));

        Assert.Null(announcer.SettledBy(new Movie { Id = Guid.NewGuid() }, DateTime.UtcNow));
    }

    // The announcer of a service just started on a library, which answers which titles have no id.
    private static async Task<AwaitedTitleAnnouncer> Started(Func<Guid[]> unidentified)
    {
        var library = DispatchProxy.Create<ILibraryManager, UnidentifiedStub>();
        ((UnidentifiedStub)(object)library).Unidentified = unidentified;
        var announcer = new AwaitedTitleAnnouncer(library, null!, null!, new LocalizationHelper(null, null), NullLogger<AwaitedTitleAnnouncer>.Instance);
        await new AwaitedTitlesService(library, announcer).StartAsync(CancellationToken.None);
        return announcer;
    }

    /// <summary>
    /// An <see cref="ILibraryManager"/> that answers only which movies and shows have neither id.
    /// </summary>
    public class UnidentifiedStub : DispatchProxy
    {
        /// <summary>Gets or sets what it answers.</summary>
        public Func<Guid[]> Unidentified { get; set; } = () => [];

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(ILibraryManager.GetItemIds)
                ? args is [InternalItemsQuery { HasTmdbId: false, HasTvdbId: false }] ? Unidentified() : Array.Empty<Guid>()
                : null;
    }
}
