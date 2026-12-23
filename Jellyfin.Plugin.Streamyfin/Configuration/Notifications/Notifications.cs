using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;

namespace Jellyfin.Plugin.Streamyfin.Configuration.Notifications;


/// <summary>
/// Configuration for a notification
/// </summary>
public class NotificationConfiguration
{
    [Display(Name = "Enabled", Description = "Send the notifications for this event.")]
    [JsonPropertyName(name: "enabled")]
    public bool Enabled { get; set; }

    [Display(Name = "Recent event threshold", Description = "How long to wait, in seconds, before the same event can notify again. Only a session started, a playback started, a failed task, a changed plugin and a refused sign in wait; the other events ignore it.")]
    [JsonPropertyName(name: "recentEventThreshold")]
    public double? RecentEventThreshold { get; set; }
}

public class ItemAddedNotificationConfiguration: NotificationConfiguration
{
    /// <summary>
    /// How long, in seconds, a new title's message waits for Jellyfin's metadata when nothing
    /// says otherwise: it usually came long before, and is late when many titles are added at
    /// once (#299).
    /// </summary>
    public const double UsualWaitForTitleMetadata = 60;

    /// <summary>
    /// The longest wait for a title's metadata, in seconds: everyone's message waits for it.
    /// </summary>
    public const double LongestWaitForTitleMetadata = 600;

    /// <summary>
    /// How long, in seconds, a new title's message waits for its id while somebody waits for a
    /// title (#289), and an account with parental control for its rating (#296) and for those of
    /// new episodes (#362), when nothing says otherwise.
    /// </summary>
    public const double UsualWaitForTitleId = 600;

    /// <summary>
    /// The longest wait for a title's id or rating, in seconds: a message held longer is not
    /// news any more.
    /// </summary>
    public const double LongestWaitForTitleId = 3600;

    /// <summary>
    /// How long, in seconds, a copy of a title leaves out the people told about it when nothing
    /// says otherwise: copies of one title, a 4K library beside the main one, usually come
    /// within the hour of each other (#289).
    /// </summary>
    public const double UsualCopiesWithin = 3600;

    /// <summary>
    /// The longest window for copies, in seconds: the day the record of who was told is kept.
    /// </summary>
    public const double LongestCopiesWithin = 86400;

    [Display(Name = "Enabled libraries", Description = "The libraries whose new items get announced. Leave them all out to announce every library.")]
    [JsonPropertyName(name: "enabledLibraries")]
    public string[]? EnabledLibraries { get; set; }

    [Display(Name = "Wait for the title's metadata", Description = "How long, in seconds, a new movie's message, or a new show's batch of episodes, waits after its minute for Jellyfin's metadata to bring the title's name, poster and rating. It goes as soon as they are there. 0 does not wait for them. A minute when left empty, ten minutes at most.")]
    [Bounds(0, LongestWaitForTitleMetadata)]
    [JsonPropertyName(name: "waitForTitleMetadata")]
    public double? WaitForTitleMetadata { get; set; }

    [Display(Name = "Wait for the title's id or rating", Description = "How long, in seconds, a new title's message waits for two things. While somebody waits for a title, it waits for Jellyfin's metadata to find its TMDB or TVDB id, so the people who waited for that title get only the awaited title message. And an account with parental control is told about a new title, or new episodes, only once their metadata came, which says whether it may open them: if the metadata does not come in time, it is not told. 0 waits for neither. Ten minutes when left empty, an hour at most.")]
    [Bounds(0, LongestWaitForTitleId)]
    [JsonPropertyName(name: "waitForTitleId")]
    public double? WaitForTitleId { get; set; }

    [Display(Name = "Copies of a title within", Description = "How long, in seconds, after people were told a movie arrived, or a title they waited for, a copy of it leaves them out of its new item message: one in another library, a 4K one beside the main one, or the same file Jellyfin adds twice. 0 never does. An hour when left empty, a day at most.")]
    [Bounds(0, LongestCopiesWithin)]
    [JsonPropertyName(name: "copiesWithin")]
    public double? CopiesWithin { get; set; }
}

public class Notifications
{
    [Display(Name = "Wording", Description = "Write any of the plugin's sentences differently, per language. Keep the placeholders the sentence has.")]
    [JsonPropertyName(name: "wording")]
    public List<WordingOverride>? Wording { get; set; }

    [NotNull]
    [Display(Name = "Session started", Description = "Admins get notified when a Jellyfin user comes online.")]
    [AboutSomebodyElse]
    [RecentEventWait(RecentEventWaitAttribute.Usual)]
    [JsonPropertyName(name: "sessionStarted")]
    public NotificationConfiguration? SessionStarted { get; set; }

    [NotNull]
    [Display(Name = "Playback started", Description = "Admins get notified when a Jellyfin user starts playing something.")]
    [AboutSomebodyElse]
    [RecentEventWait(RecentEventWaitAttribute.Usual)]
    [JsonPropertyName(name: "playbackStarted")]
    public NotificationConfiguration? PlaybackStarted { get; set; }

    [NotNull]
    [Display(Name = "User locked out", Description = "Admins, and the user themselves, get notified when Jellyfin locks an account.")]
    [AboutSomebodyElse]
    [JsonPropertyName(name: "userLockedOut")]
    public NotificationConfiguration? UserLockedOut { get; set; }

    [NotNull]
    [Display(Name = "Item added", Description = "Get notified when Jellyfin adds new movies or episodes.")]
    [JsonPropertyName(name: "itemAdded")]
    public ItemAddedNotificationConfiguration? ItemAdded { get; set; }

    [NotNull]
    [Display(Name = "Awaited title", Description = "People get notified when a title they asked to be told about arrives, even with new items or its library turned off, unless they paused their notifications.")]
    [JsonPropertyName(name: "awaitedTitle")]
    public NotificationConfiguration? AwaitedTitle { get; set; }

    [NotNull]
    [Display(Name = "Scheduled task failed", Description = "Admins get notified when one of the server's scheduled tasks fails, with the reason it gave.")]
    [RecentEventWait(RecentEventWaitAttribute.Usual)]
    [JsonPropertyName(name: "taskFailed")]
    public NotificationConfiguration? TaskFailed { get; set; }

    [NotNull]
    [Display(Name = "Plugin changed", Description = "Admins get notified when a plugin is installed, updated or uninstalled.")]
    [RecentEventWait(RecentEventWaitAttribute.Usual)]
    [JsonPropertyName(name: "pluginChanged")]
    public NotificationConfiguration? PluginChanged { get; set; }

    [NotNull]
    [Display(Name = "Failed sign in", Description = "Admins get notified when a sign in is refused, with the name that was tried and where it came from. Notifications about the same address wait five minutes by default.")]
    [AboutSomebodyElse]
    [RecentEventWait(RecentEventWaitAttribute.SignInFailed)]
    [JsonPropertyName(name: "signInFailed")]
    public NotificationConfiguration? SignInFailed { get; set; }
}