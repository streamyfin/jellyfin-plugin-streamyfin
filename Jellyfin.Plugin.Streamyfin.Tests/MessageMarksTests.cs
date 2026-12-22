using System;
using System.Collections.Generic;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Jellyfin.Plugin.Streamyfin.PushNotifications.models;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// The channel, thread and buttons a message carries, for the devices that show them.
/// </summary>
public class MessageMarksTests
{
    private static readonly NotificationSubject AnEpisode = new("itemAdded", Guid.NewGuid(), Guid.Parse("a656b907eb3a73532e40e44b968d0225"));

    /// <summary>
    /// A device that created the channels and declared the buttons gets the channel, the
    /// buttons and the thread.
    /// </summary>
    [Fact]
    public void ADeviceThatShowsEverythingGetsEverything()
    {
        var message = new ExpoNotificationRequest();

        MessageMarks.Apply(AnEpisode, message, new Audience(null, null, Channels: true, Categories: true), "server");

        Assert.Equal("new-content", message.ChannelId);
        Assert.Equal("episode", message.CategoryId);
        Assert.Equal("series-a656b907eb3a73532e40e44b968d0225", message.ThreadId);
    }

    /// <summary>
    /// A device that said nothing gets only the thread: a channel it never created would hide
    /// the notification altogether.
    /// </summary>
    [Fact]
    public void ADeviceThatSaidNothingGetsOnlyTheThread()
    {
        var message = new ExpoNotificationRequest();

        MessageMarks.Apply(AnEpisode, message, new Audience(null, null), "server");

        Assert.Null(message.ChannelId);
        Assert.Null(message.CategoryId);
        Assert.Null(message.Data);
        Assert.Equal("series-a656b907eb3a73532e40e44b968d0225", message.ThreadId);
    }

    /// <summary>
    /// A message with buttons says which server and account they are for, beside what it opens,
    /// so the app does not carry them out on another one (#273).
    /// </summary>
    [Fact]
    public void AMessageWithButtonsSaysWhoseItIs()
    {
        var person = Guid.Parse("0f8fad5bd9cb469fa16570867728950e");
        var message = new ExpoNotificationRequest { Data = new Dictionary<string, object?> { ["type"] = "Episode" } };

        MessageMarks.Apply(AnEpisode, message, new Audience(null, null, Categories: true, UserId: person), "server");

        Assert.Equal(
            new Dictionary<string, object?> { ["type"] = "Episode", ["serverId"] = "server", ["userId"] = "0f8fad5bd9cb469fa16570867728950e" },
            message.Data);
    }

    /// <summary>
    /// The thread goes to Expo under the name its service reads.
    /// </summary>
    [Fact]
    public void TheThreadReachesExpoUnderItsName()
    {
        var message = new ExpoNotificationRequest { ThreadId = "new-content" };

        var json = Newtonsoft.Json.JsonConvert.SerializeObject(message);

        Assert.Contains("\"threadId\":\"new-content\"", json, StringComparison.Ordinal);
    }
}
