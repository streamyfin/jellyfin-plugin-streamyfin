using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Jellyfin.Data.Queries;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
using MediaBrowser.Controller.Devices;

namespace Jellyfin.Plugin.Streamyfin.Api;

/// <summary>
/// How many devices ran each version of the app lately, for each account.
/// </summary>
/// <remarks>
/// Counts only: no device is named, and nothing says when one was seen. They are kept apart by
/// account because the Targeting tab adds up the members of a group while they are being ticked.
/// </remarks>
/// <param name="Days">How far back a device counts.</param>
/// <param name="Latest">The last version of the app this plugin knows was released.</param>
/// <param name="Users">For each account with a device, how many run each version.</param>
public sealed partial record AppDeviceVersions(
    [property: JsonPropertyName("days")] int Days,
    [property: JsonPropertyName("latest")] string Latest,
    [property: JsonPropertyName("users")] IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Users)
{
    private const string Client = "Streamyfin";

    /// <summary>
    /// Counts the devices the server knows.
    /// </summary>
    /// <param name="devices">The server's devices.</param>
    /// <param name="time">The clock.</param>
    /// <param name="days">How far back a device counts, from 1 to 365 days.</param>
    /// <returns>The counts, or <c>null</c> when the days are out of bounds.</returns>
    internal static AppDeviceVersions? Read(IDeviceManager devices, TimeProvider time, int days)
    {
        if (days is < 1 or > 365)
        {
            return null;
        }

        var since = time.GetUtcNow().UtcDateTime.AddDays(-days);

        // A device can have several rows, for one account or several. The last one used is what it
        // runs, for everybody who uses it.
        var users = devices.GetDevices(new DeviceQuery()).Items
            .Where(device => string.Equals(device.AppName, Client, StringComparison.Ordinal) && device.DateLastActivity >= since)
            .GroupBy(device => device.DeviceId)
            .Select(rows => (Version: rows.MaxBy(device => device.DateLastActivity)!.AppVersion, Users: rows.Select(device => device.UserId).Distinct()))
            .Where(device => ReadableVersion().IsMatch(device.Version))
            .SelectMany(device => device.Users, (device, user) => (user, device.Version))
            .GroupBy(device => device.user)
            .ToDictionary(
                user => user.Key.ToString("N", CultureInfo.InvariantCulture),
                IReadOnlyDictionary<string, int> (user) => user.CountBy(device => device.Version).ToDictionary());

        return new AppDeviceVersions(days, AppVersions.Latest, users);
    }

    // What a client sends is its own, so only numbers go on to the page.
    [GeneratedRegex(@"\A[0-9]{1,5}(\.[0-9]{1,5}){2}\z")]
    private static partial Regex ReadableVersion();
}
