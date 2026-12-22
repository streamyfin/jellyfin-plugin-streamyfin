using System;
using System.Globalization;
using System.Linq;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Db;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Jellyfin.Plugin.Streamyfin.PushNotifications.models;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// What a device says it can show, kept with its registration.
/// </summary>
public class DeviceCapabilitiesTests : IDisposable
{
    private readonly string _directory = TestDirectory.Create();
    private readonly PluginDatabase _db;

    /// <summary>
    /// Initializes a new instance of the <see cref="DeviceCapabilitiesTests"/> class.
    /// </summary>
    public DeviceCapabilitiesTests()
    {
        _db = new PluginDatabase(_directory);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        TestDirectory.Delete(_directory);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// A device that said nothing, or something unreadable, is taken to show no channel and no
    /// buttons.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{broken")]
    public void ADeviceThatSaidNothingCanShowNothingMore(string? stored)
    {
        Assert.Null(DeviceCapabilities.Read(stored));
    }

    /// <summary>
    /// What a device can show is read back as it was written.
    /// </summary>
    [Fact]
    public void WhatIsWrittenReadsBack()
    {
        var read = DeviceCapabilities.Read(DeviceCapabilities.Write(new DeviceCapabilities { Channels = 1, Categories = 1 }));

        Assert.True(read!.HasChannels);
        Assert.True(read.HasCategories);
    }

    /// <summary>
    /// A registration keeps what the device said it can show.
    /// </summary>
    [Fact]
    public void ARegistrationKeepsWhatTheDeviceCanShow()
    {
        var device = Guid.NewGuid();
        var user = Guid.NewGuid();
        _db.AddDeviceToken(new DeviceToken
        {
            DeviceId = device,
            UserId = user,
            Token = "ExponentPushToken[a]",
            Capabilities = new DeviceCapabilities { Channels = 1, Categories = 1 }
        });

        var stored = _db.GetUserDeviceTokens(user).Single();

        Assert.True(stored.Capabilities!.HasChannels);
        Assert.True(stored.Capabilities.HasCategories);
    }

    /// <summary>
    /// Two devices of one person, only one of which has the channels, are written for apart.
    /// </summary>
    [Fact]
    public void DevicesThatShowDifferentThingsAreWrittenForApart()
    {
        var withChannels = new DeviceToken { Token = "a", Capabilities = new DeviceCapabilities { Channels = 1 } };
        var without = new DeviceToken { Token = "b" };

        var audiences = NotificationHelper.ByAudience([withChannels, without]);

        Assert.Equal(2, audiences.Count);
        Assert.Contains(audiences, group => group.Audience.Channels && group.Tokens.SequenceEqual(["a"]));
        Assert.Contains(audiences, group => !group.Audience.Channels && group.Tokens.SequenceEqual(["b"]));
    }

    /// <summary>
    /// The devices that show buttons are written for one person at a time, since the message says
    /// whose account they act on. The others are still written for together.
    /// </summary>
    [Fact]
    public void DevicesWithButtonsAreWrittenForOnePersonAtATime()
    {
        var (alice, bob) = (Guid.NewGuid(), Guid.NewGuid());
        DeviceToken Device(string token, Guid person, int categories) =>
            new() { Token = token, UserId = person, Capabilities = new DeviceCapabilities { Categories = categories } };

        var audiences = NotificationHelper.ByAudience(
            [Device("a", alice, 1), Device("a2", alice, 1), Device("b", bob, 1), Device("c", alice, 0), Device("d", bob, 0)]);

        Assert.Equal(3, audiences.Count);
        Assert.Equal(["a", "a2"], audiences.Single(group => group.Audience.UserId == alice).Tokens);
        Assert.Equal(["b"], audiences.Single(group => group.Audience.UserId == bob).Tokens);
        Assert.Equal(["c", "d"], audiences.Single(group => group.Audience.UserId == Guid.Empty).Tokens);
    }

    /// <summary>
    /// What an administrator posts has no buttons and says nothing about anybody, so it stays one
    /// message for every device. The same text relayed for an event is written per person.
    /// </summary>
    /// <param name="eventKey">The event it is relayed for, if any.</param>
    /// <param name="messages">The devices of each message.</param>
    [Theory]
    [InlineData(null, new[] { "a,b,c" })]
    [InlineData(NotificationEvents.SeerrRequests, new[] { "a", "b", "c" })]
    public void WhatAnAdministratorPostsStaysOneMessage(string? eventKey, string[] messages)
    {
        DeviceToken Device(string token, int categories) =>
            new() { Token = token, UserId = Guid.NewGuid(), Capabilities = new DeviceCapabilities { Categories = categories } };

        var posted = NotificationHelper.PostedTo(
            [Device("a", 1), Device("b", 1), Device("c", 0)],
            new Notification { Title = "Maintenance tonight", EventKey = eventKey },
            "server");

        Assert.Equal(messages, posted.Select(message => string.Join(',', message.To)));
        Assert.Equal(eventKey is not null, posted[0].Data is not null);
    }
}
