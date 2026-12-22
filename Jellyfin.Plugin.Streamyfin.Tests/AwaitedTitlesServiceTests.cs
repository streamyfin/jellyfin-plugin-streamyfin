using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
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
    /// A show arrives with its first episode, so an empty one is not watched after a restart.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AShowWithoutAnEpisodeIsNotWatchedAfterARestart()
    {
        var show = Identified();
        var empty = Identified();
        var announcer = await Started(() => [], () => [show.Id, empty.Id], show.Id);

        Assert.Same(show, announcer.SettledBy(show, DateTime.UtcNow));
        Assert.Null(announcer.SettledBy(empty, DateTime.UtcNow));
    }

    /// <summary>
    /// The start asks the library twice, however many shows have no id: a library identified by
    /// AniDB alone has them all in that case, and the server waits for the answers.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheStartDoesNotAskAboutEachShow()
    {
        var asked = 0;
        var show = new Series { Id = Guid.NewGuid() };
        var announcer = await Started(() => [], () => [show.Id, .. Enumerable.Range(0, 50).Select(_ => Guid.NewGuid())], asked: () => asked++);

        Assert.Equal(2, asked);

        // An episode's own update says that its show has one.
        var episode = new Episode { Id = Guid.NewGuid(), SeriesId = show.Id };
        Assert.Same(show, MediaNotificationTests.WithLibrary([show], () => announcer.SettledBy(episode, DateTime.UtcNow)));
        Assert.Equal(2, asked);

        // Nor is it asked while the id has not come: a refresh updates every show.
        Assert.Null(announcer.SettledBy(show, DateTime.UtcNow));
        Assert.Equal(2, asked);
    }

    /// <summary>
    /// A show whose episodes cannot be read when its id comes is still settled: nothing else
    /// would tell the people waiting for it.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AShowWhoseEpisodesCannotBeReadIsStillSettled()
    {
        var show = Identified();
        var reading = false;
        var announcer = await Started(() => [], () => [show.Id], asked: () =>
        {
            if (reading)
            {
                throw new InvalidOperationException("database is locked");
            }
        });
        reading = true;

        Assert.Same(show, announcer.SettledBy(show, DateTime.UtcNow));
    }

    /// <summary>
    /// Shows that cannot be read leave the movies watched.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ShowsThatCannotBeReadLeaveTheMoviesWatched()
    {
        var movie = new Movie { Id = Guid.NewGuid() };
        var announcer = await Started(() => [movie.Id], () => throw new InvalidOperationException("no shows"));

        Assert.Same(movie, announcer.SettledBy(movie, DateTime.UtcNow));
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

    // A show whose id has just come.
    private static Series Identified() => new() { Id = Guid.NewGuid(), ProviderIds = new() { ["Tmdb"] = "1399" } };

    // The announcer of a service just started on a library, which answers which titles have no id.
    private static async Task<AwaitedTitleAnnouncer> Started(Func<Guid[]> movies, Func<Guid[]>? shows = null, Guid withEpisode = default, Action? asked = null)
    {
        var library = DispatchProxy.Create<ILibraryManager, UnidentifiedStub>();
        var stub = (UnidentifiedStub)(object)library;
        (stub.Movies, stub.Shows, stub.WithEpisode, stub.Asked) = (movies, shows ?? (() => []), withEpisode, asked);
        var announcer = new AwaitedTitleAnnouncer(library, null!, null!, new LocalizationHelper(null, null), NullLogger<AwaitedTitleAnnouncer>.Instance);
        await new AwaitedTitlesService(library, announcer).StartAsync(CancellationToken.None);
        return announcer;
    }

    /// <summary>
    /// An <see cref="ILibraryManager"/> that answers only which movies and shows have neither id,
    /// and which show has an episode.
    /// </summary>
    public class UnidentifiedStub : DispatchProxy
    {
        /// <summary>Gets or sets the movies without an id.</summary>
        public Func<Guid[]> Movies { get; set; } = () => [];

        /// <summary>Gets or sets the shows without an id.</summary>
        public Func<Guid[]> Shows { get; set; } = () => [];

        /// <summary>Gets or sets the show that has an episode.</summary>
        public Guid WithEpisode { get; set; }

        /// <summary>Gets or sets what to do each time the library is asked.</summary>
        public Action? Asked { get; set; }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(ILibraryManager.GetItemIds))
            {
                return null;
            }

            Asked?.Invoke();
            return args switch
            {
                [InternalItemsQuery { HasTmdbId: false, HasTvdbId: false, IncludeItemTypes: [BaseItemKind.Movie] }] => Movies(),
                [InternalItemsQuery { HasTmdbId: false, HasTvdbId: false, IncludeItemTypes: [BaseItemKind.Series] }] => Shows(),
                [InternalItemsQuery { IsVirtualItem: false, AncestorIds: [var show], IncludeItemTypes: [BaseItemKind.Episode] }] when show == WithEpisode => [Guid.NewGuid()],
                _ => Array.Empty<Guid>()
            };
        }
    }
}
