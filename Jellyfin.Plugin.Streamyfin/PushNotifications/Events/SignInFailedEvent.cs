using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Extensions;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Events.Authentication;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events;

/// <summary>
/// Tells the administrators when the server refuses a sign in.
/// </summary>
/// <remarks>
/// Jellyfin publishes this for a password that does not match, and locks an account out after a
/// few, which is an event of its own here. For a name it does not know it publishes nothing, and
/// <see cref="UnknownNameFilter"/> calls this instead. The notification carries the name that was
/// tried and the address it came from, so it goes to administrators only, as the rest of these do.
/// </remarks>
public class SignInFailedEvent(
    ILoggerFactory loggerFactory,
    LocalizationHelper localization,
    IServerApplicationHost applicationHost,
    NotificationHelper notificationHelper
) : BaseEvent(loggerFactory, localization, applicationHost, notificationHelper), IEventConsumer<AuthenticationRequestEventArgs>
{
    /// <inheritdoc />
    public Task OnEvent(AuthenticationRequestEventArgs? eventArgs)
    {
        if (eventArgs is null)
        {
            return Task.CompletedTask;
        }

        if (Config?.notifications?.SignInFailed is not { Enabled: true })
        {
            _logger.LogInformation("A sign in was refused, and notifications about that are off");
            return Task.CompletedTask;
        }

        CleanupOldEntriesNowAndThen();

        // Per address rather than per name: a machine working through a list of names is
        // one thing happening, and telling an administrator fifty times says no more than
        // telling them once.
        var key = string.IsNullOrWhiteSpace(eventArgs.RemoteEndPoint)
            ? $"sign-in-failed:{eventArgs.Username}"
            : $"sign-in-failed:{NetworkOf(eventArgs.RemoteEndPoint)}";

        if (HasRecentlyProcessed(key))
        {
            return Task.CompletedTask;
        }

        _logger.LogInformation("A sign in was refused, telling the administrators");

        SendDetached(
            _notificationHelper.SendForEvent(
                "signInFailed",
                Config?.notifications?.SignInFailed,
                byDefault: user => user.IsAdministrator(),
                andAlso: null,
                write: audience => [AdminEvents.SignInFailed(_localization, eventArgs.Username, eventArgs.RemoteEndPoint, audience.Culture)]),
            "sign in failed");

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override TimeSpan GetRecentEventThreshold() => WaitIn(Config?.notifications);

    /// <summary>
    /// Where a sign in came from, as one place: an IPv6 address by its /64, which is what one
    /// connection is given and can pick any address of.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>The address, or the network of an IPv6 one.</returns>
    internal static string NetworkOf(string address) =>
        IPAddress.TryParse(address, out var ip) && ip is { AddressFamily: AddressFamily.InterNetworkV6, IsIPv4MappedToIPv6: false }
            ? Convert.ToHexString(ip.GetAddressBytes().AsSpan(0, 8))
            : address;

    internal static TimeSpan WaitIn(Notifications? notifications) =>
        WaitFor(notifications?.SignInFailed, "signInFailed");
}
