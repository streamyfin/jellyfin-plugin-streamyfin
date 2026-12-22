using System;
using System.Collections.Generic;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.Streamyfin.Db;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// Which accounts may only be told about a title once its metadata came: what they may open
/// depends on its rating and its tags (#296).
/// </summary>
public class ParentalControlTests
{
    private static User Account(string name = "alex") => new(name, "Default", "Default") { Id = Guid.NewGuid() };

    private static User Kid()
    {
        var kid = Account("kid");
        kid.MaxParentalRatingScore = 13;
        return kid;
    }

    private static DeviceToken Device(Guid user, string token) => new() { DeviceId = Guid.NewGuid(), UserId = user, Token = token };

    /// <summary>An account nothing limits is told with everyone.</summary>
    [Fact]
    public void AnAccountWithoutLimitsHasNoParentalControl() =>
        Assert.False(NotificationHelper.HasParentalControl(Account()));

    /// <summary>A maximum rating is parental control, the lowest one included.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void AMaximumRatingIsParentalControl(int score)
    {
        var account = Account();
        account.MaxParentalRatingScore = score;

        Assert.True(NotificationHelper.HasParentalControl(account));
    }

    /// <summary>
    /// Blocked tags, allowed tags and blocked unrated items are parental control too: each makes
    /// what the account may open depend on the metadata. One left empty is not.
    /// </summary>
    [Theory]
    [InlineData(PreferenceKind.BlockedTags)]
    [InlineData(PreferenceKind.AllowedTags)]
    [InlineData(PreferenceKind.BlockUnratedItems)]
    public void TagsAndBlockedUnratedItemsAreParentalControl(PreferenceKind kind)
    {
        var account = Account();
        account.SetPreference(kind, new[] { "Movie" });

        Assert.True(NotificationHelper.HasParentalControl(account));

        account.SetPreference(kind, Array.Empty<string>());

        Assert.False(NotificationHelper.HasParentalControl(account));
    }

    /// <summary>A send to everyone goes to who the message goes to, parental control or not.</summary>
    [Fact]
    public void EveryoneIsWhoTheMessageGoesTo()
    {
        var everyone = NotificationHelper.Only(Recipients.Everyone, _ => true);

        Assert.True(everyone(Account()));
        Assert.True(everyone(Kid()));
    }

    /// <summary>
    /// The two halves of a message tell each account once: the first one leaves out the accounts
    /// with parental control, the second one tells only them.
    /// </summary>
    [Fact]
    public void TheTwoHalvesTellEachAccountOnce()
    {
        var first = NotificationHelper.Only(Recipients.WithoutParentalControl, _ => true);
        var second = NotificationHelper.Only(Recipients.WithParentalControl, _ => true);

        Assert.True(first(Account()));
        Assert.False(second(Account()));
        Assert.False(first(Kid()));
        Assert.True(second(Kid()));
    }

    /// <summary>Narrowing a send never adds anybody the message does not go to.</summary>
    [Fact]
    public void NarrowingNeverAddsAnybody()
    {
        foreach (var recipients in Enum.GetValues<Recipients>())
        {
            var nobody = NotificationHelper.Only(recipients, _ => false);

            Assert.False(nobody(Account()));
            Assert.False(nobody(Kid()));
        }
    }

    /// <summary>An account with parental control counts once, whatever its devices.</summary>
    [Fact]
    public void AnAccountWithParentalControlCountsOnceWhateverItsDevices()
    {
        var kid = Kid();
        var adult = Account();
        var accounts = new Dictionary<Guid, User> { [kid.Id] = kid, [adult.Id] = adult };
        DeviceToken[] devices = [Device(kid.Id, "phone"), Device(kid.Id, "tablet"), Device(adult.Id, "tv")];

        Assert.Equal(1, NotificationHelper.WithParentalControl(devices, id => accounts.GetValueOrDefault(id)));
    }

    /// <summary>A disabled account, a deleted one and a device of nobody are not counted.</summary>
    [Fact]
    public void AnAccountThatCannotBeToldIsNotCounted()
    {
        var disabled = Kid();
        disabled.Permissions.Add(new Permission(PermissionKind.IsDisabled, true));
        var accounts = new Dictionary<Guid, User> { [disabled.Id] = disabled };
        DeviceToken[] devices = [Device(disabled.Id, "phone"), Device(Guid.NewGuid(), "gone"), Device(Guid.Empty, "nobody")];

        Assert.Equal(0, NotificationHelper.WithParentalControl(devices, id => accounts.GetValueOrDefault(id)));
    }
}
