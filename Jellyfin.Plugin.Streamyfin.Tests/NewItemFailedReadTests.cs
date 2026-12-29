using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Data;
using Jellyfin.Plugin.Streamyfin.Configuration;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Db;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// A new item message whose recipients cannot be read has reached nobody, so it is tried again
/// like one whose title cannot be read (#395). From Jellyfin's event to what Expo receives.
/// </summary>
/// <remarks>
/// Creating the plugin sets its static instance, so it runs with no other test beside it.
/// </remarks>
[Collection(StaticLibrary.Name)]
public sealed class NewItemFailedReadTests : IDisposable
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private readonly string _directory = TestDirectory.Create();
    private readonly ILibraryManager _before = BaseItem.LibraryManager;
    private readonly TestClock _clock = new();
    private readonly List<string> _sent = [];
    private readonly Dictionary<Guid, BaseItem> _library = [];
    private readonly User _person = new("person", "Default", "Default") { Id = Guid.NewGuid() };
    private readonly Answers _events;
    private readonly ItemAddedService _service;

    // Which reads of the person's account fail, counted from the first.
    private int _failing = -1;
    private int _reads;

    // An item the library fails to read.
    private Guid _unreadable;

    /// <summary>
    /// Initializes a new instance of the <see cref="NewItemFailedReadTests"/> class: a server with
    /// one account and one device.
    /// </summary>
    public NewItemFailedReadTests()
    {
        _person.AddDefaultPermissions();
        _person.AddDefaultPreferences();

        var paths = DispatchProxy.Create<IApplicationPaths, PluginClockTests.Silent>();
        ((PluginClockTests.Silent)(object)paths).Text = _directory;
        var plugin = new StreamyfinPlugin(paths, Proxy<IXmlSerializer>((_, _) => new PluginConfiguration()), NullLoggerFactory.Instance);
        plugin.Configuration.Config.notifications = new Notifications { ItemAdded = new ItemAddedNotificationConfiguration { Enabled = true } };
        plugin.Database.AddDeviceToken(new DeviceToken { Token = "ExponentPushToken[person]", DeviceId = Guid.NewGuid(), UserId = _person.Id, Language = "en" });

        var library = Proxy<ILibraryManager>((method, args) => method switch
        {
            nameof(ILibraryManager.GetItemById) or nameof(ILibraryManager.RetrieveItem) => (Guid)args[0]! is var id && id != default && id == _unreadable
                ? throw new InvalidOperationException("database is locked")
                : _library.GetValueOrDefault(id),
            nameof(ILibraryManager.GetVirtualFolders) => new List<VirtualFolderInfo>(),
            _ => null
        });
        _events = (Answers)(object)library;
        BaseItem.LibraryManager = library;

        var helper = new NotificationHelper(
            NullLoggerFactory.Instance,
            Proxy<IUserManager>((method, _) => method == nameof(IUserManager.GetUserById)
                ? _reads++ == _failing ? throw new InvalidOperationException("database is locked") : _person
                : null),
            new SerializationHelper(),
            new Factory(new Expo(_sent)),
            ExpoRetry.Immediate,
            time: _clock);
        var localization = new LocalizationHelper(null, null);

        _service = new ItemAddedService(
            library,
            NullLoggerFactory.Instance,
            localization,
            Proxy<IServerApplicationHost>((_, _) => null),
            helper,
            Proxy<IUserDataManager>((_, _) => null),
            new AwaitedTitleAnnouncer(library, Proxy<IUserManager>((_, _) => _person), helper, localization, NullLogger<AwaitedTitleAnnouncer>.Instance),
            _clock);
        _service.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <summary>A movie whose recipients cannot be read once is announced ten seconds later, once.</summary>
    [Fact]
    public void AMovieWhoseRecipientsCannotBeReadIsTriedAgain()
    {
        _failing = 0;
        Added(Nosferatu("WEBDL"));

        _clock.Advance(TimeSpan.FromSeconds(69));

        Assert.Empty(_sent);

        _clock.Advance(Second);

        Assert.Contains("Nosferatu", Assert.Single(_sent), StringComparison.Ordinal);

        _clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Single(_sent);
    }

    /// <summary>
    /// A batch with a new episode and one that replaces a file is two messages. When the
    /// recipients of the second cannot be read, the first has not gone either: both go at the next
    /// try, each once.
    /// </summary>
    [Fact]
    public void ABatchWhoseSecondMessageCannotBeWrittenSendsNeitherUntilTheNextTry()
    {
        var season = Frieren();
        _events.Raise(nameof(ILibraryManager.ItemRemoved), Numbered(season, 1, "S01E01 WEBDL"));
        _failing = 1;
        Added(Numbered(season, 1, "S01E01 Bluray"));
        Added(Numbered(season, 2, "S01E02"));

        _clock.Advance(TimeSpan.FromSeconds(69));

        Assert.Empty(_sent);

        _clock.Advance(Second);

        Assert.Equal(2, _sent.Count);

        _clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Equal(2, _sent.Count);
    }

    /// <summary>
    /// A movie whose message has not gone yet is news to everybody: replaced by a better file between
    /// two tries, it is announced as added, not as updated.
    /// </summary>
    [Fact]
    public void AMovieReplacedBetweenTwoTriesIsStillAnnouncedAsAdded()
    {
        _failing = 0;
        var first = Nosferatu("WEBDL");
        Added(first);
        _clock.Advance(TimeSpan.FromSeconds(65));

        Gone(first);
        Added(Nosferatu("Bluray"));
        _clock.Advance(TimeSpan.FromMinutes(20));

        var message = Assert.Single(_sent);
        Assert.Contains("added", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("updated", message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The same for an episode of a batch.</summary>
    [Fact]
    public void AnEpisodeReplacedBetweenTwoTriesIsStillAnnouncedAsAdded()
    {
        var season = Frieren();
        _failing = 0;
        var first = Numbered(season, 1, "S01E01 WEBDL");
        Added(first);
        _clock.Advance(TimeSpan.FromSeconds(65));

        Gone(first);
        Added(Numbered(season, 1, "S01E01 Bluray"));
        _clock.Advance(TimeSpan.FromMinutes(20));

        var message = Assert.Single(_sent);
        Assert.Contains("added", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("updated", message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A movie Jellyfin adds again between two tries, under the same id, still has its one message,
    /// also where a copy is announced each time.
    /// </summary>
    [Fact]
    public void AMovieAddedAgainBetweenTwoTriesIsAnnouncedOnce()
    {
        var settings = StreamyfinPlugin.Instance!.Settings;
        var config = settings.Current;
        config.notifications!.ItemAdded!.CopiesWithin = 0;
        settings.Save(config);
        _failing = 0;
        var movie = Nosferatu("WEBDL");
        Added(movie);
        _clock.Advance(TimeSpan.FromSeconds(65));

        Added(movie);
        _clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Single(_sent);
    }

    /// <summary>
    /// The same for an episode: once its batch closed, its message counts it already. The next
    /// episode of the season is a batch of its own.
    /// </summary>
    [Fact]
    public void AnEpisodeAddedAgainBetweenTwoTriesIsAnnouncedOnce()
    {
        var season = Frieren();
        _failing = 0;
        var episode = Numbered(season, 1, "S01E01");
        Added(episode);
        _clock.Advance(TimeSpan.FromSeconds(65));

        Added(Numbered(season, 2, "S01E02"));
        Added(episode);
        _clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Equal(2, _sent.Count);
        Assert.All(_sent, message => Assert.DoesNotContain("2 episodes", message, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>An episode added again while its batch still gathers starts the minute again, as before.</summary>
    [Fact]
    public void AnEpisodeAddedAgainWhileItsBatchGathersStartsTheMinuteAgain()
    {
        var episode = Numbered(Frieren(), 1, "S01E01");
        Added(episode);
        _clock.Advance(TimeSpan.FromSeconds(40));
        Added(episode);
        _clock.Advance(TimeSpan.FromSeconds(59));

        Assert.Empty(_sent);

        _clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Single(_sent);
    }

    /// <summary>
    /// What cannot be read as its minute ends does not lose a batch: its season, or an episode of it.
    /// </summary>
    /// <param name="season">Whether it is the season, or the episode.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABatchNotReadAsItsMinuteEndsIsTriedAgain(bool season)
    {
        var parent = Frieren();
        var episode = Numbered(parent, 1, "S01E01");
        Added(episode);
        _unreadable = season ? parent.Id : episode.Id;
        _clock.Advance(TimeSpan.FromSeconds(65));

        Assert.Empty(_sent);

        _unreadable = default;
        _clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Single(_sent);
    }

    /// <summary>The same for a movie.</summary>
    [Fact]
    public void AMovieNotReadAsItsMinuteEndsIsTriedAgain()
    {
        var movie = Nosferatu("WEBDL");
        Added(movie);
        _unreadable = movie.Id;
        _clock.Advance(TimeSpan.FromSeconds(65));

        Assert.Empty(_sent);

        _unreadable = default;
        _clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Single(_sent);
    }

    /// <summary>
    /// The file an arrival replaces is looked for once more as its minute ends, since Jellyfin can
    /// remove the old one last. When that read fails, it is looked for as the message goes.
    /// </summary>
    /// <param name="movie">Whether it is a movie, or an episode.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReplacementNotReadAsItsMinuteEndsIsStillAnnouncedAsUpdated(bool movie)
    {
        var season = Frieren();
        BaseItem old = movie ? Nosferatu("WEBDL") : Numbered(season, 1, "S01E01 WEBDL");
        BaseItem better = movie ? Nosferatu("Bluray") : Numbered(season, 1, "S01E01 Bluray");
        Added(better);
        Gone(old);
        _unreadable = better.Id;
        _clock.Advance(TimeSpan.FromSeconds(65));

        _unreadable = default;
        _clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Contains("updated", Assert.Single(_sent), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A file that replaces another is announced as updated, also when its first try failed.</summary>
    [Fact]
    public void AReplacementWhoseFirstTryFailedIsStillAnnouncedAsUpdated()
    {
        _events.Raise(nameof(ILibraryManager.ItemRemoved), Nosferatu("WEBDL"));
        _failing = 0;
        Added(Nosferatu("Bluray"));

        _clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Contains("updated", Assert.Single(_sent), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A send Expo refuses may have reached somebody: it is not made again.</summary>
    [Fact]
    public void AMessageExpoFailedOnIsNotSentAgain()
    {
        Expo.Fails = true;
        Added(Nosferatu("WEBDL"));

        _clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Single(_sent);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Expo.Fails = false;
        _service.Dispose();
        BaseItem.LibraryManager = _before;
        typeof(StreamyfinPlugin).GetProperty(nameof(StreamyfinPlugin.Instance))!.SetValue(null, null);
        TestDirectory.Delete(_directory);
    }

    private T Held<T>(T item)
        where T : BaseItem
    {
        _library[item.Id] = item;
        return item;
    }

    private static OpenMovie Nosferatu(string file) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Nosferatu",
        OfficialRating = "PG",
        Path = $"/movies/Nosferatu/Nosferatu {file}.mkv"
    };

    // The season of a show the library holds.
    private OpenSeason Frieren()
    {
        var show = Held(new OpenSeries { Id = Guid.NewGuid(), Name = "Frieren", OfficialRating = "TV-PG", Path = "/shows/Frieren" });
        return Held(new OpenSeason { Id = Guid.NewGuid(), Name = "Season 1", IndexNumber = 1, SeriesId = show.Id, SeriesName = show.Name, ParentId = show.Id, Path = "/shows/Frieren/Season 01" });
    }

    private static OpenEpisode Numbered(OpenSeason season, int number, string file) => new()
    {
        Id = Guid.NewGuid(),
        Name = $"Episode {number}",
        IndexNumber = number,
        ParentIndexNumber = 1,
        OfficialRating = "TV-PG",
        SeasonId = season.Id,
        SeriesId = season.SeriesId,
        ParentId = season.Id,
        Path = $"/shows/Frieren/Season 01/{file}.mkv"
    };

    // Jellyfin found its file gone, and says so.
    private void Gone(BaseItem item)
    {
        _library.Remove(item.Id);
        _events.Raise(nameof(ILibraryManager.ItemRemoved), item);
    }

    // Jellyfin added it, and says so.
    private void Added(BaseItem item) => _events.Raise(nameof(ILibraryManager.ItemAdded), Held(item));

    private static T Proxy<T>(Func<string, object?[], object?> answer)
        where T : class
    {
        var proxy = DispatchProxy.Create<T, Answers>();
        ((Answers)(object)proxy).Answer = answer;
        return proxy;
    }

    /// <summary>Answers what is asked, and raises the events somebody listens to.</summary>
    public class Answers : DispatchProxy
    {
        private readonly Dictionary<string, Delegate?> _listeners = [];

        /// <summary>Gets or sets the answer, by the method's name and what it was given.</summary>
        public Func<string, object?[], object?> Answer { get; set; } = (_, _) => null;

        /// <summary>Raises an event of the library.</summary>
        /// <param name="name">The event.</param>
        /// <param name="item">The item it is about.</param>
        public void Raise(string name, BaseItem item) =>
            ((EventHandler<ItemChangeEventArgs>)_listeners[name]!)(this, new ItemChangeEventArgs { Item = item });

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var name = targetMethod!.Name;
            if (name.StartsWith("add_", StringComparison.Ordinal))
            {
                _listeners[name[4..]] = Delegate.Combine(_listeners.GetValueOrDefault(name[4..]), (Delegate?)args![0]);
                return null;
            }

            var answer = Answer(name, args ?? []);
            var type = targetMethod.ReturnType;
            return answer ?? (type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null);
        }
    }

    // Titles anybody may open: Jellyfin's own answer needs a server.
    private sealed class OpenMovie : Movie
    {
        public override bool IsVisibleStandalone(User user) => true;
    }

    private sealed class OpenSeries : Series
    {
        public override bool IsVisibleStandalone(User user) => true;
    }

    private sealed class OpenSeason : Season
    {
        public override bool IsVisibleStandalone(User user) => true;
    }

    private sealed class OpenEpisode : Episode
    {
        public override bool IsVisibleStandalone(User user) => true;
    }

    private sealed class Expo(List<string> sent) : HttpMessageHandler
    {
        public static bool Fails { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            sent.Add(await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return Fails
                ? throw new HttpRequestException("The response ended prematurely")
                : new HttpResponseMessage(HttpStatusCode.OK)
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
