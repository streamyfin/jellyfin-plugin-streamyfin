using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Extensions;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;
using Jellyfin.Plugin.Streamyfin.PushNotifications.models;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events;


public sealed class ItemAddedService : BaseEvent, IHostedService, IDisposable
{
    private readonly ILibraryManager _libraryManager;
    private readonly IShowWatching _watching;
    private readonly ConcurrentDictionary<Guid, EpisodeTimer> _seasonItems;
    private readonly AwaitedTitleAnnouncer _announcer;
    private readonly HeldMessages _held;
    private readonly ArrivalDelay _arrivals;
    private readonly ShowRuns _runs = new(EpisodeTimer.Gathers);
    private readonly Replacements _replacements;
    private readonly ToldMovies _told;

    public ItemAddedService(ILibraryManager libraryManager,
        ILoggerFactory loggerFactory,
        LocalizationHelper localization,
        IServerApplicationHost applicationHost,
        NotificationHelper notificationHelper,
        IUserDataManager userData,
        AwaitedTitleAnnouncer announcer,
        TimeProvider? time = null
    ) : base(loggerFactory, localization, applicationHost, notificationHelper, time)
    {
        _libraryManager = libraryManager;
        _watching = new LibraryShowWatching(libraryManager, userData);
        _seasonItems = new ConcurrentDictionary<Guid, EpisodeTimer>();
        _announcer = announcer;
        _replacements = new Replacements(_time);
        _told = new ToldMovies(_time, Path.Exists);
        _arrivals = new ArrivalDelay(_time, e => _logger.LogError(e, "Could not send a movie message"));
        _held = new HeldMessages(
            _time,
            // From the database, not the library's cache: the cache can hand back a copy read
            // before the save that brought the metadata.
            id => _libraryManager.RetrieveItem(id),
            _notificationHelper.WithParentalControl,
            _logger,
            e => _logger.LogError(e, "Could not send a new item message"));
    }

    /// <summary>
    /// Who a new item message goes to: everyone it went to before but the people the awaited
    /// title message told about the same title, who get that one message instead (#289).
    /// </summary>
    /// <param name="told">The people told, by their Jellyfin user id.</param>
    /// <param name="canOpen">Who may open what the message names, which still decides.</param>
    /// <returns>Whether the message goes to a person.</returns>
    internal static Func<User, bool> LeaveOut(IReadOnlySet<Guid> told, Func<User, bool> canOpen) =>
        user => !told.Contains(user.Id) && canOpen(user);

    /// <summary>
    /// The earliest awaited title message that belongs to a new item message: a little before
    /// its arrival began, since the two notice the title in no set order, and after any arrival
    /// before it, which ended a batch's minute before this one began.
    /// </summary>
    /// <param name="began">When the movie came, or the run of episodes the batch came in began.</param>
    /// <returns>The moment.</returns>
    internal static DateTime ToldSince(DateTime began) => began - TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a new item message waits for its title's metadata, as the administrator set it.
    /// </summary>
    /// <param name="seconds">What the configuration says, which may be nothing.</param>
    /// <returns>
    /// The wait: a minute when nothing is set, or when what is set is something the server could
    /// not count; ten minutes at most.
    /// </returns>
    internal static TimeSpan WaitForTitleMetadata(double? seconds) =>
        Seconds(seconds, ItemAddedNotificationConfiguration.UsualWaitForTitleMetadata, ItemAddedNotificationConfiguration.LongestWaitForTitleMetadata);

    /// <summary>
    /// How long a new item message may wait for its title's id while somebody may be left out,
    /// and the accounts with parental control for its rating, as the administrator set it.
    /// </summary>
    /// <param name="seconds">What the configuration says, which may be nothing.</param>
    /// <returns>
    /// The wait: ten minutes when nothing is set, or when what is set is something the server
    /// could not count, which the page refuses but a configuration stored before it did may
    /// hold; an hour at most.
    /// </returns>
    internal static TimeSpan WaitForTitleId(double? seconds) =>
        Seconds(seconds, ItemAddedNotificationConfiguration.UsualWaitForTitleId, ItemAddedNotificationConfiguration.LongestWaitForTitleId);

    /// <summary>
    /// How long a copy of a title leaves out the people told about it, as the administrator set
    /// it.
    /// </summary>
    /// <param name="seconds">What the configuration says, which may be nothing.</param>
    /// <returns>
    /// The window: an hour when nothing is set, or when what is set is something the server
    /// could not count; a day at most, the day the record of who was told is kept.
    /// </returns>
    internal static TimeSpan CopiesWithin(double? seconds) =>
        Seconds(seconds, ItemAddedNotificationConfiguration.UsualCopiesWithin, ItemAddedNotificationConfiguration.LongestCopiesWithin);

    // A number of seconds as the administrator set it: the usual one when nothing is set, or when
    // what is set is something the server could not count, and never past the longest.
    private static TimeSpan Seconds(double? set, double usual, double longest) =>
        set is { } seconds && double.IsFinite(seconds) && seconds >= 0
            ? TimeSpan.FromSeconds(Math.Min(seconds, longest))
            : TimeSpan.FromSeconds(usual);

    private TimeSpan CopiesWithin() => CopiesWithin(Config?.notifications?.ItemAdded?.CopiesWithin);

    // Whether a new item message about a title without its id is worth holding for it (#289):
    // somebody waits for a title of its kind, a pause holds one back, or somebody was told
    // about one lately. The awaited title event has to reach them too.
    private bool MayLeaveSomebodyOut(string mediaType, BaseItem title)
    {
        try
        {
            return _notificationHelper.Wants(NotificationEvents.AwaitedTitle, Config?.notifications?.AwaitedTitle)
                && StreamyfinPlugin.Instance?.Database.MayLeaveSomebodyOut(mediaType, _time.GetUtcNow().UtcDateTime - CopiesWithin()) == true;
        }
        catch (Exception e)
        {
            // Unable to tell, the message does not wait for the id.
            _logger.LogError(e, "Could not tell whether anybody waits for {Title}", title.Name.ForLog());
            return false;
        }
    }

    /// <summary>
    /// Whether notifications are enabled for the library an item was added to.
    /// </summary>
    /// <param name="enabledLibraries">
    /// The configured library ids. Absent or empty means every library is enabled, so a
    /// configuration that never mentions <c>enabledLibraries</c> notifies for everything.
    /// </param>
    /// <param name="libraryItemId">The id of the library the item was found in.</param>
    /// <returns><c>true</c> when the library should produce notifications.</returns>
    public static bool IsLibraryEnabled(string[]? enabledLibraries, string? libraryItemId)
    {
        if (enabledLibraries is not { Length: > 0 }) return true;

        return libraryItemId is not null
               && enabledLibraries.Contains(libraryItemId, StringComparer.Ordinal);
    }

    /// <summary>
    /// The library an item went into, found by its path.
    /// </summary>
    /// <param name="folders">The server's libraries.</param>
    /// <param name="path">Where the item is.</param>
    /// <returns>The library, or <c>null</c> when no library holds that path.</returns>
    /// <remarks>
    /// A library holds a path when one of its folders is a whole leading part of it, so
    /// <c>/media/movies</c> does not hold <c>/media/movies-old</c>. A folder written exactly
    /// as the path comes first, then one that differs only by case, which Windows paths may;
    /// among those, the nearer one wins.
    /// </remarks>
    internal static VirtualFolderInfo? FolderOf(IEnumerable<VirtualFolderInfo> folders, string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        return folders
            .SelectMany(folder => (folder.Locations ?? []).Select(location => (Folder: folder, Location: location.TrimEnd('/', '\\'))))
            .Where(candidate => candidate.Location.Length > 0 && Holds(candidate.Location, path, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(candidate => Holds(candidate.Location, path, StringComparison.Ordinal))
            .ThenByDescending(candidate => candidate.Location.Length)
            .Select(candidate => candidate.Folder)
            .FirstOrDefault();

        static bool Holds(string location, string path, StringComparison comparison) =>
            path.StartsWith(location, comparison)
            && (path.Length == location.Length || path[location.Length] is '/' or '\\');
    }

    /// <summary>
    /// The id of the library an item went into, found by its path.
    /// </summary>
    /// <param name="folders">The server's libraries.</param>
    /// <param name="path">Where the item is.</param>
    /// <returns>The library id, or <c>null</c> when no library holds that path.</returns>
    internal static Guid? LibraryIdOf(IEnumerable<VirtualFolderInfo> folders, string? path) =>
        Guid.TryParse(FolderOf(folders, path)?.ItemId, out var id) ? id : null;

    // Written once per language among the devices it goes to, so it builds rather than
    // hands back what it built before.
    private ExpoNotificationRequest[] MovieMessage(BaseItem item, Audience audience, bool updated)
    {
        var message = MediaNotificationHelper.CreateMediaNotification(
            localization: _localization,
            title: _localization.GetFormatted(updated ? "ItemUpdatedTitle" : "ItemAddedTitle", audience.Culture, _localization.GetString("MovieMediaType", audience.Culture)),
            body: [],
            item: item,
            culture: audience.Culture);

        if (message is null)
        {
            return [];
        }

        message.RichContent = Poster(audience, item.Id);

        return [message];
    }

    // What the notification shows beside its text, fetched from the address that device
    // reaches the server at. A device that named no address gets no image rather than one
    // it cannot fetch.
    private ExpoRichContent? Poster(Audience audience, Guid itemId)
    {
        var image = DeviceServer.PosterOf(audience.ServerUrl, itemId);

        // At debug, since it is the answer to the only question this part ever raises:
        // why a notification arrived without its image.
        _logger.LogDebug("Poster for {Item}: {Image}", itemId, image ?? "none, the device named no server");

        return image is null ? null : new ExpoRichContent { Image = image };
    }

    /// <summary>
    /// What a message about a season still names: the season and the episodes the library still
    /// holds, or <c>null</c> when it holds none of them.
    /// </summary>
    /// <param name="season">The season the message is about.</param>
    /// <param name="episodes">The episodes it gathered.</param>
    /// <param name="lookup">How to read an item back, which answers null for one that is gone.</param>
    /// <returns>Everything the message names, to check against a user, and the episodes it counts.</returns>
    /// <remarks>
    /// An episode gone since it came, deleted or replaced by a new file, is neither counted nor
    /// checked against anybody, so the message never names more than it was authorized on, and
    /// the others are still announced. A batch held for its show's metadata made that likelier: a
    /// repack of one episode, which Jellyfin removes and adds again, used to keep every other
    /// from being announced (#289).
    /// </remarks>
    internal static (List<BaseItem> Named, List<Guid> Episodes)? StillThere(
        BaseItem season,
        IEnumerable<Guid> episodes,
        Func<Guid, BaseItem?> lookup)
    {
        ArgumentNullException.ThrowIfNull(season);
        ArgumentNullException.ThrowIfNull(episodes);
        ArgumentNullException.ThrowIfNull(lookup);

        List<BaseItem> named = [season];
        List<Guid> there = [];

        foreach (var id in episodes)
        {
            if (lookup(id) is { } episode)
            {
                named.Add(episode);
                there.Add(id);
            }
        }

        return there.Count == 0 ? null : (named, there);
    }

    private void ItemAddedHandler(object? sender, ItemChangeEventArgs itemChangeEventArgs)
    {
        // Noted before the filters below: a show is a folder, which the next one stops.
        if (itemChangeEventArgs.Item is Movie or Series)
        {
            _held.Arrived(itemChangeEventArgs.Item.Id);
        }

        if (
            itemChangeEventArgs.Item.IsVirtualItem || 
            itemChangeEventArgs.Item.IsFolder || 
            !_notificationHelper.Wants("itemAdded", Config?.notifications?.ItemAdded)
        ) return;

        var item = itemChangeEventArgs.Item;
        // Read through: with targeting the event can run while the server itself has it
        // off, so nothing here may assume the block exists. An absent list means every
        // library, which is what IsLibraryEnabled already answers.
        var enabledLibraries = Config?.notifications?.ItemAdded?.EnabledLibraries;
        var virtualFolder = FolderOf(_libraryManager.GetVirtualFolders(), item.Path);

        if (virtualFolder != null && !IsLibraryEnabled(enabledLibraries, virtualFolder.ItemId))
        {
            _logger.LogInformation(
                "Failed to notify about item {0} - {1}. Library {2} currently not enabled for notifications.",
                item.GetType().Name, item.Name.ForLog(), virtualFolder.Name.ForLog()
            );
            return;
        }

        _logger.LogInformation("Item added is {0} - {1}",  item.GetType().Name, item.Name.ForLog());

        // Which library it went into, for the people who turned that library off.
        Guid? library = Guid.TryParse(virtualFolder?.ItemId, out var found) ? found : null;

        switch (item)
        {
            case Movie movie:
                if (!_replacements.Arrived(movie))
                {
                    // Added again before its message went, which is about both.
                    return;
                }

                var added = _time.GetUtcNow().UtcDateTime;
                _arrivals.Add(() => Announce(movie.Id, added, library));
                break;
            case Episode episode:
                var seasonId = episode.FindSeasonId();

                if (seasonId == Guid.Empty)
                {
                    return;
                }

                if (!_replacements.Arrived(episode, NumberOf(episode)))
                {
                    // Added again before its message went. A batch still gathering takes it; once
                    // that closed, its message counts the episode already.
                    if (_seasonItems.TryGetValue(seasonId, out var gathering) && gathering.AddAgain(episode))
                    {
                        _runs.Add(episode.FindSeriesId(), _time.GetUtcNow().UtcDateTime);
                    }

                    return;
                }

                // Counted before the batch: a season the scan reaches minutes into a show's
                // arrival still belongs to it (#289).
                var show = episode.FindSeriesId();
                var began = _runs.Add(show, _time.GetUtcNow().UtcDateTime);

                EpisodeTimer countdown;
                do
                {
                    countdown = _seasonItems.GetOrAdd(seasonId, _ => new EpisodeTimer(
                        episodes: [],
                        callback: _ => Gathered(seasonId),
                        // On the timer's thread, where an exception nobody catches stops the server.
                        failed: e => _logger.LogError(e, "Could not announce the episodes added to season {Season}", seasonId),
                        time: _time)
                    {
                        Began = began,
                        Show = show
                    });
                }
                // Closed since it was read, and out of the dictionary before that: the next one.
                while (!countdown.Add(episode));

                break;
            default:
                _logger.LogInformation("Item type is not supported at this time. No notification will be sent out.");
                break;
        }
    }

    // A scan numbers its episodes once it has walked the whole library, minutes after it added
    // them on a large one. Until then the number is in the file's name, read on a copy.
    private int? NumberOf(Episode episode)
    {
        if (episode.IndexNumber is { } number)
        {
            return number;
        }

        try
        {
            var copy = new Episode { Path = episode.Path, VideoType = episode.VideoType, ParentId = episode.ParentId, SeriesId = episode.SeriesId };
            _libraryManager.FillMissingEpisodeNumbersFromPath(copy, false);
            return copy.IndexNumber;
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Could not read the number of {Episode} from its file's name", episode.Name.ForLog());
            return null;
        }
    }

    // A movie's minute is over: its message enters the queue, which sends it once Jellyfin
    // brought the movie's metadata, or when its waits are over (#296, #299). The queue reads the
    // movie, and says when it is gone.
    private Task Announce(Guid movieId, DateTime added, Guid? library)
    {
        try
        {
            var looked = LookedAgain([movieId]);
            var settings = Config?.notifications?.ItemAdded;
            // Whether it replaces a file: noted as the first send goes, kept for the second.
            bool? updated = null;
            return _held.Add(
                movieId,
                episodes: [],
                WaitForTitleMetadata(settings?.WaitForTitleMetadata),
                WaitForTitleId(settings?.WaitForTitleId),
                mayLeaveSomebodyOut: title => MayLeaveSomebodyOut(AwaitedTitles.Movie, title),
                send: (titles, to) =>
                {
                    if (!looked)
                    {
                        LookAgain([movieId]);
                        looked = true;
                    }

                    var replaces = updated ?? _replacements.Replaces(movieId);
                    var send = PrepareMovie(titles, to, added, library, replaces);
                    // Announced only from here: a try that failed told nobody, and a file that
                    // takes this one's place before the next is still new to everybody.
                    if (updated is null)
                    {
                        updated = replaces;
                        _replacements.Announced(movieId);
                    }

                    return send();
                },
                gone: () => _replacements.Announced(movieId));
        }
        catch
        {
            // Left there, it would keep the movie from being announced when it comes again.
            _replacements.Announced(movieId);
            throw;
        }
    }

    // Looks again for the files these replace, as their minute ends: Jellyfin can remove the old
    // one last. False when one could not be read: it is looked for as the message goes, rather than
    // keep the message from the queue (#395).
    private bool LookedAgain(List<Guid> items)
    {
        try
        {
            LookAgain(items);
            return true;
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Could not read back {Count} new item(s), read again when their message goes", items.Count);
            return false;
        }
    }

    // One that is gone replaces nothing: the message leaves it out, and the file that takes its
    // place is the one that does.
    private void LookAgain(List<Guid> items)
    {
        foreach (var id in items)
        {
            switch (_libraryManager.GetItemById(id))
            {
                case Episode episode:
                    _replacements.LookAgain(episode, NumberOf(episode));
                    break;
                case Movie movie:
                    _replacements.LookAgain(movie);
                    break;
            }
        }
    }

    // The movie as the database has it now, then its main movie when it is another version of
    // one. Twice for one message at most, each time to other people.
    // Hands back the send: a read that fails throws here, before anything goes, and the queue tries again.
    private Func<Task> PrepareMovie(IReadOnlyList<BaseItem> titles, Recipients to, DateTime added, Guid? library, bool updated)
    {
        if (titles[0] is not Movie movie)
        {
            return () => Task.CompletedTask;
        }

        // The people who waited for it get the awaited title message instead, settled here
        // (#289): their one message about it, whether or not Jellyfin adds it again.
        var within = CopiesWithin();
        var awaited = _announcer.Settle(movie, ToldSince(added), within);
        var canOpen = NotificationHelper.CanOpenEvery(titles);
        var sinceAdded = _time.GetUtcNow().UtcDateTime - added;
        // The same movie added again says nothing new to who was told of it; a new file does
        // (#308).
        bool Knows(Guid person) => _told.Knows(movie, person, within, sinceAdded > TimeSpan.Zero ? sinceAdded : TimeSpan.Zero);

        Action? undo = null;
        Func<Task<ExpoNotificationResponse?>>? send;

        try
        {
            // Who was told is asked and noted in one go, before the send: two copies can be
            // announced at the same moment.
            lock (_told)
            {
                _told.Add(movie, awaited.Where(person => !Knows(person)).ToList(), within);

                send = _notificationHelper.PrepareForEvent(
                    "itemAdded",
                    Config?.notifications?.ItemAdded,
                    byDefault: _ => true,
                    // Not negotiable, whatever a level says: a title only goes to
                    // somebody who may open it (#69).
                    andAlso: NotificationHelper.Only(to, LeaveOut(awaited, user => canOpen(user) && (updated || !Knows(user.Id)))),
                    write: audience => MovieMessage(movie, audience, updated),
                    subject: new NotificationSubject("itemAdded", library),
                    telling: people => undo = _told.Add(movie, people, within));
            }
        }
        catch
        {
            undo?.Invoke();
            throw;
        }

        return () => send is null ? Task.CompletedTask : Deliver(send, undo);
    }

    // Takes back who was told when Expo did not take the message.
    private static async Task Deliver(Func<Task<ExpoNotificationResponse?>> send, Action? undo)
    {
        var taken = false;
        try
        {
            taken = await send().ConfigureAwait(false) is not null;
        }
        finally
        {
            if (!taken)
            {
                undo?.Invoke();
            }
        }
    }

    // An update can bring the metadata a held message waits for: the queue looks again. Only for
    // what messages wait on: a scan updates every item it touches.
    private void ItemUpdatedHandler(object? sender, ItemChangeEventArgs itemChangeEventArgs)
    {
        if (itemChangeEventArgs.Item is Movie or Series or Episode)
        {
            _held.Updated(itemChangeEventArgs.Item.Id);
        }
    }

    private void ItemRemovedHandler(object? sender, ItemChangeEventArgs args)
    {
        _held.Removed(args.Item.Id);
        _replacements.Removed(args.Item);
    }

    /// <summary>
    /// Sends what the server would otherwise lose as it stops: the batches still gathering, then
    /// the messages held for their title's metadata.
    /// </summary>
    /// <param name="closing">Each batch still gathering, sent when called.</param>
    /// <param name="held">Sends the messages held.</param>
    /// <param name="failed">Hears of one that could not be sent.</param>
    /// <returns>Every send, to wait for.</returns>
    /// <remarks>
    /// One batch whose season cannot be read, the library closing under it, keeps neither the
    /// others nor the held messages from going.
    /// </remarks>
    internal static Task SendEverything(IEnumerable<Func<Task>> closing, Func<Task> held, Action<Exception> failed)
    {
        List<Task> sending = [];

        foreach (var close in closing)
        {
            try
            {
                sending.Add(close());
            }
            catch (Exception e)
            {
                failed(e);
            }
        }

        try
        {
            sending.Add(held());
        }
        catch (Exception e)
        {
            failed(e);
        }

        return Task.WhenAll(sending);
    }

    /// <summary>
    /// Empties both queues, the held messages first: once that queue stopped, a movie leaving its
    /// minute is looked at at once rather than held.
    /// </summary>
    /// <param name="held">Stops holding messages, and sends the ones held.</param>
    /// <param name="arrivals">Sends delayed arrivals.</param>
    /// <returns>Both sends.</returns>
    internal static Task FlushPending(Func<Task> held, Func<Task> arrivals)
    {
        var sendingHeld = held();
        var sendingArrivals = arrivals();
        return Task.WhenAll(sendingHeld, sendingArrivals);
    }

    // A batch closed: a minute without another episode of its season, or the server stopping,
    // which takes it out at once rather than lose it with the countdown. Its message enters the
    // queue, like a movie's.
    private Task Gathered(Guid seasonId)
    {
        if (!_seasonItems.TryRemove(seasonId, out var countdown))
        {
            return Task.CompletedTask;
        }

        _runs.Forget(_time.GetUtcNow().UtcDateTime);

        // Closed, since the scan may still be adding to the countdown.
        var episodes = countdown.Close();

        try
        {
            return Hold(seasonId, countdown, episodes);
        }
        catch
        {
            // Left there, they would not be announced when they come again.
            Announced(episodes.Select(episode => episode.Id));
            throw;
        }
    }

    // The message of a closed batch enters the queue.
    private Task Hold(Guid seasonId, EpisodeTimer countdown, IReadOnlyList<Episode> episodes)
    {
        if (episodes.Count == 0) return Task.CompletedTask;

        var ids = episodes.Select(added => added.Id).ToList();
        var looked = LookedAgain(ids);

        // Known since the episodes arrived, so no read here can lose them. A show deleted since is
        // for the queue to find out.
        var show = countdown.Show == Guid.Empty ? (_libraryManager.GetItemById(seasonId) as Season)?.Series?.Id ?? Guid.Empty : countdown.Show;

        // A season without a series has nothing to name.
        if (show == Guid.Empty)
        {
            _logger.LogInformation("The season {Season} has no series, so nothing was sent for its {Count} episode(s)", seasonId, episodes.Count);
            Announced(ids);
            return Task.CompletedTask;
        }

        _logger.LogInformation("Episode timer finished. Captured {0} episodes for {1}.", episodes.Count, episodes[0].SeriesName.ForLog());

        // The people the awaited title message told about the show during this arrival are left
        // out of it: the show arriving is their one message, and a later arrival reaches them
        // like anyone (#289).
        var since = ToldSince(countdown.Began);
        var first = episodes[0];
        var settings = Config?.notifications?.ItemAdded;
        // Which episodes replace a file: noted as the first send goes, kept for the second.
        HashSet<Guid>? updated = null;

        return _held.Add(
            show,
            episodes: ids,
            WaitForTitleMetadata(settings?.WaitForTitleMetadata),
            WaitForTitleId(settings?.WaitForTitleId),
            mayLeaveSomebodyOut: title => MayLeaveSomebodyOut(AwaitedTitles.Tv, title),
            send: (titles, to) =>
            {
                if (!looked)
                {
                    LookAgain(ids);
                    looked = true;
                }

                var replace = updated ?? [.. ids.Where(_replacements.Replaces)];
                var send = PrepareEpisodes(seasonId, ids, first, titles[0], since, to, replace);
                // Announced only from here, like a movie.
                if (updated is null)
                {
                    updated = replace;
                    Announced(ids);
                }

                return send();
            },
            gone: () =>
            {
                // Gone, or its looks kept failing, which the queue reports for itself.
                _logger.LogInformation("The show of season {Season} could not be read back, so nothing was sent for its {Count} episode(s)", seasonId, ids.Count);
                Announced(ids);
            });
    }

    // Their message goes, or never will.
    private void Announced(IEnumerable<Guid> episodes)
    {
        foreach (var episode in episodes)
        {
            _replacements.Announced(episode);
        }
    }

    // Everything is read back here, when the message goes, rather than when the batch closed:
    // held for the show's metadata, an episode may have gone meanwhile, and the message names how
    // many arrived and, for a single one, its number and its id. The show is the one the queue
    // read from the database.
    // Hands back the send: a read that fails throws here, before anything goes, and the queue tries again.
    private Func<Task> PrepareEpisodes(Guid seasonId, List<Guid> gathered, Episode first, BaseItem series, DateTime since, Recipients to, HashSet<Guid> updated)
    {
        // Only logged: the message writes the name for itself, per language.
        var name = series.Name.ForLog();

        if (_libraryManager.GetItemById(seasonId) is not Season season)
        {
            _logger.LogInformation("The season {Season} is gone, so nothing was sent for its {Count} episode(s)", seasonId, gathered.Count);
            return () => Task.CompletedTask;
        }

        // The episodes the message counts are the ones still there, from the database like the show:
        // the library's cache can hand back a copy from before its rating (#362).
        if (StillThere(season, gathered, _libraryManager.RetrieveItem) is not { } still)
        {
            _logger.LogInformation("None of the {Count} episode(s) added to {Series} is in the library any more, so nothing was sent", gathered.Count, name);
            return () => Task.CompletedTask;
        }

        var (named, episodes) = still;

        if (episodes.Count < gathered.Count)
        {
            _logger.LogInformation("{Gone} of the {Count} episode(s) added to {Series} are no longer in the library, so the message counts the others", gathered.Count - episodes.Count, gathered.Count, name);
        }

        var counted = Counted(named.Skip(1).OfType<Episode>(), to);

        if (counted.Count < episodes.Count)
        {
            _logger.LogInformation(
                "The metadata of {Late} of the {Count} new episode(s) of {Series} did not come in time, so the message to the accounts with parental control leaves them out",
                episodes.Count - counted.Count,
                episodes.Count,
                name);
        }

        // The library for those who turned it off, the show for those who follow or muted it.
        var library = LibraryIdOf(_libraryManager.GetVirtualFolders(), first.Path);
        var subject = new NotificationSubject("itemAdded", library, series.Id);
        var awaited = _announcer.Settle(series, since, CopiesWithin());

        // Every message is ready before the first goes: a read that fails for the second would have
        // the queue send the first again.
        var ready = EpisodeGroups(counted, updated)
            .Select(group =>
            {
                var items = group.ToList();
                var single = items.Count == 1 ? items[0] : null;
                return _notificationHelper.PrepareForEvent(
                    "itemAdded",
                    Config?.notifications?.ItemAdded,
                    byDefault: _ => true,
                    andAlso: NotificationHelper.Only(to, LeaveOut(awaited, CanOpenBatch(series, season, items))),
                    write: audience => [EpisodesMessage(_localization, season, series, single, items[0], items.Count, audience, Poster(audience, series.Id), group.Key)],
                    subject: subject,
                    watching: _watching);
            })
            .ToList();

        return () => Task.WhenAll(ready.Select(send => send?.Invoke() ?? Task.FromResult<ExpoNotificationResponse?>(null)));
    }

    /// <summary>
    /// The episodes a message counts: for the accounts with parental control, only the ones whose
    /// metadata came. The others are judged by their show's rating, which can be below their own
    /// (#362).
    /// </summary>
    /// <param name="episodes">The episodes still in the library.</param>
    /// <param name="to">Who the message goes to.</param>
    /// <returns>The episodes it may count.</returns>
    internal static List<Episode> Counted(IEnumerable<Episode> episodes, Recipients to) =>
        [.. to == Recipients.WithParentalControl ? episodes.Where(TitleMetadata.Came) : episodes];

    /// <summary>Groups the surviving episodes by whether they replaced a file.</summary>
    /// <param name="episodes">The episodes still in the library.</param>
    /// <param name="updated">The ones that replaced a file.</param>
    /// <returns>Separate groups of additions and replacements.</returns>
    internal static IEnumerable<IGrouping<bool, Episode>> EpisodeGroups(
        IEnumerable<Episode> episodes, IReadOnlySet<Guid> updated) =>
        episodes.GroupBy(episode => updated.Contains(episode.Id));

    /// <summary>Who may open everything a batch names: its show, its season and its episodes.</summary>
    /// <param name="show">The show, as the database has it when the message goes.</param>
    /// <param name="season">The season the batch came in.</param>
    /// <param name="episodes">The episodes the message counts.</param>
    /// <returns>The question to ask about a user.</returns>
    /// <remarks>
    /// A season can be visible while an episode in it is not, or its show, whose rating comes last.
    /// </remarks>
    internal static Func<User, bool> CanOpenBatch(BaseItem show, BaseItem season, IReadOnlyCollection<BaseItem> episodes) =>
        NotificationHelper.CanOpenEvery([show, season, .. episodes]);

    /// <summary>
    /// The message about a batch of episodes, written once per language among the devices it
    /// goes to.
    /// </summary>
    /// <param name="localization">The plugin's sentences.</param>
    /// <param name="season">The season the batch came in.</param>
    /// <param name="series">
    /// The show as the database has it, rather than the season's, which may be an older copy.
    /// A show Jellyfin has not named yet still has its folder's name.
    /// </param>
    /// <param name="single">The episode, when the batch holds one.</param>
    /// <param name="first">The first episode of the batch.</param>
    /// <param name="total">How many episodes the batch counts.</param>
    /// <param name="audience">The devices it goes to: their language.</param>
    /// <param name="poster">What the message shows beside its text, if anything.</param>
    /// <param name="updated">Whether the episodes replaced earlier files.</param>
    /// <returns>The message.</returns>
    internal static ExpoNotificationRequest EpisodesMessage(
        LocalizationHelper localization,
        Season season,
        BaseItem series,
        Episode? single,
        Episode first,
        int total,
        Audience audience,
        ExpoRichContent? poster,
        bool updated = false)
    {
        var culture = audience.Culture;

        // Without the ids of its folder name, which a show Jellyfin has not named yet still has.
        var name = MediaNotificationHelper.NameOf(series).Escape();
        var data = new Dictionary<string, object?>();
        List<string> body = [];
        string title;

        if (updated)
        {
            title = localization.GetString(single is null ? "EpisodesUpdatedTitle" : "EpisodeUpdatedTitle", culture);
            if (single is not null)
            {
                data["id"] = single.Id.ToString("N");
            }

            body.Add(single?.IndexNumber is { } number && season.IndexNumber is { } seasonNumber
                ? localization.GetFormatted("SeriesSeasonAndEpisode", culture, name, seasonNumber.ToString("00", culture), number.ToString("00", culture))
                : season.IndexNumber is { } index
                    ? localization.GetFormatted("SeriesSeason", culture, name, index)
                    : single?.IndexNumber is { } episodeNumber
                        ? localization.GetFormatted("Series Episode", culture, name, episodeNumber)
                        : name);
        }
        else if (single is not null)
        {
            title = localization.GetString("EpisodeAddedTitle", culture);
            data["id"] = single.Id.ToString("N"); // only provide for a single episode notification

            // Both episode & season information is available
            if (single.IndexNumber != null && season.IndexNumber != null)
            {
                body.Add(localization.GetFormatted(
                    key: "EpisodeNumberAddedForSeason",
                    cultureInfo: culture,
                    args: [name, single.IndexNumber, season.IndexNumber]));
            }
            // only episode information is available
            else if (single.IndexNumber != null)
            {
                body.Add(localization.GetFormatted(
                    key: "EpisodeAdded",
                    cultureInfo: culture,
                    args: [name, single.IndexNumber]));
            }
            // only season information is available
            else if (season.IndexNumber != null)
            {
                body.Add(localization.GetFormatted(
                    key: "EpisodeAddedForSeason",
                    cultureInfo: culture,
                    args: [name, season.IndexNumber]));
            }
        }
        else
        {
            title = localization.GetString("EpisodesAddedTitle", culture);

            body.Add(season.IndexNumber != null
                ? localization.GetFormatted(
                    key: "TotalEpisodesAddedForSeason",
                    cultureInfo: culture,
                    args: [name, total, season.IndexNumber])
                : localization.GetFormatted(
                    key: "EpisodesAddedToSeries",
                    cultureInfo: culture,
                    args: [name, total]));
        }

        data["seasonIndex"] = season.IndexNumber;
        data["seriesId"] = series.Id.ToString("N");
        data["type"] = first.GetType().Name.Escape();

        return new ExpoNotificationRequest
        {
            Title = title,
            Body = string.Join("\n", body),
            Data = data,
            RichContent = poster
        };
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded += ItemAddedHandler;
        _libraryManager.ItemUpdated += ItemUpdatedHandler;
        _libraryManager.ItemRemoved += ItemRemovedHandler;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= ItemAddedHandler;
        _libraryManager.ItemUpdated -= ItemUpdatedHandler;
        _libraryManager.ItemRemoved -= ItemRemovedHandler;

        // Sent rather than dropped, the batches still gathering and the messages held for their
        // title's metadata: Jellyfin does not add a title again after a restart, so they would
        // otherwise reach nobody (#289).
        var sending = SendEverything(
            [.. _seasonItems.Keys.ToList().Select<Guid, Func<Task>>(seasonId => () => Gathered(seasonId))],
            () => FlushPending(_held.SendAll, _arrivals.SendAll),
            e => _logger.LogError(e, "Could not send a new item message as the server stopped"));

        try
        {
            await sending.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("The server stopped before every new item message held back was sent");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _arrivals.Dispose();
        _held.Dispose();
    }
}
