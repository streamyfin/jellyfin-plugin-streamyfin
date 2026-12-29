using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Jellyfin.Data.Queries;
using Jellyfin.Database.Implementations.Entities.Security;
using Jellyfin.Plugin.Streamyfin.Api;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// How many devices run each version of the app, which the pages set beside the settings a
/// version does not read.
/// </summary>
public class AppDeviceVersionsTests
{
    private static readonly Guid Alex = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Sam = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly TestClock Clock = new();

    private static Device Seen(Guid user, string device, string version, double daysAgo = 1, string client = "Streamyfin") =>
        new(user, client, version, "Living room", device) { DateLastActivity = Clock.GetUtcNow().UtcDateTime.AddDays(-daysAgo) };

    // "user: version × count" for each, which is all the answer says of them.
    private static string Counted(int days, params Device[] devices) =>
        string.Join(", ", AppDeviceVersions.Read(Server(devices), Clock, days)!.Users
            .SelectMany(user => user.Value.Select(one => $"{(user.Key == Alex.ToString("N") ? "alex" : "sam")}: {one.Key} × {one.Value}"))
            .Order(StringComparer.Ordinal));

    private static IDeviceManager Server(params Device[] devices)
    {
        var server = DispatchProxy.Create<IDeviceManager, Devices>();
        ((Devices)(object)server).All = devices;
        return server;
    }

    [Fact]
    public void EachPersonsDevicesAreCountedByVersion() =>
        Assert.Equal(
            "alex: 0.55.2 × 2, alex: 0.56.0 × 1, sam: 0.55.2 × 1",
            Counted(30, Seen(Alex, "a", "0.55.2"), Seen(Alex, "b", "0.55.2"), Seen(Alex, "c", "0.56.0"), Seen(Sam, "d", "0.55.2")));

    [Fact]
    public void AnotherClientIsNotCounted() =>
        Assert.Empty(Counted(30, Seen(Alex, "a", "1.0", client: "Streamyfin E2E bench"), Seen(Alex, "b", "12.0.0", client: "Jellyfin Web")));

    /// <summary>A device counts until the last day asked for, that day included.</summary>
    [Fact]
    public void ADeviceNotSeenLatelyIsNotCounted()
    {
        Device[] devices = [Seen(Alex, "a", "0.55.0", 6.9), Seen(Alex, "b", "0.55.1", 30), Seen(Alex, "c", "0.55.2", 30.1)];

        Assert.Equal("alex: 0.55.0 × 1", Counted(7, devices));
        Assert.Equal("alex: 0.55.0 × 1, alex: 0.55.1 × 1", Counted(30, devices));
        Assert.Contains("0.55.2 × 1", Counted(365, devices), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(366)]
    [InlineData(int.MaxValue)]
    public void ANumberOfDaysOutOfBoundsIsRefused(int days) => Assert.Null(AppDeviceVersions.Read(Server(), Clock, days));

    /// <summary>Signing in again can leave two rows for one device and one account.</summary>
    [Fact]
    public void ADeviceAPersonHasTwiceCountsOnceAsItWasLast() =>
        Assert.Equal("alex: 0.56.0 × 1", Counted(30, Seen(Alex, "a", "0.55.2", 3), Seen(Alex, "a", "0.56.0", 1), Seen(Alex, "a", "0.54.1", 9)));

    [Fact]
    public void ADeviceTwoPeopleShareCountsForEach() =>
        Assert.Equal("alex: 0.55.2 × 1, sam: 0.55.2 × 1", Counted(30, Seen(Alex, "a", "0.55.2"), Seen(Sam, "a", "0.55.2")));

    /// <summary>An update is the device's, whoever signed in after it.</summary>
    [Fact]
    public void ASharedDeviceCountsAsItWasLastForWhoeverUsesIt() =>
        Assert.Equal("alex: 0.56.0 × 1, sam: 0.56.0 × 1", Counted(30, Seen(Alex, "a", "0.55.2", 20), Seen(Sam, "a", "0.56.0", 1)));

    /// <summary>The app writes x.y.z, and whatever else a client sends goes no further than here.</summary>
    /// <param name="version">What the client sent.</param>
    [Theory]
    [InlineData("")]
    [InlineData("1.0")]
    [InlineData("0.56.0-beta")]
    [InlineData("0.56.0\n")]
    [InlineData("<b>0.56.0</b>")]
    [InlineData("٠.٥٦.٠")]
    [InlineData("0.56.99999999999999999999")]
    public void AVersionThatCannotBeReadIsNotCounted(string version) => Assert.Empty(Counted(30, Seen(Alex, "a", version)));

    /// <summary>Counts, and the accounts they are for. Nothing says which device, nor when.</summary>
    [Fact]
    public void TheAnswerNamesNoDevice()
    {
        var json = JsonSerializer.Serialize(AppDeviceVersions.Read(Server(Seen(Alex, "device-id", "0.54.1")), Clock, 30));

        Assert.Equal(
            """{"days":30,"latest":"LATEST","users":{"11111111111111111111111111111111":{"0.54.1":1}}}""",
            json.Replace($"\"{AppVersions.Latest}\"", "\"LATEST\"", StringComparison.Ordinal));
    }

    [Fact]
    public void AServerNoAppSignedInToAnswersNobody() => Assert.Empty(AppDeviceVersions.Read(Server(), Clock, 30)!.Users);

    [Fact]
    public void OnlyAnAdministratorReadsIt()
    {
        var route = Assert.Single(typeof(StreamyfinController).GetMethods(), method =>
            method.GetCustomAttributes<HttpGetAttribute>().Any(get => get.Template == "v1/devices/versions"));

        Assert.Equal(Policies.RequiresElevation, route.GetCustomAttribute<AuthorizeAttribute>()?.Policy);
    }

    /// <summary>A server that has these devices.</summary>
    public class Devices : DispatchProxy
    {
        /// <summary>Gets or sets them.</summary>
        public Device[] All { get; set; } = [];

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(IDeviceManager.GetDevices) && args is [DeviceQuery]
                ? new QueryResult<Device>(All)
                : throw new NotSupportedException(targetMethod?.Name);
    }
}
