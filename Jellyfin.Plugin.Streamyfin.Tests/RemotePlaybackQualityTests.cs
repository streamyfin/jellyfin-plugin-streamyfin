using System.Text.Json;
using Jellyfin.Plugin.Streamyfin.Configuration;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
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
    [InlineData("40 Mb/s")]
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

    /// <summary>
    /// A number that names no quality is refused on save, as a key the app does not offer is.
    /// </summary>
    /// <remarks>
    /// The Yaml reader takes any number for an enum, and the validation of numbers only reads a
    /// setting's own value, not one inside its block: 3000000 was stored, served as a number,
    /// and the app, which reads a key, cast at Auto with no word to the administrator.
    /// </remarks>
    [Fact]
    public void ANumberThatNamesNoQualityIsRefusedOnSave()
    {
        var problem = SettingsValidation.Check(Read("3000000").settings);

        Assert.NotNull(problem);
        Assert.Contains("Chromecast quality", problem);
        Assert.Contains("3000000", problem);
        Assert.Contains("(Auto, Max, 120 Mb/s, 80 Mb/s, 40 Mb/s, 20 Mb/s, 8 Mb/s, 4 Mb/s, 2 Mb/s, 1 Mb/s, 500 Kb/s, 250 Kb/s)", problem);
        Assert.Null(SettingsValidation.Check(Read("\"4 Mb/s\"").settings));
    }

    /// <summary>
    /// A bare number is never read as another quality than the one it says: 4 was the fifth of
    /// the list, 2 Mb/s, and 1 was Max, no cap at all. A bitrate is the quality it is.
    /// </summary>
    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("4")]
    [InlineData("7")]
    public void ASmallNumberIsNotAPlaceInTheList(string number)
    {
        var problem = SettingsValidation.Check(Read(number).settings);

        Assert.NotNull(problem);
        Assert.Contains($"this is {number}.", problem);
        Assert.Null(SettingsValidation.Check(Read("4000000").settings));
        Assert.Equal(RemoteQuality._4MB, Read("4000000").settings?.remotePlaybackQuality?.value.byKind.cast);
    }
}
