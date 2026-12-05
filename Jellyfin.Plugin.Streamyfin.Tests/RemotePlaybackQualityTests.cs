using System.Text.Json;
using Jellyfin.Plugin.Streamyfin.Configuration;
using Xunit;
using YamlDotNet.Core;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// The quality a cast plays at, which an administrator locks and the app applies only then.
/// </summary>
public class RemotePlaybackQualityTests
{
    private static Config Read(string quality) =>
        new SerializationHelper().Deserialize<Config>(
            $"""
             settings:
               remotePlaybackQuality:
                 locked: true
                 value:
                   byKind:
                     cast: {quality}
             """);

    /// <summary>
    /// A locked quality reaches the app as the key its pickers store, for every one they offer.
    /// </summary>
    /// <remarks>
    /// The app looks the key up in its PLAYBACK_BITRATES and drops one that is not a string,
    /// so a member written under its C# name would quietly cast at Auto.
    /// </remarks>
    [Theory]
    [InlineData("Auto")]
    [InlineData("Max")]
    [InlineData("8 Mb/s")]
    [InlineData("4 Mb/s")]
    [InlineData("2 Mb/s")]
    [InlineData("1 Mb/s")]
    [InlineData("500 Kb/s")]
    [InlineData("250 Kb/s")]
    public void ALockedQualityReachesTheAppAsItsKey(string quality)
    {
        var json = new SerializationHelper().SerializeForApp(Read($"\"{quality}\""));

        using var document = JsonDocument.Parse(json);
        var served = document.RootElement.GetProperty("settings").GetProperty("remotePlaybackQuality");

        Assert.True(served.GetProperty("locked").GetBoolean());
        Assert.Equal(quality, served.GetProperty("value").GetProperty("byKind").GetProperty("cast").GetString());
    }

    /// <summary>
    /// A quality the app does not offer is refused on save rather than stored and cast at Auto.
    /// </summary>
    [Fact]
    public void AQualityTheAppDoesNotOfferIsRefused()
    {
        var refused = Assert.ThrowsAny<YamlException>(() => Read("\"3 Mb/s\""));

        // At the value's line, the sixth, and not at the key's: the plugin knows the key.
        Assert.Equal(6, refused.Start.Line);
    }
}
