using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Db;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// An account with parental control is told that a title it waited for arrived once the title's
/// metadata says whether it may open it, and not before (#361).
/// </summary>
/// <remarks>
/// Creating the plugin sets its static instance, so it runs with no other test beside it.
/// </remarks>
[Collection(StaticLibrary.Name)]
public sealed class AwaitedTitleRatingTests : IDisposable
{
    private readonly string _directory = TestDirectory.Create();
    private readonly PluginDatabase _db;
    private readonly AwaitedTitleAnnouncer _announcer;
    private readonly List<string> _sent = [];
    private readonly User _adult = Account("adult");
    private readonly User _kid = Account("kid");
    private readonly Opening _movie;
    private readonly List<BaseItem> _library = [];

    // What Jellyfin does right after the library was listed once.
    private Action? _afterListing;

    // What the kid may open once the title is rated.
    private bool _forKids;

    /// <summary>
    /// Initializes a new instance of the <see cref="AwaitedTitleRatingTests"/> class: a movie an
    /// adult and a kid wait for, whose folder carries its id, just added.
    /// </summary>
    public AwaitedTitleRatingTests()
    {
        var paths = DispatchProxy.Create<IApplicationPaths, PluginClockTests.Silent>();
        ((PluginClockTests.Silent)(object)paths).Text = _directory;
        _db = new StreamyfinPlugin(paths, DispatchProxy.Create<IXmlSerializer, PluginClockTests.Silent>(), NullLoggerFactory.Instance).Database;

        _kid.MaxParentalRatingScore = 13;
        // Jellyfin shows an unrated title to an account with a maximum rating.
        _movie = Nosferatu(user => user.Id != _kid.Id || _forKids || !Rated());

        foreach (var person in new[] { _adult, _kid })
        {
            _db.AddAwaitedTitle(new AwaitedTitle { UserId = person.Id, MediaType = AwaitedTitles.Movie, TmdbId = 653, Title = "Nosferatu", Year = 1922, AddedAt = DateTime.UtcNow });
            _db.AddDeviceToken(new DeviceToken { Token = Token(person), DeviceId = Guid.NewGuid(), UserId = person.Id, Language = "en" });
        }

        _announcer = Announcer();
    }

    /// <summary>
    /// Told as soon as the title is there: everybody but the account that may not open it, which
    /// is not told once the rating says so either, and goes on waiting for a copy it may open.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATitleRatedAboveTheLimitIsNeverAnnouncedToTheAccount()
    {
        _announcer.Consider(_movie);

        Assert.Equal([Token(_adult)], Told());

        Rate("R", forKids: false);
        Update();

        Assert.Equal([Token(_adult)], Told());

        Assert.Equal(0, await _announcer.SettleHeld());
        Assert.Null(Assert.Single(_db.GetAwaitedTitles(_kid.Id)).ArrivedItemId);
        Assert.Equal([Token(_adult)], Told());
    }

    /// <summary>
    /// A title the account may open is announced to it by the update that brings the rating, once,
    /// and to nobody else again.
    /// </summary>
    [Fact]
    public void ATitleTheAccountMayOpenIsAnnouncedOnceRated()
    {
        _announcer.Consider(_movie);

        Assert.Equal([Token(_adult)], Told());

        Rate("PG", forKids: true);
        Update();
        Update();

        Assert.Equal([Token(_adult), Token(_kid)], Told());
        Assert.Empty(_db.GetAwaitedTitles(_kid.Id));
        // Nothing left to watch for.
        Assert.Null(_announcer.SettledBy(_movie));
    }

    /// <summary>
    /// An update that brings neither a rating nor a finished refresh, a provider that failed, tells
    /// the account nothing, and the title is still watched.
    /// </summary>
    [Fact]
    public void AnUpdateWithoutTheMetadataTellsNothing()
    {
        _announcer.Consider(_movie);
        Update();

        Assert.Equal([Token(_adult)], Told());
        Assert.Same(_movie, _announcer.SettledBy(_movie));
    }

    /// <summary>
    /// An account that blocks unrated items cannot open the title before its rating: it is told
    /// once it can, rather than never.
    /// </summary>
    [Fact]
    public void AnAccountThatBlocksUnratedItemsIsToldOnceRated()
    {
        _movie.Opens = user => user.Id != _kid.Id || Rated();
        _announcer.Consider(_movie);
        Rate("PG", forKids: true);
        Update();

        Assert.Equal([Token(_adult), Token(_kid)], Told());
    }

    /// <summary>
    /// A copy in a library the account may not open, unrated, does not keep it from being told
    /// about the copy it may open, whichever of the two is rated first.
    /// </summary>
    /// <param name="closedFirst">Whether the copy it may not open is rated first.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACopyTheAccountMayNotOpenDoesNotHideTheOther(bool closedFirst)
    {
        var closed = Closed();
        _announcer.Consider(closed);
        _announcer.Consider(_movie);
        _forKids = true;

        foreach (var rated in closedFirst ? new[] { closed, _movie } : [_movie, closed])
        {
            rated.OfficialRating = "PG";
            Update(rated);
        }

        Assert.Equal([Token(_adult), Token(_kid)], Told());
        Assert.Empty(_db.GetAwaitedTitles(_kid.Id));
    }

    /// <summary>
    /// A copy the account may not open, added while a pause holds the one it may, does not make
    /// that one forgotten: it is told once the pause is over.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ACopyTheAccountMayNotOpenDoesNotEndAPauseForNothing()
    {
        _db.SaveNotificationPreferences(_kid.Id, new NotificationPreferences { Pause = new NotificationPause() });
        Rate("PG", forKids: true);
        _announcer.Consider(_movie);

        var closed = Closed();
        _announcer.Consider(closed);
        closed.OfficialRating = "PG";
        Update(closed);
        Assert.Equal(0, await _announcer.SettleHeld());

        _db.SaveNotificationPreferences(_kid.Id, new NotificationPreferences());

        Assert.Equal(1, await _announcer.SettleHeld());
        Assert.Equal([Token(_adult), Token(_kid)], Told());
    }

    /// <summary>
    /// After a restart the task looks at every copy of the title, not only at the first one held:
    /// that one may be closed to the account, or gone, replaced by a better file.
    /// </summary>
    /// <param name="gone">Whether the first copy is gone, rather than closed to the account.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheTaskLooksAtEveryCopy(bool gone)
    {
        var first = Closed();
        _announcer.Consider(first);
        _announcer.Consider(_movie);
        var restarted = Announcer();

        first.OfficialRating = "PG";
        if (gone)
        {
            _library.Remove(first);
        }

        // The other copy is not rated yet.
        Assert.Equal(0, await restarted.SettleHeld());

        Rate("PG", forKids: true);

        Assert.Equal(1, await restarted.SettleHeld());
        Assert.Equal([Token(_adult), Token(_kid)], Told());
    }

    /// <summary>
    /// The list the app shows says that a held title is there to anybody without parental control,
    /// also when it was Expo that did not take the message, and to an account with parental control
    /// only once it may open the title.
    /// </summary>
    [Fact]
    public void AHeldTitleIsSaidToBeThereOnlyToWhoMayOpenIt()
    {
        Assert.True(SaysItIsHere(_adult, _movie.Id));
        Assert.True(SaysItIsHere(_adult, Guid.NewGuid()));
        Assert.False(SaysItIsHere(_kid, _movie.Id));
        Assert.False(SaysItIsHere(_kid, Guid.NewGuid()));

        Rate("R", forKids: false);
        Assert.False(SaysItIsHere(_kid, _movie.Id));

        Rate("PG", forKids: true);
        Assert.True(SaysItIsHere(_kid, _movie.Id));
    }

    /// <summary>
    /// Another version of a movie is not said to be there before the main one is rated, which its
    /// message waits for too.
    /// </summary>
    [Fact]
    public void AnotherVersionIsNotSaidToBeThereBeforeTheMainMovieIsRated()
    {
        var version = Nosferatu(_ => true);
        version.OwnerId = _movie.Id;
        version.DateLastRefreshed = DateTime.UtcNow;

        Assert.False(SaysItIsHere(_kid, version.Id));

        Rate("PG", forKids: true);

        Assert.True(SaysItIsHere(_kid, version.Id));
    }

    /// <summary>
    /// An empty id, which a restored file can carry, is not asked of Jellyfin, which throws on it:
    /// the person would no longer get their list.
    /// </summary>
    [Fact]
    public void AnEmptyIdIsNotAskedOfJellyfin()
    {
        Assert.True(SaysItIsHere(_adult, Guid.Empty));
        Assert.False(SaysItIsHere(_kid, Guid.Empty));
    }

    /// <summary>
    /// A better file that arrives while the task reads the copies of a title whose first file is
    /// gone is not lost: the task leaves the request for its next run.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ACopyThatArrivesWhileTheTaskLooksIsNotLost()
    {
        _db.SaveNotificationPreferences(_kid.Id, new NotificationPreferences { Pause = new NotificationPause() });
        Rate("PG", forKids: true);
        _announcer.Consider(_movie);
        _library.Remove(_movie);
        _afterListing = () =>
        {
            var better = Nosferatu(_ => true);
            better.OfficialRating = "PG";
            _announcer.Consider(better);
        };

        Assert.Equal(0, await _announcer.SettleHeld());

        _db.SaveNotificationPreferences(_kid.Id, new NotificationPreferences());

        Assert.Equal(1, await _announcer.SettleHeld());
        Assert.Equal([Token(_adult), Token(_kid)], Told());
    }

    /// <summary>
    /// Another version of a movie gets its rating from the main one, so it is not announced
    /// before that one is rated, whatever its own refresh brought.
    /// </summary>
    [Fact]
    public void AnotherVersionWaitsForTheMainMoviesRating()
    {
        var version = Nosferatu(_ => true);
        version.OwnerId = _movie.Id;
        version.DateLastRefreshed = DateTime.UtcNow;
        _announcer.Consider(version);
        _announcer.Consider(_movie);

        Assert.Equal([Token(_adult)], Told());

        Rate("R", forKids: false);
        Update();
        _announcer.Consider(version);

        Assert.Equal([Token(_adult)], Told());
    }

    /// <summary>
    /// A rating that comes after a restart, with no update seen, is found by the scheduled task.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheTaskTellsTheAccountAfterARestart()
    {
        _announcer.Consider(_movie);
        var restarted = Announcer();

        Assert.Equal(0, await restarted.SettleHeld());
        Assert.Equal([Token(_adult)], Told());

        Rate("PG", forKids: true);

        Assert.Equal(1, await restarted.SettleHeld());
        Assert.Equal([Token(_adult), Token(_kid)], Told());
    }

    /// <inheritdoc />
    public void Dispose()
    {
        typeof(StreamyfinPlugin).GetProperty(nameof(StreamyfinPlugin.Instance))!.SetValue(null, null);
        TestDirectory.Delete(_directory);
    }

    private static User Account(string name)
    {
        var user = new User(name, "Default", "Default") { Id = Guid.NewGuid() };
        user.AddDefaultPermissions();
        user.AddDefaultPreferences();
        return user;
    }

    private static string Token(User user) => $"ExponentPushToken[{user.Id:N}]";

    // A copy of the movie, in the library.
    private Opening Nosferatu(Func<User, bool> opens)
    {
        var copy = new Opening(opens)
        {
            Id = Guid.NewGuid(),
            Name = "Nosferatu (1922) [tmdbid-653]",
            ProviderIds = new() { ["Tmdb"] = "653" }
        };
        _library.Add(copy);
        return copy;
    }

    // A copy in a library the kid may not open.
    private Opening Closed() => Nosferatu(user => user.Id != _kid.Id);

    private bool Rated() => !string.IsNullOrEmpty(_movie.OfficialRating);

    private void Rate(string rating, bool forKids)
    {
        _movie.OfficialRating = rating;
        _forKids = forKids;
    }

    private void Update() => Update(_movie);

    // What the library's watcher does with an update.
    private void Update(Movie updated)
    {
        if (_announcer.SettledBy(updated) is { } title)
        {
            _announcer.Consider(title);
        }
    }

    // The devices told, in the order they were.
    private List<string> Told() =>
        [.. _sent.SelectMany(body => new[] { _adult, _kid }.Select(Token).Where(token => body.Contains(token, StringComparison.Ordinal)))];

    private bool SaysItIsHere(User user, Guid held) => AwaitedTitleAnnouncer.MaySayItIsHere(Library(), user, held);

    private ILibraryManager Library()
    {
        var library = DispatchProxy.Create<ILibraryManager, Holding>();
        ((Holding)(object)library).Answer = (_, id) =>
            id == Guid.Empty ? throw new ArgumentException("Guid can't be empty", nameof(id)) : _library.FirstOrDefault(item => item.Id == id);
        ((Holding)(object)library).Listed = query =>
        {
            List<BaseItem> listed = query is { IncludeItemTypes: [BaseItemKind.Movie], IsVirtualItem: false, User: null } && query.HasAnyProviderId!["Tmdb"] == "653" ? [.. _library] : [];
            var then = _afterListing;
            _afterListing = null;
            then?.Invoke();
            return listed;
        };
        return library;
    }

    private AwaitedTitleAnnouncer Announcer()
    {
        var library = Library();
        var users = DispatchProxy.Create<IUserManager, Holding>();
        ((Holding)(object)users).Answer = (method, id) =>
            method == nameof(IUserManager.GetUserById) ? new[] { _adult, _kid }.FirstOrDefault(user => user.Id == id) : null;

        return new AwaitedTitleAnnouncer(
            library,
            users,
            new NotificationHelper(null, null, new SerializationHelper(), new Factory(new Expo(_sent)), ExpoRetry.Immediate),
            new LocalizationHelper(null, null),
            NullLogger<AwaitedTitleAnnouncer>.Instance);
    }

    /// <summary>Answers what is asked by id, and lists items.</summary>
    public class Holding : DispatchProxy
    {
        /// <summary>Gets or sets the answer, by the method's name and the id.</summary>
        public Func<string, Guid, object?> Answer { get; set; } = (_, _) => null;

        /// <summary>Gets or sets the items a query lists.</summary>
        public Func<InternalItemsQuery, IReadOnlyList<BaseItem>> Listed { get; set; } = _ => [];

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => args switch
        {
            [Guid id] => Answer(targetMethod!.Name, id),
            [InternalItemsQuery query] => Listed(query),
            _ => null
        };
    }

    // A movie that says itself who may open it: Jellyfin's own answer needs a server.
    private sealed class Opening(Func<User, bool> opens) : Movie
    {
        public Func<User, bool> Opens { get; set; } = opens;

        public override bool IsVisibleStandalone(User user) => Opens(user);
    }

    private sealed class Expo(List<string> sent) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            sent.Add(await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":[{"status":"ok","id":"1"}]}""", System.Text.Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
