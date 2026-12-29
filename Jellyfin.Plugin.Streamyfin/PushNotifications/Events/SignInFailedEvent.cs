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
    NotificationHelper notificationHelper,
    TimeProvider? time = null
) : BaseEvent(loggerFactory, localization, applicationHost, notificationHelper, time), IEventConsumer<AuthenticationRequestEventArgs>
{
    /// <inheritdoc />
    public Task OnEvent(AuthenticationRequestEventArgs? eventArgs) =>
        eventArgs is null ? Task.CompletedTask : Tell(eventArgs.Username, eventArgs.RemoteEndPoint, known: true);

    /// <summary>
    /// Tells about a sign in refused for a name, or about one from an address, unless somebody
    /// was told lately.
    /// </summary>
    /// <param name="name">The name to give, or <c>null</c> for the address only.</param>
    /// <param name="address">Where it came from.</param>
    /// <param name="known">Whether an account has that name.</param>
    /// <returns>A task that is done once the message is on its way.</returns>
    internal Task Tell(string? name, string? address, bool known)
    {
        var key = KeyOf(name, address, known);

        // First, as a machine trying passwords gets here at every one, and the next line reads the targeting.
        if (IsWaiting(key))
        {
            return Task.CompletedTask;
        }

        if (!_notificationHelper.Wants("signInFailed", Config?.notifications?.SignInFailed))
        {
            _logger.LogInformation("A sign in was refused, and notifications about that are off");
            return Task.CompletedTask;
        }

        CleanupOldEntriesNowAndThen();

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
                write: audience => [AdminEvents.SignInFailed(_localization, name, address, audience.Culture)]),
            "sign in failed");

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override TimeSpan GetRecentEventThreshold() => WaitIn(Config?.notifications);

    /// <summary>
    /// What waits as one. Per address rather than per name: a machine working through a list of
    /// names is one thing happening, and telling an administrator fifty times says no more than
    /// telling them once. A name no account has waits apart, or making one up would hide the
    /// wrong passwords tried on a real account right after.
    /// </summary>
    /// <param name="name">The name tried.</param>
    /// <param name="address">Where it came from.</param>
    /// <param name="known">Whether an account has that name.</param>
    /// <returns>The key of the wait.</returns>
    internal static string KeyOf(string? name, string? address, bool known) =>
        $"{(known ? "sign-in-failed" : "sign-in-unknown")}:{(string.IsNullOrWhiteSpace(address) ? name : NetworkOf(address))}";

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
