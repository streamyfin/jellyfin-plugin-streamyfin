using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Plugin.Streamyfin.Db;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// Behaviour of the plugin database over EF Core.
/// </summary>
/// <remarks>
/// Each test gets its own directory, since xunit builds a fresh instance per test.
/// That is what removed the purge before and after every test the hand written
/// store needed, along with the ordering it implied.
/// </remarks>
public class DatabaseTests : IDisposable
{
    private readonly string _directory;
    private readonly PluginDatabase _db;

    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseTests"/> class.
    /// </summary>
    public DatabaseTests()
    {
        _directory = TestDirectory.Create();
        _db = new PluginDatabase(_directory);
    }

    /// <summary>
    /// Registering a device that already has a token replaces it rather than
    /// leaving two rows for the same device.
    /// </summary>
    [Fact]
    public void RegisteringTheSameDeviceReplacesItsToken()
    {
        var deviceId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        _db.AddDeviceToken(new DeviceToken { DeviceId = deviceId, Token = "first", UserId = userId });
        var second = _db.AddDeviceToken(new DeviceToken { DeviceId = deviceId, Token = "second", UserId = userId });

        var stored = _db.GetDeviceTokenForDeviceId(deviceId);

        Assert.NotNull(stored);
        Assert.Equal("second", stored.Token);
        Assert.Equal(userId, stored.UserId);
        Assert.Equal(second.Timestamp, stored.Timestamp);
        Assert.Equal(1, _db.TotalDevicesCount());
    }

    /// <summary>
    /// The store holds a token to the same bound as the route, so a caller other than the
    /// route cannot store one longer than any push token whole (#242).
    /// </summary>
    [Fact]
    public void TheStoreRefusesATokenLongerThanAnyPushToken()
    {
        var userId = Guid.NewGuid();

        Assert.Throws<ArgumentOutOfRangeException>(() => _db.AddDeviceToken(
            new DeviceToken { DeviceId = Guid.NewGuid(), Token = new string('x', DeviceToken.LongestToken + 1), UserId = userId }));
        _db.AddDeviceToken(new DeviceToken { DeviceId = Guid.NewGuid(), Token = new string('x', DeviceToken.LongestToken), UserId = userId });

        Assert.Single(_db.GetUserDeviceTokens(userId));
    }

    /// <summary>
    /// The store keeps a device's language and server address the way the route does, so a
    /// caller other than the route cannot store either at any length, or spelled two ways.
    /// </summary>
    [Fact]
    public void TheStoreKeepsALanguageAndAnAddressAsTheRouteDoes()
    {
        var userId = Guid.NewGuid();
        _db.AddDeviceToken(new DeviceToken
        {
            DeviceId = Guid.NewGuid(), Token = "ExponentPushToken[long]", UserId = userId,
            Language = new string('b', 100_000), ServerUrl = "https://" + new string('a', 100_000),
        });
        _db.AddDeviceToken(new DeviceToken
        {
            DeviceId = Guid.NewGuid(), Token = "ExponentPushToken[plain]", UserId = userId,
            Language = "fr-fr", ServerUrl = " https://jellyfin.example/ ",
        });

        var stored = _db.GetUserDeviceTokens(userId).OrderBy(token => token.Token, StringComparer.Ordinal).ToList();

        Assert.Equal([(null, null), ("fr-FR", "https://jellyfin.example")], stored.Select(token => (token.Language, token.ServerUrl)));
    }

    /// <summary>
    /// Two registrations of the same device at the same time both succeed and leave
    /// one row.
    /// </summary>
    /// <remarks>
    /// The app posts its push token twice on sign in. With a lookup followed by an
    /// insert, the second post found nothing, inserted, and failed on the primary key
    /// with a 500 while the first was still saving. Seen on the beta on 2026-09-11.
    /// The write is one statement now, so there is no window between the two.
    /// </remarks>
    [Fact]
    public void TwoRegistrationsOfTheSameDeviceAtOnceBothSucceed()
    {
        var deviceId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        for (var round = 0; round < 30; round++)
        {
            // Each round starts with no row, or only the first one could ever race: a
            // lookup followed by an insert takes the update path once the row exists.
            _db.RemoveDeviceToken(deviceId);
            System.Threading.Tasks.Parallel.Invoke(
                () => _db.AddDeviceToken(new DeviceToken { DeviceId = deviceId, Token = "left", UserId = userId }),
                () => _db.AddDeviceToken(new DeviceToken { DeviceId = deviceId, Token = "right", UserId = userId }));
        }

        var stored = _db.GetDeviceTokenForDeviceId(deviceId);

        Assert.NotNull(stored);
        Assert.Contains(stored.Token, new[] { "left", "right" });
        Assert.Equal(1, _db.TotalDevicesCount());
    }

    /// <summary>
    /// Two removals of the same device at once both succeed. The app signs out through
    /// an effect that can run twice, as its registration did.
    /// </summary>
    [Fact]
    public void TwoRemovalsOfTheSameDeviceAtOnceBothSucceed()
    {
        var deviceId = Guid.NewGuid();

        for (var round = 0; round < 30; round++)
        {
            _db.AddDeviceToken(new DeviceToken { DeviceId = deviceId, Token = "token", UserId = Guid.NewGuid() });

            System.Threading.Tasks.Parallel.Invoke(
                () => _db.RemoveDeviceToken(deviceId),
                () => _db.RemoveDeviceToken(deviceId));

            Assert.Null(_db.GetDeviceTokenForDeviceId(deviceId));
        }
    }

    /// <summary>
    /// A token registered by a second device leaves the first one behind.
    /// </summary>
    /// <remarks>
    /// Expo keeps the token of an iOS installation through an uninstall and a reinstall,
    /// while the app starts over with a new device id. The account signed in before the
    /// reinstall kept its row, and Expo never reports that token as gone, so that
    /// account's notifications reached whoever signed in after it.
    /// </remarks>
    [Fact]
    public void ATokenBelongsToTheDeviceThatRegisteredItLast()
    {
        var before = Guid.NewGuid();
        var after = Guid.NewGuid();
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();

        _db.AddDeviceToken(new DeviceToken { DeviceId = before, Token = "reinstalled", UserId = alice });
        _db.AddDeviceToken(new DeviceToken { DeviceId = after, Token = "reinstalled", UserId = bob });

        var stored = Assert.Single(_db.GetAllDeviceTokens());
        Assert.Equal(after, stored.DeviceId);
        Assert.Equal(bob, stored.UserId);
    }

    /// <summary>
    /// The account signed in before a reinstall is not told anything through the device
    /// someone else signed in to after it.
    /// </summary>
    [Fact]
    public void AReinstalledDeviceIsNotToldWhatTheAccountBeforeCouldOpen()
    {
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();

        _db.AddDeviceToken(new DeviceToken { DeviceId = Guid.NewGuid(), Token = "reinstalled", UserId = alice });
        _db.AddDeviceToken(new DeviceToken { DeviceId = Guid.NewGuid(), Token = "reinstalled", UserId = bob });

        Assert.Empty(NotificationHelper.RecipientsWho(_db.GetAllDeviceTokens(), user => user == alice));
    }

    /// <summary>
    /// Two devices registering the same token at the same time leave one row between them.
    /// </summary>
    /// <remarks>
    /// Removing the other rows and writing this one are a single transaction. As two
    /// statements on their own, both registrations could remove nothing and then both
    /// write, which leaves the token with two owners again.
    /// </remarks>
    [Fact]
    public void TwoDevicesRegisteringOneTokenAtOnceLeaveOneRow()
    {
        for (var round = 0; round < 30; round++)
        {
            System.Threading.Tasks.Parallel.Invoke(
                () => _db.AddDeviceToken(new DeviceToken { DeviceId = Guid.NewGuid(), Token = "shared", UserId = Guid.NewGuid() }),
                () => _db.AddDeviceToken(new DeviceToken { DeviceId = Guid.NewGuid(), Token = "shared", UserId = Guid.NewGuid() }));

            Assert.Single(_db.GetAllDeviceTokens());
        }
    }

    /// <summary>
    /// A token stored on several rows before this version keeps only the newest one once
    /// the database is opened, and a token on one row is left as it is.
    /// </summary>
    [Fact]
    public void OpeningKeepsOnlyTheNewestRowOfAToken()
    {
        var older = Guid.NewGuid();
        var newer = Guid.NewGuid();
        var alone = Guid.NewGuid();
        Store(
            new DeviceToken { DeviceId = older, Token = "reinstalled", UserId = Guid.NewGuid(), Timestamp = 100 },
            new DeviceToken { DeviceId = newer, Token = "reinstalled", UserId = Guid.NewGuid(), Timestamp = 200 },
            new DeviceToken { DeviceId = alone, Token = "untouched", UserId = Guid.NewGuid(), Timestamp = 50 });

        var reopened = new PluginDatabase(_directory);

        Assert.Equal(
            new[] { alone, newer }.Order(),
            reopened.GetAllDeviceTokens().Select(t => t.DeviceId).Order());
    }

    /// <summary>
    /// Two rows of a token stamped at the same moment still leave exactly one.
    /// </summary>
    [Fact]
    public void OpeningKeepsOneRowOfATokenStampedTwiceAtOnce()
    {
        Store(
            new DeviceToken { DeviceId = Guid.NewGuid(), Token = "tied", UserId = Guid.NewGuid(), Timestamp = 300 },
            new DeviceToken { DeviceId = Guid.NewGuid(), Token = "tied", UserId = Guid.NewGuid(), Timestamp = 300 });

        var reopened = new PluginDatabase(_directory);

        Assert.Single(reopened.GetAllDeviceTokens());
    }

    /// <summary>
    /// An account keeps its most recent devices: one more takes the place of the one registered
    /// longest ago, and no other account loses any (#242).
    /// </summary>
    [Fact]
    public void ADevicePastTheBoundReplacesTheOldestOfItsAccount()
    {
        var clock = new TestClock();
        var db = new PluginDatabase(_directory, time: clock);
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();
        var bobs = Register(db, clock, bob);
        var devices = Enumerable.Range(0, DeviceToken.MostPerAccount).Select(_ => Register(db, clock, alice)).ToList();

        Assert.Equal(devices.Order(), DevicesOf(db, alice));

        // The first one registers again, so the second is the oldest now.
        Register(db, clock, alice, devices[0]);
        var added = Register(db, clock, alice);

        Assert.Equal(devices.Where(device => device != devices[1]).Append(added).Order(), DevicesOf(db, alice));
        Assert.Equal([bobs], DevicesOf(db, bob));
    }

    /// <summary>
    /// Devices stamped in the future, by a server clock that ran ahead and was set right since,
    /// go before those registered now, at a registration and at a start. Ranked by their date
    /// alone they kept their places, and the phones in use took each other's.
    /// </summary>
    [Fact]
    public void DevicesStampedInTheFutureGoFirst()
    {
        var clock = new TestClock();
        var user = Guid.NewGuid();
        var later = clock.GetUtcNow().AddDays(1).ToFileTime();
        Store(Enumerable.Range(0, DeviceToken.MostPerAccount).Select(i => Row(user, later + i)).ToArray());

        var db = new PluginDatabase(_directory, time: clock);
        var phones = new[] { Register(db, clock, user), Register(db, clock, user) };

        Assert.Equal(DeviceToken.MostPerAccount, DevicesOf(db, user).Count);
        Assert.Subset(DevicesOf(db, user).ToHashSet(), phones.ToHashSet());

        Store(Row(user, later + 100), Row(user, later + 101));
        var reopened = new PluginDatabase(_directory, time: clock);

        Assert.Equal(DeviceToken.MostPerAccount, DevicesOf(reopened, user).Count);
        Assert.Subset(DevicesOf(reopened, user).ToHashSet(), phones.ToHashSet());
    }

    /// <summary>
    /// The device being registered stays, also when its account is full of devices stamped at
    /// the same instant and its id ranks last among them.
    /// </summary>
    [Fact]
    public void TheDeviceBeingRegisteredStaysWhenAllShareItsInstant()
    {
        var db = new PluginDatabase(_directory, time: new TestClock());
        var user = Guid.NewGuid();

        for (var id = DeviceToken.MostPerAccount; id >= 0; id--)
        {
            var device = new Guid(id, 0, 0, new byte[8]);
            db.AddDeviceToken(new DeviceToken { DeviceId = device, Token = device.ToString(), UserId = user });

            Assert.Contains(device, DevicesOf(db, user));
        }

        Assert.Equal(DeviceToken.MostPerAccount, DevicesOf(db, user).Count);
    }

    /// <summary>
    /// A device that signs in to a full account takes a place there and frees its own in the
    /// account it leaves.
    /// </summary>
    [Fact]
    public void ADeviceThatChangesAccountCountsForTheNewOne()
    {
        var clock = new TestClock();
        var db = new PluginDatabase(_directory, time: clock);
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();
        var devices = Enumerable.Range(0, DeviceToken.MostPerAccount).Select(_ => Register(db, clock, alice)).ToList();
        var moving = Register(db, clock, bob);

        Register(db, clock, alice, moving);

        Assert.Equal(devices.Skip(1).Append(moving).Order(), DevicesOf(db, alice));
        Assert.Empty(DevicesOf(db, bob));
    }

    /// <summary>
    /// An account an earlier build left with more devices than the bound keeps the most recent
    /// ones once the database is opened, ties included, and the others keep all of theirs.
    /// </summary>
    [Fact]
    public void OpeningKeepsTheMostRecentDevicesOfAnAccount()
    {
        var many = Guid.NewGuid();
        var few = Guid.NewGuid();
        var tied = Guid.NewGuid();
        var rows = Enumerable.Range(0, DeviceToken.MostPerAccount + 3).Select(i => Row(many, 100 + i)).ToList();
        var others = new[] { Row(few, 1), Row(few, 2) };
        Store([.. rows, .. others, .. Enumerable.Range(0, DeviceToken.MostPerAccount + 2).Select(_ => Row(tied, 300))]);

        var reopened = new PluginDatabase(_directory);

        Assert.Equal(rows.Skip(3).Select(t => t.DeviceId).Order(), DevicesOf(reopened, many));
        Assert.Equal(others.Select(t => t.DeviceId).Order(), DevicesOf(reopened, few));
        Assert.Equal(DeviceToken.MostPerAccount, DevicesOf(reopened, tied).Count);
    }

    private static DeviceToken Row(Guid user, long timestamp)
    {
        var device = Guid.NewGuid();
        return new DeviceToken { DeviceId = device, Token = device.ToString(), UserId = user, Timestamp = timestamp };
    }

    // One minute apart, so which device is the oldest never depends on how fast the test runs.
    private static Guid Register(PluginDatabase db, TestClock clock, Guid user, Guid? device = null)
    {
        clock.Advance(TimeSpan.FromMinutes(1));
        var id = device ?? Guid.NewGuid();
        db.AddDeviceToken(new DeviceToken { DeviceId = id, Token = id.ToString(), UserId = user });
        return id;
    }

    private static List<Guid> DevicesOf(PluginDatabase db, Guid user) =>
        db.GetUserDeviceTokens(user).Select(t => t.DeviceId).Order().ToList();

    /// <summary>
    /// A device says which language it is in and where it reaches the server, and a
    /// registration that says neither leaves it with neither.
    /// </summary>
    [Fact]
    public void ADeviceKeepsTheLanguageItRegisteredWith()
    {
        var deviceId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        _db.AddDeviceToken(new DeviceToken
        {
            DeviceId = deviceId,
            Token = "a",
            UserId = userId,
            Language = "fr-FR",
            ServerUrl = "https://jellyfin.example.com"
        });

        var stored = _db.GetDeviceTokenForDeviceId(deviceId);

        Assert.Equal("fr-FR", stored?.Language);
        Assert.Equal("https://jellyfin.example.com", stored?.ServerUrl);

        _db.AddDeviceToken(new DeviceToken { DeviceId = deviceId, Token = "a", UserId = userId });

        stored = _db.GetDeviceTokenForDeviceId(deviceId);

        Assert.Null(stored?.Language);
        Assert.Null(stored?.ServerUrl);
    }

    /// <summary>
    /// The timestamp is written by the store, not by the caller.
    /// </summary>
    [Fact]
    public void RegisteringADeviceStampsIt()
    {
        var clock = new TestClock();
        var token = new PluginDatabase(_directory, time: clock).AddDeviceToken(new DeviceToken
        {
            DeviceId = Guid.NewGuid(),
            Token = "token",
            UserId = Guid.NewGuid(),
            Timestamp = 0
        });

        Assert.Equal(clock.GetUtcNow().ToFileTime(), token.Timestamp);
    }

    /// <summary>
    /// Distinct devices are kept apart.
    /// </summary>
    [Fact]
    public void DistinctDevicesArePersistedSeparately()
    {
        for (var i = 0; i < 5; i++)
        {
            _db.AddDeviceToken(new DeviceToken
            {
                DeviceId = Guid.NewGuid(),
                Token = "token" + i.ToString(CultureInfo.InvariantCulture),
                UserId = Guid.NewGuid()
            });
        }

        Assert.Equal(5, _db.TotalDevicesCount());
        Assert.Equal(5, _db.GetAllDeviceTokens().Count);
    }

    /// <summary>
    /// Tokens can be looked up by the user they belong to.
    /// </summary>
    [Fact]
    public void TokensAreFoundByUser()
    {
        var userId = Guid.NewGuid();

        _db.AddDeviceToken(new DeviceToken { DeviceId = Guid.NewGuid(), Token = "a", UserId = userId });
        _db.AddDeviceToken(new DeviceToken { DeviceId = Guid.NewGuid(), Token = "b", UserId = userId });
        _db.AddDeviceToken(new DeviceToken { DeviceId = Guid.NewGuid(), Token = "c", UserId = Guid.NewGuid() });

        Assert.Equal(2, _db.GetUserDeviceTokens(userId).Count);
    }

    /// <summary>
    /// Removing an unknown device is not an error.
    /// </summary>
    [Fact]
    public void RemovingAnUnknownDeviceDoesNothing()
    {
        _db.AddDeviceToken(new DeviceToken { DeviceId = Guid.NewGuid(), Token = "a", UserId = Guid.NewGuid() });

        _db.RemoveDeviceToken(Guid.NewGuid());

        Assert.Equal(1, _db.TotalDevicesCount());
    }

    /// <summary>
    /// A device is removed by the account that registered it, and by nobody else. The
    /// route is authorized and took the device id from whoever asked, so any account could
    /// sign another one's device out of its notifications.
    /// </summary>
    [Fact]
    public void OnlyTheOwnerRemovesTheirDevice()
    {
        var deviceId = Guid.NewGuid();
        var alice = Guid.NewGuid();
        _db.AddDeviceToken(new DeviceToken { DeviceId = deviceId, Token = "a", UserId = alice });

        _db.RemoveDeviceToken(deviceId, Guid.NewGuid());

        Assert.NotNull(_db.GetDeviceTokenForDeviceId(deviceId));

        _db.RemoveDeviceToken(deviceId, alice);

        Assert.Null(_db.GetDeviceTokenForDeviceId(deviceId));
    }

    /// <summary>
    /// A removal that names no owner removes the device, which is what an administrator's
    /// API key asks for.
    /// </summary>
    [Fact]
    public void ARemovalNamingNoOwnerRemovesTheDevice()
    {
        var deviceId = Guid.NewGuid();
        _db.AddDeviceToken(new DeviceToken { DeviceId = deviceId, Token = "a", UserId = Guid.NewGuid() });

        _db.RemoveDeviceToken(deviceId, null);

        Assert.Equal(0, _db.TotalDevicesCount());
    }

    /// <summary>
    /// A row carrying no token is nobody's installation, so it neither takes the others
    /// with it nor is taken by them.
    /// </summary>
    [Fact]
    public void ARegistrationWithoutATokenTakesNothingWithIt()
    {
        Store(new DeviceToken { DeviceId = Guid.NewGuid(), Token = string.Empty, UserId = Guid.NewGuid(), Timestamp = 10 });

        _db.AddDeviceToken(new DeviceToken { DeviceId = Guid.NewGuid(), Token = string.Empty, UserId = Guid.NewGuid() });

        Assert.Equal(2, _db.TotalDevicesCount());
    }

    /// <summary>
    /// Rows carrying no token are left where they are when the database opens, for the
    /// same reason.
    /// </summary>
    [Fact]
    public void OpeningLeavesRowsWithoutATokenAlone()
    {
        Store(
            new DeviceToken { DeviceId = Guid.NewGuid(), Token = string.Empty, UserId = Guid.NewGuid(), Timestamp = 10 },
            new DeviceToken { DeviceId = Guid.NewGuid(), Token = string.Empty, UserId = Guid.NewGuid(), Timestamp = 20 });

        var reopened = new PluginDatabase(_directory);

        Assert.Equal(2, reopened.TotalDevicesCount());
    }

    /// <summary>
    /// Removing a known device forgets it.
    /// </summary>
    [Fact]
    public void RemovingADeviceForgetsIt()
    {
        var deviceId = Guid.NewGuid();
        _db.AddDeviceToken(new DeviceToken { DeviceId = deviceId, Token = "a", UserId = Guid.NewGuid() });

        _db.RemoveDeviceToken(deviceId);

        Assert.Null(_db.GetDeviceTokenForDeviceId(deviceId));
        Assert.Equal(0, _db.TotalDevicesCount());
    }

    /// <summary>
    /// Opening the same database twice applies migrations once and keeps the data.
    /// </summary>
    [Fact]
    public void ReopeningKeepsTheData()
    {
        var deviceId = Guid.NewGuid();
        _db.AddDeviceToken(new DeviceToken { DeviceId = deviceId, Token = "a", UserId = Guid.NewGuid() });

        var reopened = new PluginDatabase(_directory);

        Assert.NotNull(reopened.GetDeviceTokenForDeviceId(deviceId));
    }

    /// <summary>
    /// A server killed while the database was being migrated leaves EF Core's lock in it, and
    /// EF Core waits for that lock with no limit: the server never finished starting (#329).
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AStartKilledWhileMigratingDoesNotBlockTheNextOne()
    {
        var deviceId = Guid.NewGuid();
        _db.AddDeviceToken(new DeviceToken { DeviceId = deviceId, Token = "a", UserId = Guid.NewGuid() });
        using (var context = _db.CreateContext())
        {
            context.Database.ExecuteSqlRaw("""INSERT INTO "__EFMigrationsLock" ("Id", "Timestamp") VALUES (1, '2026-12-13 19:15:31+01:00')""");
        }

        var reopened = await Task.Run(() => new PluginDatabase(_directory)).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.NotNull(reopened.GetDeviceTokenForDeviceId(deviceId));
    }

    /// <summary>
    /// Looking for that lock leaves a new database to EF Core, which turns the write-ahead log
    /// on only for a file it creates itself.
    /// </summary>
    [Fact]
    public void ANewDatabaseKeepsAWriteAheadLog()
    {
        using var connection = new SqliteConnection($"Data Source={_db.DbFilePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode";

        Assert.Equal("wal", command.ExecuteScalar());
    }

    /// <summary>
    /// Writes rows as they are, the way a version before this one could have left them.
    /// </summary>
    private void Store(params DeviceToken[] rows)
    {
        using var context = _db.CreateContext();
        context.DeviceTokens.AddRange(rows);
        context.SaveChanges();
    }

    /// <summary>
    /// A registration an earlier build stored past the bound, which the import carries over,
    /// is removed at the next start, and one at the bound stays.
    /// </summary>
    [Fact]
    public void ATokenPastTheBoundIsRemovedAtTheNextStart()
    {
        var atTheBound = Guid.NewGuid();
        var pastIt = Guid.NewGuid();
        _db.AddDeviceToken(new DeviceToken { DeviceId = atTheBound, Token = new string('x', DeviceToken.LongestToken), UserId = Guid.NewGuid() });
        Store(new DeviceToken { DeviceId = pastIt, Token = new string('x', DeviceToken.LongestToken + 1), UserId = Guid.NewGuid() });

        var restarted = new PluginDatabase(_directory);

        Assert.NotNull(restarted.GetDeviceTokenForDeviceId(atTheBound));
        Assert.Null(restarted.GetDeviceTokenForDeviceId(pastIt));
    }

    /// <summary>
    /// The bound is counted at the next start the way the route counts it, in UTF-16 units.
    /// SQLite's length() counts a character outside the BMP once and stops at a NUL, so both
    /// of these are tokens the route refuses that it would have kept.
    /// </summary>
    [Fact]
    public void ATokenIsMeasuredTheWayTheRouteMeasuresIt()
    {
        var wide = Guid.NewGuid();
        var cut = Guid.NewGuid();
        Store(
            new DeviceToken { DeviceId = wide, Token = string.Concat(Enumerable.Repeat("\U0001F600", (DeviceToken.LongestToken / 2) + 1)), UserId = Guid.NewGuid() },
            new DeviceToken { DeviceId = cut, Token = "x\0" + new string('x', DeviceToken.LongestToken), UserId = Guid.NewGuid() });

        // Stored whole, or the start below would have nothing to measure.
        Assert.Equal(DeviceToken.LongestToken + 2, _db.GetDeviceTokenForDeviceId(wide)!.Token.Length);
        Assert.Equal(DeviceToken.LongestToken + 2, _db.GetDeviceTokenForDeviceId(cut)!.Token.Length);

        var restarted = new PluginDatabase(_directory);

        Assert.Null(restarted.GetDeviceTokenForDeviceId(wide));
        Assert.Null(restarted.GetDeviceTokenForDeviceId(cut));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases the test database.
    /// </summary>
    /// <param name="disposing">Whether managed resources should be released.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            TestDirectory.Delete(_directory);
        }
    }
}

/// <summary>
/// Throwaway directories for database tests.
/// </summary>
internal static class TestDirectory
{
    /// <summary>
    /// Creates an empty directory nothing else is using.
    /// </summary>
    /// <returns>Its path.</returns>
    public static string Create()
    {
        var path = Path.Combine(Path.GetTempPath(), "streamyfin-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Deletes a directory created by <see cref="Create"/>.
    /// </summary>
    /// <param name="path">The directory.</param>
    /// <remarks>
    /// SQLite pools connections, so closing one leaves its file open, and Windows will not
    /// delete an open file. Only this directory's pools are emptied: emptying every pool, as
    /// this did, pulled connections from under the tests of other classes running at the same
    /// time, which then failed on a disposed handle. A pool is found by its exact connection
    /// string, so both the plugin's are listed: EF Core's, and the read only one the import of
    /// the old database builds.
    /// </remarks>
    public static void Delete(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(path, "*.db", SearchOption.AllDirectories))
        {
            SqliteConnection.ClearPool(new SqliteConnection($"Data Source={file}"));
            SqliteConnection.ClearPool(new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly }.ToString()));
        }

        Directory.Delete(path, true);
    }
}
