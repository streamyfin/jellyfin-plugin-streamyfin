using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Extensions;
using Jellyfin.Plugin.Streamyfin.PushNotifications.models;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events;

/// <summary>
/// Session start notifier.
/// </summary>
public class PlaybackStartEvent(
    ILoggerFactory loggerFactory,
    LocalizationHelper localization,
    IServerApplicationHost applicationHost,
    NotificationHelper notificationHelper,
    TimeProvider? time = null
) : BaseEvent(loggerFactory, localization, applicationHost, notificationHelper, time), IEventConsumer<PlaybackStartEventArgs>
{

    /// <inheritdoc />
    public async Task OnEvent(PlaybackStartEventArgs? eventArgs)
    {
        if (eventArgs == null
            || !_notificationHelper.Wants("playbackStarted", Config?.notifications?.PlaybackStarted))
        {
            _logger.LogInformation("PlaybackStartEvent received but currently disabled.");
            return;
        }

        if (eventArgs.Item is null)
        {
            return;
        }

        if (eventArgs.Item.IsThemeMedia)
        {
            // Don't report theme song or local trailer playback.
            return;
        }

        if (eventArgs.Users.Count == 0)
        {
            // No users in playback session.
            return;
        }
        _logger.LogInformation("PlaybackStartEvent received.");

        CleanupOldEntriesNowAndThen();

        // Who is watching, decided before anything is written: the same playback is one
        // event whatever language the message ends up in, and the wait is on the pair of
        // the item and the user rather than on the sentence, which now varies.
        var watching = eventArgs.Users
            .Where(user => !HasRecentlyProcessed($"playback:{eventArgs.Item.Id}:{user.Id}"))
            .ToList();

        if (watching.Count > 0)
        {
            SendDetached(
                _notificationHelper.SendForEvent(
                    "playbackStarted",
                    Config?.notifications?.PlaybackStarted,
                    byDefault: user => user.IsAdministrator(),
                    // Nobody is told about what they are watching themselves.
                    andAlso: user => !eventArgs.Users.Any(watcher => watcher.Id.Equals(user.Id)),
                    write: audience => watching
                        .Select(user =>
                            MediaNotificationHelper.CreateMediaNotification(
                                localization: _localization,
                                title: _localization.GetString("PlaybackStartTitle", audience.Culture),
                                body: [_localization.GetFormatted("UserWatching", audience.Culture, user.Username)],
                                item: eventArgs.Item,
                                culture: audience.Culture
                            )
                        )
                        .OfType<ExpoNotificationRequest>()
                        .ToArray()
                ),
                "playback started");
        }
        else _logger.LogInformation("There are no valid notifications to send.");
    }

    /// <inheritdoc />
    protected override TimeSpan GetRecentEventThreshold() => WaitIn(Config?.notifications);

    // A configuration with no block for the event threw here and lost the notification.
    internal static TimeSpan WaitIn(Notifications? notifications) =>
        WaitFor(notifications?.PlaybackStarted, "playbackStarted");
}