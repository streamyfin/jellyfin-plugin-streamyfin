using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.IO.Compression;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Db;
using Jellyfin.Plugin.Streamyfin.Extensions;
using Jellyfin.Plugin.Streamyfin.PushNotifications.models;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications;

public class NotificationHelper
{
    /// <summary>
    /// The name of the configured client that talks to Expo. Its timeout lives with the
    /// registration in <c>PluginServiceRegistrator</c> rather than at this call site.
    /// </summary>
    public const string ExpoClientName = "streamyfin-expo";

    private const string SendUri = "https://exp.host/--/api/v2/push/send";

    private const string ReceiptsUri = "https://exp.host/--/api/v2/push/getReceipts";

    /// <summary>
    /// How many ticket ids Expo takes in one receipts request.
    /// </summary>
    public const int MaxReceiptsPerRequest = 1000;

    private readonly ILogger<NotificationHelper>? _logger;
    private readonly SerializationHelper _serializationHelper;
    private readonly IUserManager? _userManager;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ExpoRetry _retry;
    private readonly ExpoRetry _retryReads;
    private readonly TimeProvider _time;

    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationHelper"/> class.
    /// </summary>
    /// <param name="loggerFactory">Where the sends are reported.</param>
    /// <param name="userManager">Jellyfin's users, for the admin recipients.</param>
    /// <param name="serializationHelper">The plugin's serializer.</param>
    /// <param name="httpClientFactory">The factory holding the configured Expo client.</param>
    /// <param name="retry">
    /// When a refused request is worth making again. Defaults to
    /// <see cref="ExpoRetry.Default"/>; a test passes <see cref="ExpoRetry.Immediate"/>
    /// rather than sleeping through its own retries.
    /// </param>
    /// <param name="applicationHost">The server, for the id its messages carry.</param>
    /// <param name="time">The clock, which the waits between two tries run on too.</param>
    public NotificationHelper(
        ILoggerFactory? loggerFactory,
        IUserManager? userManager,
        SerializationHelper serializationHelper,
        IHttpClientFactory httpClientFactory,
        ExpoRetry? retry = null,
        IServerApplicationHost? applicationHost = null,
        TimeProvider? time = null)
    {
        ServerId = applicationHost?.SystemId;
        _logger = loggerFactory?.CreateLogger<NotificationHelper>();
        _userManager = userManager;
        _serializationHelper = serializationHelper;
        _httpClientFactory = httpClientFactory;
        _retry = retry ?? ExpoRetry.Default;
        _retryReads = _retry.ForSomethingThatOnlyReads();
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// Gets this server's id, as Jellyfin gives it to the app.
    /// </summary>
    internal string? ServerId { get; }

    /// <summary>
    /// The devices of the users who may be told about something, each once.
    /// </summary>
    /// <param name="tokens">The registered devices.</param>
    /// <param name="mayKnow">Whether a user may be told, by user id. Asked once per user.</param>
    /// <returns>The tokens to send to, in the order the devices were given.</returns>
    /// <remarks>
    /// A token is taken to belong to the user on its row. The database keeps that true by
    /// leaving each token on one row, the device that registered it last.
    /// </remarks>
    internal static List<string> RecipientsWho(IEnumerable<DeviceToken> tokens, Func<Guid, bool> mayKnow)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(mayKnow);

        var answers = new Dictionary<Guid, bool>();

        bool Allowed(Guid user)
        {
            if (!answers.TryGetValue(user, out var allowed))
            {
                allowed = mayKnow(user);
                answers[user] = allowed;
            }

            return allowed;
        }

        return tokens
            .Where(token => Allowed(token.UserId))
            .Select(token => token.Token)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The devices of the users who may be told about something, one row per token.
    /// </summary>
    /// <param name="devices">The registered devices.</param>
    /// <param name="mayKnow">Whether a user may be told, by user id. Asked once per user.</param>
    /// <returns>The rows to send to, in the order they were given.</returns>
    internal static List<DeviceToken> DevicesWho(IEnumerable<DeviceToken> devices, Func<Guid, bool> mayKnow)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(mayKnow);

        var answers = new Dictionary<Guid, bool>();

        bool Allowed(Guid user)
        {
            if (!answers.TryGetValue(user, out var allowed))
            {
                allowed = mayKnow(user);
                answers[user] = allowed;
            }

            return allowed;
        }

        return devices
            .Where(device => Allowed(device.UserId))
            .GroupBy(device => device.Token, StringComparer.Ordinal)
            .Select(sameToken => sameToken.First())
            .ToList();
    }

    /// <summary>
    /// The devices grouped by what a message written for them would say.
    /// </summary>
    /// <param name="devices">The devices to send to.</param>
    /// <returns>One group per audience, each with the tokens to write it for.</returns>
    /// <remarks>
    /// One message is written per audience rather than per device: a server with fifty
    /// phones in two languages and one address writes two messages, not fifty. A device
    /// that named no language is written to in the server's, and one that named no address
    /// gets a notification without its poster. The devices that show the buttons are written
    /// for one person at a time, since the message says whose account they act on.
    /// </remarks>
    internal static List<(Audience Audience, List<string> Tokens)> ByAudience(IEnumerable<DeviceToken> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);

        return devices
            .GroupBy(device => (
                Language: DeviceLanguage.Stored(device.Language),
                Server: DeviceServer.Stored(device.ServerUrl),
                Shows: ShownBy(device)))
            .Select(together => (
                new Audience(
                    DeviceLanguage.CultureOf(together.Key.Language),
                    together.Key.Server,
                    together.Key.Shows.Channels,
                    together.Key.Shows.Categories,
                    together.Key.Shows.User),
                together.Select(device => device.Token).Distinct(StringComparer.Ordinal).ToList()))
            .ToList();
    }

    /// <summary>
    /// What a device shows of a message's marks, and whose it is when it shows the buttons.
    /// </summary>
    /// <param name="device">The device.</param>
    /// <returns>Whether it has the channels and the buttons, and its person with the buttons.</returns>
    internal static (bool Channels, bool Categories, Guid User) ShownBy(DeviceToken device)
    {
        ArgumentNullException.ThrowIfNull(device);

        var categories = device.Capabilities?.HasCategories == true;
        return (device.Capabilities?.HasChannels == true, categories, categories ? device.UserId : default);
    }

    /// <summary>
    /// The messages a posted notification makes: one for every device, or, relayed for an event,
    /// one per kind of device, so a channel only goes to a device that created it, and per person
    /// where it has buttons.
    /// </summary>
    /// <param name="devices">The devices to send to.</param>
    /// <param name="notification">What was posted.</param>
    /// <param name="serverId">This server's id, as Jellyfin gives it to the app.</param>
    /// <returns>Each message, with the devices it goes to.</returns>
    internal static List<ExpoNotificationRequest> PostedTo(IEnumerable<DeviceToken> devices, Notification notification, string? serverId)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(notification);

        var subject = notification.EventKey is { } key ? new NotificationSubject(key) : null;

        return devices
            // Without an event there is nothing to mark, so every device gets the same message.
            .GroupBy(device => subject is null ? default : ShownBy(device))
            .Select(together =>
            {
                var message = notification.ToExpoNotification();
                message.To = [.. together.Select(device => device.Token).Distinct()];
                if (subject is not null)
                {
                    MessageMarks.Apply(subject, message, new Audience(null, null, together.Key.Channels, together.Key.Categories, together.Key.User), serverId);
                }

                return message;
            })
            .ToList();
    }

    /// <summary>
    /// Whether an event is worth building at all.
    /// </summary>
    /// <param name="eventKey">The event, by the key the configuration and the page use.</param>
    /// <param name="server">What the server says about it, which may be nothing.</param>
    /// <returns>True when the server wants it, or when some level asked for it.</returns>
    /// <remarks>
    /// Asked at the top of an event, where it used to be enough to read the server's own
    /// switch. It is the cheap half of the same question <see cref="SendForEvent"/> asks
    /// per account, and it exists so that an event nobody wants costs a read of two small
    /// tables rather than a message and a place in its own dedupe.
    /// </remarks>
    public bool Wants(string eventKey, NotificationConfiguration? server) =>
        NotificationTargets
            .From(StreamyfinPlugin.Instance?.Database)
            .AnybodyWants(eventKey, server is { Enabled: true });

    /// <summary>
    /// Sends an event to everyone it reaches, once the groups and the users have had their
    /// say about it.
    /// </summary>
    /// <param name="eventKey">The event, by the key the configuration and the page use.</param>
    /// <param name="server">What the server says about it, which may be nothing.</param>
    /// <param name="byDefault">
    /// Who the event is for when no level says otherwise: the administrators for the ones
    /// about the server itself, anybody for a new item.
    /// </param>
    /// <param name="andAlso">
    /// A rule the event cannot be given away from, or <c>null</c>. A new item is only
    /// announced to people who may open it, whatever a level says.
    /// </param>
    /// <param name="write">Writes the messages for one audience, called once per audience.</param>
    /// <param name="subject">
    /// What the event is about, for what each person kept and for the channel, thread and
    /// buttons of its messages; the event alone when nothing more is known.
    /// </param>
    /// <param name="watching">How to ask whether somebody follows a show, for new episodes.</param>
    /// <param name="telling">Hears who it goes to, by Jellyfin user id, just before it goes.</param>
    /// <returns>Expo's response, or null when nobody is to be told or Expo did not answer.</returns>
    public async Task<ExpoNotificationResponse?> SendForEvent(
        string eventKey,
        NotificationConfiguration? server,
        Func<User, bool> byDefault,
        Func<User, bool>? andAlso,
        Func<Audience, ExpoNotificationRequest[]> write,
        NotificationSubject? subject = null,
        IShowWatching? watching = null,
        Action<IReadOnlyCollection<Guid>>? telling = null) =>
        PrepareForEvent(eventKey, server, byDefault, andAlso, write, subject, watching, telling) is { } send
            ? await send().ConfigureAwait(false)
            : null;

    /// <summary>
    /// Everything <see cref="SendForEvent"/> does before the first request to Expo: works out who
    /// is told, and writes the messages.
    /// </summary>
    /// <param name="eventKey">The event, by the key the configuration and the page use.</param>
    /// <param name="server">What the server says about it, which may be nothing.</param>
    /// <param name="byDefault">Who the event is for when no level says otherwise.</param>
    /// <param name="andAlso">A rule the event cannot be given away from, or <c>null</c>.</param>
    /// <param name="write">Writes the messages for one audience, called once per audience.</param>
    /// <param name="subject">What the event is about, or the event alone.</param>
    /// <param name="watching">How to ask whether somebody follows a show, for new episodes.</param>
    /// <param name="telling">Hears who it goes to, by Jellyfin user id, before the messages are written.</param>
    /// <returns>The send, to start once, or null when nobody is to be told.</returns>
    /// <remarks>
    /// Not async, on purpose: a read that fails throws here, when nobody was told anything, so a
    /// caller can try again. Once the send started, a failure may have reached somebody (#395).
    /// </remarks>
    internal Func<Task<ExpoNotificationResponse?>>? PrepareForEvent(
        string eventKey,
        NotificationConfiguration? server,
        Func<User, bool> byDefault,
        Func<User, bool>? andAlso,
        Func<Audience, ExpoNotificationRequest[]> write,
        NotificationSubject? subject = null,
        IShowWatching? watching = null,
        Action<IReadOnlyCollection<Guid>>? telling = null)
    {
        ArgumentNullException.ThrowIfNull(byDefault);
        ArgumentNullException.ThrowIfNull(write);

        if (_userManager is null)
        {
            _logger?.LogWarning("No user manager available, cannot work out who {Event} reaches", eventKey);
            return null;
        }

        var devices = StreamyfinPlugin.Instance?.Database.GetAllDeviceTokens() ?? [];
        var targets = NotificationTargets.From(StreamyfinPlugin.Instance?.Database);
        var serverEnabled = server is { Enabled: true };
        var preferences = StreamyfinPlugin.Instance?.Database.AllNotificationPreferences() ?? [];
        var about = subject ?? new NotificationSubject(eventKey);
        var now = _time.GetUtcNow().UtcDateTime;

        var recipients = DevicesWho(devices, userId =>
        {
            if (userId.Equals(default))
            {
                return false;
            }

            var user = _userManager.GetUserById(userId);

            return user is not null
                && !user.IsDisabled()
                && targets.Reaches(eventKey, userId, serverEnabled, byDefault(user))
                && (andAlso?.Invoke(user) ?? true)
                // Last, and only ever narrowing: what the person kept of what they were sent.
                && KeepsFor(preferences.GetValueOrDefault(userId), about, now, user, watching);
        });

        if (recipients.Count == 0)
        {
            _logger?.LogInformation("Nobody is to be told about {Event}, so nothing was sent", eventKey);
            return null;
        }

        telling?.Invoke([.. recipients.Select(device => device.UserId).Distinct()]);

        return PrepareForDevices(recipients, write, about, refused: null);
    }

    /// <summary>
    /// The devices whose owner kept a notification relayed for an event.
    /// </summary>
    /// <param name="devices">The devices the notification is aimed at.</param>
    /// <param name="eventKey">The event, or <c>null</c> for a notification nobody can turn off.</param>
    /// <param name="preferences">Everyone's choices.</param>
    /// <param name="nowUtc">The moment it is sent.</param>
    /// <returns>The devices to send to.</returns>
    internal static List<DeviceToken> KeptBy(
        IEnumerable<DeviceToken> devices,
        string? eventKey,
        IReadOnlyDictionary<Guid, NotificationPreferences> preferences,
        DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(preferences);

        if (eventKey is null)
        {
            return [.. devices];
        }

        var subject = new NotificationSubject(eventKey);
        return [.. devices.Where(device =>
            PersonalRule.Keeps(preferences.GetValueOrDefault(device.UserId), subject, nowUtc, _ => false))];
    }

    /// <summary>
    /// Whether a person keeps a message their levels sent them.
    /// </summary>
    /// <param name="mine">What they chose, or nothing.</param>
    /// <param name="subject">What the message is about.</param>
    /// <param name="nowUtc">The moment it is sent.</param>
    /// <param name="user">The person.</param>
    /// <param name="watching">How to ask about a show, or nothing for an event about none.</param>
    /// <returns>True when it goes to their devices.</returns>
    internal static bool KeepsFor(
        NotificationPreferences? mine,
        NotificationSubject subject,
        DateTime nowUtc,
        User user,
        IShowWatching? watching) =>
        PersonalRule.Keeps(mine, subject, nowUtc, series =>
            mine is not null
            && watching is not null
            && PersonalRule.Follows(
                mine.Follow,
                watching.IsFavorite(user, series),
                () => watching.HasStarted(user, series)));

    /// <summary>
    /// Sends to these devices, each in the language it asked for.
    /// </summary>
    /// <param name="devices">Who to send to.</param>
    /// <param name="write">
    /// Writes the messages for one audience. Called once per audience among the devices, so
    /// it has to build its messages each time rather than hand back the same objects.
    /// </param>
    /// <param name="subject">
    /// What the messages are about, to mark them with their channel, thread and buttons;
    /// nothing for a message about nothing in particular.
    /// </param>
    /// <param name="refused">
    /// Hears the status Expo refused a batch with, after the retries it allows, for a caller
    /// that acts on why nothing was sent; nothing to only log it.
    /// </param>
    /// <returns>Expo's response, or null when there is nobody to send to.</returns>
    public async Task<ExpoNotificationResponse?> SendToDevices(
        IEnumerable<DeviceToken> devices,
        Func<Audience, ExpoNotificationRequest[]> write,
        NotificationSubject? subject = null,
        Action<HttpStatusCode>? refused = null) =>
        PrepareForDevices(devices, write, subject, refused) is { } send
            ? await send().ConfigureAwait(false)
            : null;

    // Writes the messages. The send it hands back is all that talks to Expo.
    private Func<Task<ExpoNotificationResponse?>>? PrepareForDevices(
        IEnumerable<DeviceToken> devices,
        Func<Audience, ExpoNotificationRequest[]> write,
        NotificationSubject? subject,
        Action<HttpStatusCode>? refused)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(write);

        var groups = ByAudience(devices);

        if (groups.Count == 0)
        {
            _logger?.LogInformation("No device to send to");
            return null;
        }

        var messages = new List<ExpoNotificationRequest>();

        foreach (var (audience, tokens) in groups)
        {
            foreach (var message in write(audience))
            {
                message.To = tokens;
                if (subject is not null)
                {
                    MessageMarks.Apply(subject, message, audience, ServerId);
                }

                messages.Add(message);
            }
        }

        return () =>
        {
            _logger?.LogInformation(
                "Sending {Messages} notification(s) to {Devices} device(s), written {Audiences} time(s)",
                messages.Count,
                groups.Sum(group => group.Tokens.Count),
                groups.Count);

            return SendBatches([.. messages], refused);
        };
    }

    /// <summary>
    /// Whether an account may be told about something it can open.
    /// </summary>
    /// <param name="user">The account, or <c>null</c> when it is gone.</param>
    /// <param name="canOpen">Whether the account may open the thing.</param>
    /// <returns>True when the account exists, is not disabled, and may open it.</returns>
    /// <remarks>
    /// Jellyfin refuses every request a disabled account makes, but its devices are still
    /// registered here, so without this it went on hearing about new items.
    /// </remarks>
    internal static bool MayBeTold(User? user, Func<User, bool> canOpen)
    {
        ArgumentNullException.ThrowIfNull(canOpen);

        return user is not null && !user.IsDisabled() && canOpen(user);
    }

    /// <summary>
    /// The devices whose account may still be told anything: it exists and is not disabled.
    /// </summary>
    /// <param name="tokens">The devices a notification is aimed at.</param>
    /// <param name="userById">The account an id names, or <c>null</c> when there is none.</param>
    /// <returns>The devices of accounts that may be told, in order.</returns>
    /// <remarks>
    /// The notifications route took every registered device, or a named account's, as it found
    /// them: a disabled account, or a deleted one whose devices nothing removed, went on hearing
    /// what integrations and Seerr relayed, where every other path tells it nothing. Each
    /// account is looked up once.
    /// </remarks>
    internal static List<DeviceToken> Reachable(IEnumerable<DeviceToken> tokens, Func<Guid, User?> userById)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(userById);

        var told = new Dictionary<Guid, bool>();
        return tokens
            .Where(token => token.UserId != Guid.Empty
                && (told.TryGetValue(token.UserId, out var may) ? may : told[token.UserId] = MayBeTold(userById(token.UserId), _ => true)))
            .ToList();
    }

    /// <summary>
    /// Whether what an account may open depends on a title's metadata: a maximum rating, blocked
    /// or allowed tags, or unrated items blocked (#296).
    /// </summary>
    /// <param name="user">The account.</param>
    /// <returns><c>true</c> when it can only be told about a title once its metadata came.</returns>
    /// <remarks>
    /// The four things Jellyfin's <c>BaseItem.IsParentalAllowed</c> reads.
    /// </remarks>
    internal static bool HasParentalControl(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return user.MaxParentalRatingScore.HasValue
            || user.GetPreference(PreferenceKind.BlockedTags).Length > 0
            || user.GetPreference(PreferenceKind.AllowedTags).Length > 0
            || user.GetPreference(PreferenceKind.BlockUnratedItems).Length > 0;
    }

    /// <summary>
    /// Narrows who a message goes to down to one of its sends.
    /// </summary>
    /// <param name="recipients">Who this send goes to.</param>
    /// <param name="goesTo">Who the whole message goes to.</param>
    /// <returns>The question to ask about a user.</returns>
    internal static Func<User, bool> Only(Recipients recipients, Func<User, bool> goesTo)
    {
        ArgumentNullException.ThrowIfNull(goesTo);

        return recipients switch
        {
            Recipients.WithoutParentalControl => user => !HasParentalControl(user) && goesTo(user),
            Recipients.WithParentalControl => user => HasParentalControl(user) && goesTo(user),
            _ => goesTo
        };
    }

    /// <summary>
    /// How many accounts with parental control have a device and may still be told anything.
    /// </summary>
    /// <param name="devices">The registered devices.</param>
    /// <param name="userById">The account an id names, or <c>null</c> when there is none.</param>
    /// <returns>The number of accounts, each looked up once.</returns>
    internal static int WithParentalControl(IEnumerable<DeviceToken> devices, Func<Guid, User?> userById)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(userById);

        return devices
            .Select(device => device.UserId)
            .Where(id => id != Guid.Empty)
            .Distinct()
            .Count(id => MayBeTold(userById(id), HasParentalControl));
    }

    /// <summary>
    /// How many accounts with parental control have a device on this server.
    /// </summary>
    /// <returns>The number of accounts.</returns>
    public int WithParentalControl() =>
        _userManager is null
            ? 0
            : WithParentalControl(StreamyfinPlugin.Instance?.Database.GetAllDeviceTokens() ?? [], _userManager.GetUserById);

    /// <summary>
    /// Whether a user may be told about every one of these items.
    /// </summary>
    /// <param name="items">Everything the message describes.</param>
    /// <returns>The question to ask about a user.</returns>
    /// <remarks>
    /// A message about a batch names more than the one item it was authorized on. A season
    /// can be visible while an episode in it is not, since an episode carries its own
    /// rating and its own tags and <c>IsVisibleStandalone</c> looks at the item it is given
    /// and its parents, never at its children.
    /// </remarks>
    internal static Func<User, bool> CanOpenEvery(IReadOnlyCollection<BaseItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        return user => items.All(item => item.IsVisibleStandalone(user));
    }

    /// <summary>
    /// Sends messages to the devices they name, in as many requests as Expo needs.
    /// </summary>
    /// <param name="notifications">The messages, each already addressed.</param>
    /// <returns>
    /// The tickets from the batches Expo answered, in the order those recipients went
    /// out, or null when none was answered. A refused batch contributes no tickets, so
    /// the list lines up with the recipients batch by batch and not as a whole: nothing
    /// outside this method should match a ticket to a device by its index.
    /// </returns>
    /// <remarks>
    /// Expo takes a hundred recipients per request and refuses a body past that, whole.
    /// A server with more devices than that had its library notifications refused
    /// entirely, so nobody was told rather than everybody.
    ///
    /// <para>
    /// Each batch is reconciled against its own recipients rather than all of them at
    /// the end. A refused batch then costs only its own devices their pruning, instead
    /// of shifting every later ticket by one position and making the counts disagree,
    /// which <see cref="ExpoTickets.Reconcile"/> answers by doing nothing at all.
    /// </para>
    /// </remarks>
    public Task<ExpoNotificationResponse?> Send(params ExpoNotificationRequest[] notifications) =>
        SendBatches(notifications, refused: null);

    private async Task<ExpoNotificationResponse?> SendBatches(ExpoNotificationRequest[] notifications, Action<HttpStatusCode>? refused)
    {
        ArgumentNullException.ThrowIfNull(notifications);

        var batches = ExpoBatching.Chunk(notifications);

        if (batches.Count > 1)
        {
            _logger?.LogInformation(
                "Sending to {Recipients} device(s) in {Batches} requests, since Expo takes {Limit} at a time",
                batches.Sum(batch => batch.Sum(notification => notification.To.Count)),
                batches.Count,
                ExpoBatching.MaxRecipientsPerRequest);
        }

        var tickets = new List<TicketStatus>();
        var errors = new List<Errors>();
        var answered = false;

        for (var sent = 0; sent < batches.Count; sent++)
        {
            var batch = batches[sent];

            // The order Expo answers in. One ticket comes back per recipient, and that
            // position is the only thing tying an error ticket to the device it came from.
            var recipients = batch.SelectMany(notification => notification.To).ToList();

            // When this batch left, so a device that registers the same token while Expo is
            // answering is not removed by what it says about the installation before it.
            var sentAt = _time.GetUtcNow().UtcDateTime;

            // No token: the event handlers that send have none to give, and the route leaves
            // its own out so that a caller that stops waiting does not stop the send between
            // two batches. The client timeout is what bounds it.
            var response = await PostToExpo<ExpoNotificationResponse>(
                SendUri,
                _serializationHelper.ToJson(batch),
                _retry,
                CancellationToken.None,
                refused).ConfigureAwait(false);

            PruneAndQueue(recipients, response, sentAt);

            // Expo refusing one batch after its retries is Expo refusing this send. The
            // rest would be nine more batches of the same request, each with its own
            // waits: a thousand recipients against a server answering 429 would keep an
            // event handler, or the caller of the route, waiting twenty minutes to reach
            // nobody.
            if (response is null)
            {
                _logger?.LogWarning(
                    "Expo did not answer a batch, so the remaining {Batches} were not sent",
                    batches.Count - sent - 1);
                break;
            }

            answered = true;
            tickets.AddRange(response.Data);

            // What Expo says about the request rather than about a delivery. The caller
            // is handed this response and the notifications route serializes it, so a
            // batch's errors would otherwise be dropped on the way out.
            errors.AddRange(response.Errors);
        }

        return answered ? new ExpoNotificationResponse { Data = tickets, Errors = errors } : null;
    }

    /// <summary>
    /// Asks Expo what became of pushes it accepted earlier.
    /// </summary>
    /// <param name="ticketIds">The ticket ids to ask about, at most a thousand.</param>
    /// <param name="cancellationToken">Stops the call when the server is shutting down.</param>
    /// <returns>The receipts, or null when the request was refused.</returns>
    /// <exception cref="ArgumentOutOfRangeException">More ids than Expo takes at once.</exception>
    /// <remarks>
    /// A ticket only says Expo took the message. Whether it arrived, and above all
    /// whether the device is gone, is only ever in the receipt. Nothing called this
    /// before P4.2, so a token stayed in the database after its app was uninstalled and
    /// every later send to it went nowhere.
    /// </remarks>
    public async Task<ExpoReceiptResponse?> FetchReceipts(
        IReadOnlyList<string> ticketIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ticketIds);

        if (ticketIds.Count == 0)
        {
            return null;
        }

        // Expo rejects the request past its cap, and a rejection is not an answer, so the
        // rows would simply be asked about again every hour until they expired unread.
        // Louder than a caller quietly never collecting anything.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ticketIds.Count, MaxReceiptsPerRequest);

        // Asking what became of a ticket changes nothing, so unlike a send it is worth
        // asking again when Expo answers 500 or never answers at all.
        return await PostToExpo<ExpoReceiptResponse>(
            ReceiptsUri,
            _serializationHelper.ToJson(new ExpoReceiptRequest { Ids = [.. ticketIds] }),
            _retryReads,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Acts on what a send answer said about its recipients.
    /// </summary>
    /// <remarks>
    /// Deliberately silent when there is no plugin instance, which is the case in a unit
    /// test: the decision itself is in <see cref="ExpoTickets"/> and is tested there,
    /// without a database.
    /// </remarks>
    private void PruneAndQueue(IReadOnlyList<string> recipients, ExpoNotificationResponse? response, DateTime sentAt)
    {
        var outcome = ExpoTickets.Reconcile(recipients, response, _logger);

        var database = StreamyfinPlugin.Instance?.Database;
        if (database is null)
        {
            return;
        }

        if (outcome.DeadTokens.Count > 0)
        {
            var removed = database.RemoveDeviceTokensNamed(
                outcome.DeadTokens.ToDictionary(token => token, _ => sentAt, StringComparer.Ordinal));

            _logger?.LogInformation(
                "Expo reported {Devices} device(s) as no longer registered, {Rows} token row(s) removed",
                outcome.DeadTokens.Count,
                removed);
        }

        if (outcome.Pending.Count > 0)
        {
            database.AddExpoReceipts(
                outcome.Pending.Select(pending => (pending.TicketId, pending.Token)),
                sentAt);
        }
    }

    private async Task<T?> PostToExpo<T>(
        string uri,
        string serializedRequest,
        ExpoRetry retry,
        CancellationToken cancellationToken,
        Action<HttpStatusCode>? refused = null)
        where T : class
    {
        _logger?.LogDebug("Preparing to call {Uri}", uri);

        for (var tried = 1; ; tried++)
        {
            // From the factory, never a new HttpClient per send: one built inline gets its own
            // connection pool every time and carries the default hundred second timeout, inside
            // an event handler that Jellyfin is waiting on.
            var client = _httpClientFactory.CreateClient(ExpoClientName);
            using var httpRequest = GetHttpRequestMessage(uri, serializedRequest);
            using var rawResponse = await client.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);

            // Expo answers 429 when it is being asked too often, and the body is then not a
            // ticket list. Read as one anyway it yields a response with no tickets, which every
            // caller reads as a delivery that simply had nothing to report.
            if (rawResponse.IsSuccessStatusCode)
            {
                _logger?.LogDebug("Received response");

                return await ReadAnswer<T>(rawResponse.Content, cancellationToken).ConfigureAwait(false);
            }

            var body = await rawResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var shown = body.Length > 500 ? body[..500] : body;
            var wait = retry.Wait(rawResponse.StatusCode, rawResponse.Headers.RetryAfter, tried, _time.GetUtcNow());

            if (wait is null)
            {
                _logger?.LogError(
                    "Expo refused the request to {Uri} with {Status} after {Tries} tr(ies): {Body}",
                    uri,
                    (int)rawResponse.StatusCode,
                    tried,
                    shown);

                refused?.Invoke(rawResponse.StatusCode);
                return null;
            }

            _logger?.LogWarning(
                "Expo answered {Status} for {Uri}, trying again in {Wait}: {Body}",
                (int)rawResponse.StatusCode,
                uri,
                wait.Value,
                shown);

            await Task.Delay(wait.Value, _time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads what Expo answered, whatever it is wrapped in.
    /// </summary>
    /// <remarks>
    /// The request used to say <c>Accept-Encoding: gzip, deflate</c> and nothing
    /// unwrapped what came back, so every answer arrived compressed and was parsed as
    /// JSON: <c>'0x1F' is an invalid start of value</c>, 0x1F being the first byte of a
    /// gzip stream. The hourly receipts task failed with it on a real server, and every
    /// send lost its answer, which is what prunes a dead token and queues its receipt.
    ///
    /// <para>
    /// The request no longer asks for it and the registered client decompresses by
    /// itself. This stays because a proxy in front of a server compresses whatever it
    /// likes, and reading the answer is worth more than being right about who asked.
    /// </para>
    /// </remarks>
    // The same options ReadFromJsonAsync uses, which is what the plain path reads with:
    // web defaults, so "status" matches Status. Deserialising with the bare defaults
    // instead parses the document and hands back a response with nothing in it.
    private static readonly JsonSerializerOptions _asExpoWritesIt = new(JsonSerializerDefaults.Web);

    private static async Task<T?> ReadAnswer<T>(HttpContent content, CancellationToken cancellationToken)
        where T : class
    {
        var encoding = content.Headers.ContentEncoding.LastOrDefault();

        if (encoding is null)
        {
            return await content.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false);
        }

        var raw = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);

        var plain = encoding.ToUpperInvariant() switch
        {
            "GZIP" => new GZipStream(raw, CompressionMode.Decompress),
            "DEFLATE" => new DeflateStream(raw, CompressionMode.Decompress),
            "BR" => (Stream)new BrotliStream(raw, CompressionMode.Decompress),
            _ => raw
        };

        try
        {
            return await JsonSerializer.DeserializeAsync<T>(plain, _asExpoWritesIt, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!ReferenceEquals(plain, raw))
            {
                await plain.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static HttpRequestMessage GetHttpRequestMessage(string uri, string content) => new()
    {
        Method = HttpMethod.Post,
        RequestUri = new Uri(uri),
        Headers =
        {
            { "Host", "exp.host" },
            { "Accept", "application/json" }
        },
        Content = new StringContent(
            content: content,
            encoding: Encoding.UTF8,
            mediaType: "application/json"
        )
    };
}