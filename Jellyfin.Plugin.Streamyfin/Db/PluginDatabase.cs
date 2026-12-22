using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SQLitePCL;

namespace Jellyfin.Plugin.Streamyfin.Db;

/// <summary>
/// The plugin's persistence, over EF Core.
/// </summary>
/// <remarks>
/// A context is created per operation rather than held. Contexts are cheap, and
/// a short lived one keeps the change tracker from growing and removes the need
/// for the reader writer lock the hand written store carried.
/// </remarks>
public class PluginDatabase
{
    /// <summary>
    /// The database written by the hand written SQLite store this replaces.
    /// It is read once and then left alone, so downgrading still finds its data.
    /// </summary>
    internal const string LegacyFileName = "streamyfin_plugin.db";

    private const string FileName = "streamyfin.db";

    private readonly ILogger<PluginDatabase>? _logger;
    private readonly TimeProvider _time;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginDatabase"/> class, applying
    /// migrations and running any pending one time import.
    /// </summary>
    /// <param name="path">Directory the database lives in.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="time">The clock rows are stamped with. The system's unless a test says otherwise.</param>
    public PluginDatabase(string path, ILogger<PluginDatabase>? logger = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(path);

        _logger = logger;
        _time = time ?? TimeProvider.System;
        Directory.CreateDirectory(path);
        DbFilePath = Path.Combine(path, FileName);
        LegacyDbFilePath = Path.Combine(path, LegacyFileName);

        using (var context = CreateContext())
        {
            RemoveAbandonedMigrationLock(context);
            context.Database.Migrate();
        }

        Step(ImportLegacyDeviceTokens, "import the device tokens of the previous database");
        Step(KeepOneRowPerToken, "keep one registration per push token");
        Step(RemoveTokensPastTheBound, "remove the registrations whose push token is too long");
        Step(KeepTheMostRecentDevices, "keep the most recent devices of each account");
        Step(RepairGroupNames, "repair the names of the groups");
    }

    /// <summary>
    /// Gets the full path of the database file.
    /// </summary>
    public string DbFilePath { get; }

    /// <summary>
    /// Gets the full path of the database this one replaced.
    /// </summary>
    internal string LegacyDbFilePath { get; }

    /// <summary>
    /// Removes the migration lock a start that was killed left in the database.
    /// </summary>
    /// <remarks>
    /// EF Core holds a row in this table while it migrates, which it does on every start, and
    /// waits with no limit for a row already there. SQLite keeps it when the process dies, so a
    /// server killed at that moment never finished starting again (#329). Only the plugin's
    /// constructor migrates this file, once per server, so a row found here has no owner left.
    /// A failure is not caught: Jellyfin starts without the plugin then, rather than not at all.
    /// </remarks>
    /// <param name="context">An open context on the new database.</param>
    private void RemoveAbandonedMigrationLock(StreamyfinDbContext context)
    {
        // Opening a file that is not there creates it, and EF Core turns the write-ahead log on
        // only for a file it creates itself.
        if (!File.Exists(DbFilePath))
        {
            return;
        }

        var tables = context.Database
            .SqlQueryRaw<int>("""SELECT count(*) AS "Value" FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsLock'""")
            .Single();

        if (tables > 0 && context.Database.ExecuteSqlRaw("""DELETE FROM "__EFMigrationsLock" """) > 0)
        {
            _logger?.LogWarning(
                "Removed the migration lock a start that was cut short left in {Path}, which would have kept the server from starting",
                DbFilePath);
        }
    }

    /// <summary>
    /// Runs one start-up step on a context of its own, and logs a failure rather than stopping
    /// the plugin: the next start tries again.
    /// </summary>
    /// <remarks>
    /// Each step catches its own failures, inside its body. A step the host cannot compile fails
    /// before that, on the call: the build for 10.11 could not compile the repair of the group
    /// names on Jellyfin 12, and Jellyfin marked the plugin Malfunctioned. The context is the
    /// step's own, so that what an earlier step added and could not save, which a failed save
    /// leaves tracked, is not saved by the next one.
    /// </remarks>
    /// <param name="step">The step.</param>
    /// <param name="what">What it does, for the log.</param>
    private void Step(Action<StreamyfinDbContext> step, string what)
    {
        try
        {
            using var context = CreateContext();
            step(context);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not {What} at start-up. This is tried again on the next start", what);
        }
    }

    /// <summary>
    /// Creates a context against this database.
    /// </summary>
    /// <returns>A new context the caller owns.</returns>
    public StreamyfinDbContext CreateContext() => new(DbFilePath);

    /// <summary>
    /// Gets the push tokens for every device a user is currently signed in on.
    /// </summary>
    /// <param name="userId">Jellyfin user id.</param>
    /// <returns>The user's device tokens.</returns>
    public List<DeviceToken> GetUserDeviceTokens(Guid userId)
    {
        using var context = CreateContext();
        return context.DeviceTokens.AsNoTracking()
            .Where(t => t.UserId == userId)
            .ToList();
    }

    /// <summary>
    /// Gets every known device token.
    /// </summary>
    /// <returns>All device tokens.</returns>
    public List<DeviceToken> GetAllDeviceTokens()
    {
        using var context = CreateContext();
        return context.DeviceTokens.AsNoTracking().ToList();
    }

    /// <summary>
    /// Gets the token registered for one device.
    /// </summary>
    /// <param name="deviceId">Device id generated by the app.</param>
    /// <returns>The token, or <c>null</c> when the device is unknown.</returns>
    public DeviceToken? GetDeviceTokenForDeviceId(Guid deviceId)
    {
        using var context = CreateContext();
        return context.DeviceTokens.AsNoTracking()
            .FirstOrDefault(t => t.DeviceId == deviceId);
    }

    /// <summary>
    /// Registers a token for a device, replacing whatever that device had before.
    /// </summary>
    /// <param name="token">The token to store. Its timestamp is set here.</param>
    /// <returns>The stored token, with its timestamp.</returns>
    public DeviceToken AddDeviceToken(DeviceToken token)
    {
        ArgumentNullException.ThrowIfNull(token);

        // The route's bound, held here too, so a caller other than the route cannot store a
        // token of any length whole (#242), and its language and server address as the route
        // keeps them: as .NET names the language, and an address only when it is one to fetch
        // from, each within its own bound.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(token.Token?.Length ?? 0, DeviceToken.LongestToken, nameof(token));
        token.Language = DeviceLanguage.Stored(token.Language);
        token.ServerUrl = DeviceServer.Stored(token.ServerUrl);

        using var context = CreateContext();

        // A token is one installation of the app, so it has one owner: the device that
        // registered it last. Expo keeps an iOS token through a reinstall while the app
        // starts over with a new device id, and the row left behind sent the previous
        // account's notifications to whoever signed in next. One transaction, or two
        // devices registering the same token could both find nothing to remove.
        using var transaction = context.Database.BeginTransaction();

        // Stamped once the write lock is held rather than before waiting for it. A
        // registration that waited stamped itself with the moment it started, and the
        // pruning of a push sent in between then took it for the device that push went to.
        var timestamp = _time.GetUtcNow().ToFileTime();

        // A row carrying no token is nobody's installation, so it neither takes the others
        // with it nor is taken by them. The route refuses such a registration; this is for
        // the rows an older build could have stored.
        if (!string.IsNullOrWhiteSpace(token.Token))
        {
            context.DeviceTokens
                .Where(t => t.Token == token.Token && t.DeviceId != token.DeviceId)
                .ExecuteDelete();
        }

        // One statement, so two registrations of the same device cannot race each
        // other. The app posts its token twice on sign in, and a lookup followed by an
        // insert let the second one fail on the device id with a 500 while the first
        // was still saving. An existing row is updated in place, never removed and
        // re-added, so a device is never left without a token between two writes.
        var capabilities = DeviceCapabilities.Write(token.Capabilities);
        context.Database.ExecuteSqlInterpolated($"""
            INSERT INTO DeviceTokens (DeviceId, Token, UserId, Language, ServerUrl, Capabilities, Timestamp)
            VALUES ({token.DeviceId}, {token.Token}, {token.UserId}, {token.Language}, {token.ServerUrl}, {capabilities}, {timestamp})
            ON CONFLICT(DeviceId) DO UPDATE SET
                Token = excluded.Token,
                UserId = excluded.UserId,
                Language = excluded.Language,
                ServerUrl = excluded.ServerUrl,
                Capabilities = excluded.Capabilities,
                Timestamp = excluded.Timestamp
            """);

        // The app registers each time it starts, so the oldest is the device nobody opens any
        // more (#242). One stamped in the future, by a clock set right since, counts as older
        // than all: it would keep its place for as long as the clock was wrong by. The one being
        // registered always stays, also among others of the same instant.
        var dropped = context.DeviceTokens
            .Where(t => t.UserId == token.UserId)
            .OrderByDescending(t => t.DeviceId == token.DeviceId)
            .ThenBy(t => t.Timestamp > timestamp)
            .ThenByDescending(t => t.Timestamp)
            .ThenByDescending(t => t.DeviceId)
            .Skip(DeviceToken.MostPerAccount)
            .ExecuteDelete();

        transaction.Commit();

        if (dropped > 0)
        {
            _logger?.LogInformation(
                "Removed the {Count} oldest device registration(s) of account {UserId}, which keeps its {Most} most recent",
                dropped,
                token.UserId,
                DeviceToken.MostPerAccount);
        }

        token.Timestamp = timestamp;
        return token;
    }

    /// <summary>
    /// Counts the registered devices.
    /// </summary>
    /// <returns>How many device tokens are stored.</returns>
    public long TotalDevicesCount()
    {
        using var context = CreateContext();
        return context.DeviceTokens.LongCount();
    }

    /// <summary>
    /// Forgets a device, when it belongs to the account asking.
    /// </summary>
    /// <param name="deviceId">Device id generated by the app.</param>
    /// <param name="owner">
    /// The account the row must belong to, or <c>null</c> to remove it whoever holds it,
    /// which is what an administrator's API key asks for.
    /// </param>
    /// <remarks>
    /// One statement, for the same reason the registration is: a lookup followed by a
    /// delete let a second call at the same moment fail its concurrency check on the row
    /// the first had already removed.
    /// </remarks>
    public void RemoveDeviceToken(Guid deviceId, Guid? owner = null)
    {
        using var context = CreateContext();

        context.DeviceTokens
            .Where(t => t.DeviceId == deviceId && (owner == null || t.UserId == owner))
            .ExecuteDelete();
    }

    /// <summary>
    /// Forgets every device registered under a token Expo has reported as gone, unless it
    /// registered after the push Expo was answering about.
    /// </summary>
    /// <param name="dead">
    /// The dead Expo push tokens, each with the moment the push it answers was sent, in
    /// UTC.
    /// </param>
    /// <returns>How many device rows were removed.</returns>
    /// <remarks>
    /// By token rather than by device id, because that is the only thing Expo names, and
    /// every row carrying it goes, since a build before one owner per token could have
    /// left more than one.
    ///
    /// <para>
    /// The moment matters for the timeline this pair of changes is about: a push goes to a
    /// device, the app is reinstalled, and somebody signs in on it before Expo's answer is
    /// collected. Expo reports the token as gone, which was true of the installation that
    /// was sent to, and a row written since belongs to the one that replaced it.
    /// </para>
    /// </remarks>
    public int RemoveDeviceTokensNamed(IReadOnlyDictionary<string, DateTime> dead)
    {
        ArgumentNullException.ThrowIfNull(dead);

        if (dead.Count == 0)
        {
            return 0;
        }

        using var context = CreateContext();

        var removed = 0;

        foreach (var (token, sentAt) in dead)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                continue;
            }

            var sent = AsUtc(sentAt).ToFileTimeUtc();

            // One statement per token. Two sends told about the same dead tokens at once
            // each loaded the rows and then deleted them, and the second delete failed its
            // concurrency check. A delete that finds the rows gone counts nothing and
            // carries on.
            removed += context.DeviceTokens
                .Where(t => t.Token == token && t.Timestamp <= sent)
                .ExecuteDelete();
        }

        return removed;
    }

    /// <summary>
    /// The same moment, as UTC. A time read back from SQLite carries no kind, and these
    /// are all written in UTC, so a server east or west of it would otherwise compare a
    /// push against registrations made hours away from it.
    /// </summary>
    /// <param name="moment">The moment, in UTC or with no kind at all.</param>
    /// <returns>The moment, marked as UTC.</returns>
    private static DateTime AsUtc(DateTime moment) => moment.Kind switch
    {
        DateTimeKind.Utc => moment,
        DateTimeKind.Local => moment.ToUniversalTime(),
        _ => DateTime.SpecifyKind(moment, DateTimeKind.Utc)
    };

    /// <summary>
    /// Remembers the pushes Expo accepted, so their receipts can be asked for later.
    /// </summary>
    /// <param name="receipts">The ticket and token pairs.</param>
    /// <param name="now">When the send happened, in UTC.</param>
    /// <remarks>
    /// A ticket id already stored is skipped rather than replaced. Expo does not reissue
    /// them, so a collision would mean something is wrong upstream and the first row is
    /// the one that knows which token it belonged to.
    /// </remarks>
    public void AddExpoReceipts(IEnumerable<(string TicketId, string Token)> receipts, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(receipts);

        var incoming = receipts.ToList();
        if (incoming.Count == 0)
        {
            return;
        }

        using var context = CreateContext();

        var ids = incoming.Select(r => r.TicketId).ToList();
        var known = context.ExpoReceipts
            .Where(r => ids.Contains(r.TicketId))
            .Select(r => r.TicketId)
            .ToHashSet(StringComparer.Ordinal);

        var rows = incoming
            .Where(r => known.Add(r.TicketId))
            .Select(r => new ExpoReceipt { TicketId = r.TicketId, Token = r.Token, CreatedAt = now })
            .ToList();

        if (rows.Count == 0)
        {
            return;
        }

        context.ExpoReceipts.AddRange(rows);
        context.SaveChanges();
    }

    /// <summary>
    /// The pushes old enough for Expo to have produced a receipt.
    /// </summary>
    /// <param name="sentBefore">Only pushes older than this, in UTC.</param>
    /// <param name="limit">At most this many, since Expo takes 1000 ids per request.</param>
    /// <param name="excluding">Ticket ids to skip, typically the ones already asked about.</param>
    /// <returns>The oldest ones first.</returns>
    /// <remarks>
    /// The exclusion belongs in the query rather than in the caller, and that is not a
    /// preference. A push Expo has not resolved keeps its row, so filtering after the
    /// limit hands back the same oldest batch every time: a run whose first batch went
    /// entirely unanswered would take that batch, filter it away, find nothing new and
    /// stop, and everything behind it would wait for those rows to resolve or expire.
    /// Excluding before the limit is what lets a backlog actually be walked.
    /// </remarks>
    public List<ExpoReceipt> GetExpoReceiptsSentBefore(
        DateTime sentBefore,
        int limit,
        IReadOnlyCollection<string>? excluding = null)
    {
        using var context = CreateContext();

        var query = context.ExpoReceipts.AsNoTracking()
            .Where(r => r.CreatedAt <= sentBefore);

        if (excluding is { Count: > 0 })
        {
            query = query.Where(r => !excluding.Contains(r.TicketId));
        }

        return query
            .OrderBy(r => r.CreatedAt)
            .ThenBy(r => r.TicketId)
            .Take(limit)
            .ToList();
    }

    /// <summary>
    /// Forgets pushes, whether they were answered or have simply expired.
    /// </summary>
    /// <param name="ticketIds">The ticket ids to drop.</param>
    public void RemoveExpoReceipts(IEnumerable<string> ticketIds)
    {
        ArgumentNullException.ThrowIfNull(ticketIds);

        var ids = ticketIds.Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0)
        {
            return;
        }

        using var context = CreateContext();

        var rows = context.ExpoReceipts.Where(r => ids.Contains(r.TicketId)).ToList();
        if (rows.Count == 0)
        {
            return;
        }

        context.ExpoReceipts.RemoveRange(rows);
        context.SaveChanges();
    }

    /// <summary>
    /// Forgets pushes Expo would no longer answer for.
    /// </summary>
    /// <param name="sentBefore">Only pushes older than this, in UTC.</param>
    /// <returns>How many rows were dropped.</returns>
    /// <remarks>
    /// Expo keeps a receipt for 24 hours. Past that the answer is never coming, and a row
    /// that is never removed is the same accumulation in a different table.
    /// </remarks>
    public int RemoveExpoReceiptsSentBefore(DateTime sentBefore)
    {
        using var context = CreateContext();

        var rows = context.ExpoReceipts.Where(r => r.CreatedAt <= sentBefore).ToList();
        if (rows.Count == 0)
        {
            return 0;
        }

        context.ExpoReceipts.RemoveRange(rows);
        context.SaveChanges();

        return rows.Count;
    }

    /// <summary>
    /// Removes every device token.
    /// </summary>
    public void Purge()
    {
        using var context = CreateContext();
        context.DeviceTokens.RemoveRange(context.DeviceTokens);
        context.SaveChanges();
    }

    /// <summary>
    /// Reads the configuration the server declares for everyone.
    /// </summary>
    /// <returns>The stored JSON, or <c>null</c> before anything has been written.</returns>
    public string? GetGlobalConfigJson()
    {
        using var context = CreateContext();
        return context.GlobalConfigurations.AsNoTracking()
            .FirstOrDefault(c => c.Id == GlobalConfiguration.Current)?.ConfigJson;
    }

    /// <summary>
    /// Writes the configuration the server declares for everyone.
    /// </summary>
    /// <param name="configJson">The configuration, as JSON.</param>
    public void SaveGlobalConfigJson(string configJson)
    {
        using var context = CreateContext();

        Upsert(context, GlobalConfiguration.Current, configJson);
        context.SaveChanges();
    }

    /// <summary>
    /// Reads the copy of Jellyfin's plugin XML, as this version last read it.
    /// </summary>
    /// <returns>The file's configuration as JSON, or <c>null</c> when no copy was kept.</returns>
    public string? GetLegacyFileJson()
    {
        using var context = CreateContext();
        return context.GlobalConfigurations.AsNoTracking()
            .FirstOrDefault(c => c.Id == GlobalConfiguration.LegacyFile)?.ConfigJson;
    }

    /// <summary>
    /// Keeps Jellyfin's plugin XML as this version just read it.
    /// </summary>
    /// <param name="fileJson">The file's configuration, as JSON.</param>
    public void SaveLegacyFileJson(string fileJson)
    {
        using var context = CreateContext();

        Upsert(context, GlobalConfiguration.LegacyFile, fileJson);
        context.SaveChanges();
    }

    /// <summary>
    /// Carries the configuration over from Jellyfin's plugin XML, once.
    /// </summary>
    /// <param name="configJson">The configuration as it stands in the XML, as JSON.</param>
    /// <returns>True when this call performed the import.</returns>
    /// <remarks>
    /// Same shape as the device token import: a marker written in the same transaction
    /// as the rows, so a failure leaves none of them and the next start retries. The XML
    /// file is never written to and never deleted, so downgrading to a build that reads
    /// it finds it exactly as it was left. A copy of what was read is kept beside the
    /// configuration, which is how a later start tells what that build changed.
    /// </remarks>
    public bool ImportGlobalConfiguration(string configJson)
    {
        using var context = CreateContext();

        if (context.ImportMarkers.Any(m => m.Name == ImportMarker.LegacyGlobalConfig))
        {
            return false;
        }

        context.GlobalConfigurations.Add(new GlobalConfiguration
        {
            Id = GlobalConfiguration.Current,
            ConfigJson = configJson
        });

        context.GlobalConfigurations.Add(new GlobalConfiguration
        {
            Id = GlobalConfiguration.LegacyFile,
            ConfigJson = configJson
        });

        context.ImportMarkers.Add(new ImportMarker
        {
            Name = ImportMarker.LegacyGlobalConfig,
            ImportedAt = _time.GetUtcNow(),
            RowsImported = 1
        });

        context.SaveChanges();
        return true;
    }

    /// <summary>
    /// Whether a one time step has already run on this server.
    /// </summary>
    /// <param name="name">The step, one of the <see cref="ImportMarker"/> names.</param>
    /// <returns><c>true</c> once it has run.</returns>
    public bool HasMarker(string name)
    {
        using var context = CreateContext();
        return context.ImportMarkers.Any(m => m.Name == name);
    }

    /// <summary>
    /// Records that a one time step ran, so a later start skips it.
    /// </summary>
    /// <param name="name">The step, one of the <see cref="ImportMarker"/> names.</param>
    public void Mark(string name)
    {
        using var context = CreateContext();
        if (context.ImportMarkers.Any(m => m.Name == name))
        {
            return;
        }

        context.ImportMarkers.Add(new ImportMarker
        {
            Name = name,
            ImportedAt = _time.GetUtcNow(),
            RowsImported = 0
        });
        context.SaveChanges();
    }

    /// <summary>
    /// Gets every settings group.
    /// </summary>
    /// <returns>The groups, in layer order.</returns>
    public List<SettingsGroup> GetSettingsGroups()
    {
        using var context = CreateContext();
        return SettingsResolver.InLayerOrder(context.SettingsGroups.AsNoTracking().ToList()).ToList();
    }

    /// <summary>
    /// Gets one settings group.
    /// </summary>
    /// <param name="id">The group id.</param>
    /// <returns>The group, or <c>null</c> when there is no such group.</returns>
    public SettingsGroup? GetSettingsGroup(Guid id)
    {
        using var context = CreateContext();
        return context.SettingsGroups.AsNoTracking().FirstOrDefault(g => g.Id == id);
    }

    /// <summary>
    /// Creates or updates a settings group.
    /// </summary>
    /// <param name="group">The group. An empty id means create.</param>
    /// <returns>The stored group, with its id.</returns>
    /// <exception cref="ArgumentException">The name is one <see cref="GroupName"/> refuses.</exception>
    /// <exception cref="GroupNameTakenException">Another group has the name.</exception>
    /// <exception cref="GroupGoneException">
    /// The id is given and no group has it, or the group was deleted while this saved it.
    /// </exception>
    public SettingsGroup SaveSettingsGroup(SettingsGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.Name = Named(group.Name);

        using var context = CreateContext();

        if (group.Id == Guid.Empty)
        {
            group.Id = Guid.NewGuid();
            context.SettingsGroups.Add(group);
        }
        else
        {
            // An id means update, never create: a group deleted since the caller looked it up
            // stays deleted.
            var existing = context.SettingsGroups.FirstOrDefault(g => g.Id == group.Id)
                ?? throw new GroupGoneException(group.Id);

            existing.Name = group.Name;
            existing.Priority = group.Priority;
            existing.SettingsJson = group.SettingsJson;
            existing.NotificationsJson = group.NotificationsJson;

            // Written even when nothing changed. EF sends no UPDATE for unchanged values, so
            // a delete landing after the read went unseen and the save reported success.
            context.Entry(existing).Property(g => g.Name).IsModified = true;
        }

        try
        {
            context.SaveChanges();
        }
        catch (DbUpdateConcurrencyException gone)
        {
            // Deleted between the read above and this write, so the update touched no row.
            throw new GroupGoneException(group.Id, gone);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteExtendedErrorCode: raw.SQLITE_CONSTRAINT_UNIQUE } refused
            && refused.Message.Contains("SettingsGroups.Name", StringComparison.Ordinal))
        {
            // Caught here rather than checked before, so that two saves at once cannot both
            // pass a check. SQLite names the index it refused, "UNIQUE constraint failed:
            // SettingsGroups.Name", so an index added later is not taken for this one.
            throw new GroupNameTakenException(group.Name, ex);
        }

        return group;
    }

    /// <summary>
    /// Deletes a settings group and everyone's membership of it.
    /// </summary>
    /// <param name="id">The group id.</param>
    /// <remarks>
    /// Both in one transaction. A group deleted while its memberships survive would
    /// leave rows that resolve to nothing and reappear if the id were ever reused.
    /// </remarks>
    public void RemoveSettingsGroup(Guid id)
    {
        using var context = CreateContext();
        using var transaction = context.Database.BeginTransaction();

        // By statement, with nothing read first: two deletes of one group at once each read the
        // row, and the second found it gone on writing, which EF threw as a concurrency error.
        context.SettingsGroupMembers.Where(m => m.GroupId == id).ExecuteDelete();
        context.SettingsGroups.Where(g => g.Id == id).ExecuteDelete();
        transaction.Commit();
    }

    /// <summary>
    /// Gets the members of a group.
    /// </summary>
    /// <param name="groupId">The group id.</param>
    /// <returns>The Jellyfin user ids.</returns>
    public List<Guid> GetGroupMembers(Guid groupId)
    {
        using var context = CreateContext();
        return context.SettingsGroupMembers.AsNoTracking()
            .Where(m => m.GroupId == groupId)
            .Select(m => m.UserId)
            .ToList();
    }

    /// <summary>
    /// Replaces the membership of a group.
    /// </summary>
    /// <param name="groupId">The group id.</param>
    /// <param name="userIds">Who should be in it afterwards.</param>
    /// <exception cref="GroupGoneException">No group has the id, or it was deleted meanwhile.</exception>
    public void SetGroupMembers(Guid groupId, IEnumerable<Guid> userIds)
    {
        using var context = CreateContext();

        // The group is looked for inside the write: a group deleted meanwhile got the members
        // all the same, rows no group reads, and the route answered 200 with them.
        using var transaction = context.Database.BeginTransaction();
        if (!context.SettingsGroups.Any(g => g.Id == groupId))
        {
            throw new GroupGoneException(groupId);
        }

        context.SettingsGroupMembers.RemoveRange(
            context.SettingsGroupMembers.Where(m => m.GroupId == groupId));

        foreach (var userId in (userIds ?? []).Distinct())
        {
            context.SettingsGroupMembers.Add(new SettingsGroupMember
            {
                GroupId = groupId,
                UserId = userId
            });
        }

        context.SaveChanges();
        transaction.Commit();
    }

    /// <summary>
    /// Gets the groups a user belongs to.
    /// </summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <returns>The groups, least specific first.</returns>
    public List<SettingsGroup> GetGroupsForUser(Guid userId)
    {
        using var context = CreateContext();

        var groups = context.SettingsGroupMembers.AsNoTracking()
            .Where(m => m.UserId == userId)
            .Join(
                context.SettingsGroups.AsNoTracking(),
                m => m.GroupId,
                g => g.Id,
                (_, g) => g)
            .ToList();

        return SettingsResolver.InLayerOrder(groups).ToList();
    }

    /// <summary>
    /// Gets the settings targeted at one user.
    /// </summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <returns>The override, or <c>null</c> when there is none.</returns>
    public UserSettingsOverride? GetUserSettingsOverride(Guid userId)
    {
        using var context = CreateContext();
        return context.UserSettingsOverrides.AsNoTracking()
            .FirstOrDefault(o => o.UserId == userId);
    }

    /// <summary>
    /// What every level says about notification events, per user.
    /// </summary>
    /// <returns>
    /// For each user who has anything said about them, the levels in the order they are
    /// layered: the groups they are in, least specific first, then their own.
    /// </returns>
    /// <remarks>
    /// Read in three queries rather than two per user, since deciding who an event reaches
    /// asks about every user on the server at once.
    /// </remarks>
    public Dictionary<Guid, List<string>> NotificationLevels()
    {
        using var context = CreateContext();

        var groups = SettingsResolver
            .InLayerOrder(context.SettingsGroups.AsNoTracking().ToList())
            .ToList();

        var members = context.SettingsGroupMembers.AsNoTracking().ToList();
        var overrides = context.UserSettingsOverrides.AsNoTracking().ToList();

        var levels = new Dictionary<Guid, List<string>>();

        List<string> For(Guid userId)
        {
            if (!levels.TryGetValue(userId, out var said))
            {
                said = [];
                levels[userId] = said;
            }

            return said;
        }

        foreach (var group in groups)
        {
            foreach (var member in members.Where(m => m.GroupId == group.Id))
            {
                For(member.UserId).Add(group.NotificationsJson);
            }
        }

        foreach (var user in overrides)
        {
            For(user.UserId).Add(user.NotificationsJson);
        }

        return levels;
    }

    /// <summary>
    /// Replaces every targeting level in one go.
    /// </summary>
    /// <param name="groups">The groups to keep, each with its members.</param>
    /// <param name="overrides">
    /// What is targeted at one user each, their settings and what they say about the events.
    /// </param>
    /// <remarks>
    /// One transaction, because half of this is worse than none of it. A restore that
    /// deleted every group and then failed on the third one it was writing back would
    /// leave a server with neither what it had nor what the file carried.
    /// </remarks>
    public void ReplaceTargeting(
        IEnumerable<(SettingsGroup Group, IReadOnlyList<Guid> Members)> groups,
        IEnumerable<UserSettingsOverride> overrides)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(overrides);

        using var context = CreateContext();
        using var transaction = context.Database.BeginTransaction();

        context.SettingsGroupMembers.RemoveRange(context.SettingsGroupMembers);
        context.SettingsGroups.RemoveRange(context.SettingsGroups);
        context.UserSettingsOverrides.RemoveRange(context.UserSettingsOverrides);
        context.SaveChanges();

        foreach (var (group, members) in groups)
        {
            group.Name = Named(group.Name);

            // The id the file carries, so restoring one onto the server it came from
            // changes nothing: groups sharing a priority are ordered by id, and a fresh
            // one would silently reorder them.
            group.Id = group.Id == Guid.Empty ? Guid.NewGuid() : group.Id;
            context.SettingsGroups.Add(group);

            foreach (var member in members.Distinct())
            {
                context.SettingsGroupMembers.Add(new SettingsGroupMember
                {
                    GroupId = group.Id,
                    UserId = member
                });
            }
        }

        foreach (var user in overrides)
        {
            context.UserSettingsOverrides.Add(new UserSettingsOverride
            {
                UserId = user.UserId,
                SettingsJson = user.SettingsJson,
                NotificationsJson = user.NotificationsJson
            });
        }

        context.SaveChanges();
        transaction.Commit();
    }

    /// <summary>
    /// Every user who has settings targeted at them.
    /// </summary>
    /// <returns>The overrides, one per user.</returns>
    public List<UserSettingsOverride> GetAllUserSettingsOverrides()
    {
        using var context = CreateContext();
        return context.UserSettingsOverrides.AsNoTracking().ToList();
    }

    /// <summary>
    /// Sets the settings targeted at one user.
    /// </summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <param name="settingsJson">A partial set of settings, as JSON.</param>
    /// <param name="notificationsJson">
    /// What this user says about the notifications they get, as JSON. Both are written
    /// together, since a user has one row and half of it would otherwise be lost every
    /// time the other half is saved.
    /// </param>
    public void SaveUserSettingsOverride(Guid userId, string settingsJson, string notificationsJson)
    {
        using var context = CreateContext();

        var existing = context.UserSettingsOverrides.FirstOrDefault(o => o.UserId == userId);
        if (existing is null)
        {
            context.UserSettingsOverrides.Add(new UserSettingsOverride
            {
                UserId = userId,
                SettingsJson = settingsJson,
                NotificationsJson = notificationsJson
            });
        }
        else
        {
            existing.SettingsJson = settingsJson;
            existing.NotificationsJson = notificationsJson;
        }

        context.SaveChanges();
    }

    /// <summary>
    /// Clears the settings targeted at one user.
    /// </summary>
    /// <param name="userId">The Jellyfin user id.</param>
    public void RemoveUserSettingsOverride(Guid userId)
    {
        using var context = CreateContext();

        var existing = context.UserSettingsOverrides.FirstOrDefault(o => o.UserId == userId);
        if (existing is null)
        {
            return;
        }

        context.UserSettingsOverrides.Remove(existing);
        context.SaveChanges();
    }

    /// <summary>
    /// Gets what one person keeps of their notifications.
    /// </summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <returns>Their choices, or <c>null</c> when they made none or the row cannot be read.</returns>
    public NotificationPreferences? GetNotificationPreferences(Guid userId)
    {
        using var context = CreateContext();
        var row = context.NotificationPreferences.AsNoTracking().FirstOrDefault(p => p.UserId == userId);
        return NotificationPreferences.Read(row?.PreferencesJson);
    }

    /// <summary>
    /// Gets everyone's choices at once, for a send that asks about every account.
    /// </summary>
    /// <returns>The choices of everyone who made some and whose row can be read.</returns>
    public Dictionary<Guid, NotificationPreferences> AllNotificationPreferences()
    {
        using var context = CreateContext();

        var all = new Dictionary<Guid, NotificationPreferences>();
        foreach (var row in context.NotificationPreferences.AsNoTracking())
        {
            if (NotificationPreferences.Read(row.PreferencesJson) is { } read)
            {
                all[row.UserId] = read;
            }
        }

        return all;
    }

    /// <summary>
    /// Saves one person's choices, replacing what they had.
    /// </summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <param name="preferences">Their choices.</param>
    public void SaveNotificationPreferences(Guid userId, NotificationPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        using var context = CreateContext();

        // Under the write lock, like a change: a lookup and an insert outside it failed on
        // the row a change was writing for somebody who had none.
        using var transaction = context.Database.BeginTransaction();
        Store(context, context.NotificationPreferences.FirstOrDefault(p => p.UserId == userId), userId, preferences);
        transaction.Commit();
    }

    /// <summary>
    /// Changes one person's choices in one step: they are read, changed and stored while the
    /// write lock is held, so two changes at once, two buttons tapped in a row or two devices
    /// of one account, both land.
    /// </summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <param name="change">
    /// Changes the choices in place, or says why it cannot, in which case nothing is stored.
    /// </param>
    /// <returns>The choices, and why the change was refused, if it was.</returns>
    public (NotificationPreferences Preferences, string? Problem) ChangeNotificationPreferences(
        Guid userId,
        Func<NotificationPreferences, string?> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        using var context = CreateContext();
        using var transaction = context.Database.BeginTransaction();

        var existing = context.NotificationPreferences.FirstOrDefault(p => p.UserId == userId);
        var mine = NotificationPreferences.Read(existing?.PreferencesJson) ?? new NotificationPreferences();
        if (change(mine) is { } problem)
        {
            return (mine, problem);
        }

        Store(context, existing, userId, mine);
        transaction.Commit();
        return (mine, null);
    }

    /// <summary>
    /// Writes one person's row, adding it when they had none. Called with the write lock held,
    /// so nobody adds the same row in between.
    /// </summary>
    /// <param name="context">The context the lock is held on.</param>
    /// <param name="existing">Their row as read under the lock, or <c>null</c>.</param>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <param name="preferences">Their choices.</param>
    private void Store(
        StreamyfinDbContext context,
        NotificationPreferencesRow? existing,
        Guid userId,
        NotificationPreferences preferences)
    {
        var json = NotificationPreferences.Write(preferences);
        if (existing is null)
        {
            context.NotificationPreferences.Add(new NotificationPreferencesRow
            {
                UserId = userId,
                PreferencesJson = json,
                UpdatedAt = _time.GetUtcNow().UtcDateTime
            });
        }
        else
        {
            existing.PreferencesJson = json;
            existing.UpdatedAt = _time.GetUtcNow().UtcDateTime;
        }

        context.SaveChanges();
    }

    /// <summary>
    /// Replaces everyone's choices with the ones given, in one transaction, for a restore.
    /// </summary>
    /// <param name="preferences">The choices to keep, per user.</param>
    public void ReplaceNotificationPreferences(IReadOnlyCollection<(Guid UserId, NotificationPreferences Preferences)> preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        using var context = CreateContext();
        using var transaction = context.Database.BeginTransaction();

        context.NotificationPreferences.ExecuteDelete();
        foreach (var (userId, mine) in preferences)
        {
            context.NotificationPreferences.Add(new NotificationPreferencesRow
            {
                UserId = userId,
                PreferencesJson = NotificationPreferences.Write(mine),
                UpdatedAt = _time.GetUtcNow().UtcDateTime
            });
        }

        context.SaveChanges();
        transaction.Commit();
    }

    /// <summary>
    /// What one person waits for, the latest first (#225).
    /// </summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <returns>Their titles.</returns>
    public List<AwaitedTitle> GetAwaitedTitles(Guid userId)
    {
        using var context = CreateContext();
        return [.. context.AwaitedTitles
            .AsNoTracking()
            .Where(a => a.UserId == userId && a.AnnouncedAt == null)
            .OrderByDescending(a => a.AddedAt)];
    }

    /// <summary>
    /// Adds a title to what one person waits for.
    /// </summary>
    /// <param name="title">The title, with its person.</param>
    /// <returns>Whether it was added, was there already, or the list is full.</returns>
    public AwaitResult AddAwaitedTitle(AwaitedTitle title)
    {
        ArgumentNullException.ThrowIfNull(title);

        using var context = CreateContext();
        using var transaction = context.Database.BeginTransaction();

        var same = context.AwaitedTitles.SingleOrDefault(a => a.UserId == title.UserId && a.MediaType == title.MediaType && a.TmdbId == title.TmdbId);
        if (same is { AnnouncedAt: null })
        {
            return AwaitResult.AlreadyAwaited;
        }

        // Titles they were told about are not on their list any more.
        if (context.AwaitedTitles.Count(a => a.UserId == title.UserId && a.AnnouncedAt == null) >= AwaitedTitles.MostAwaited)
        {
            return AwaitResult.Full;
        }

        if (same is null)
        {
            context.AwaitedTitles.Add(title);
        }
        else
        {
            // Told about before, and gone since: a fresh wait for the same title.
            Wait(same, title);
        }

        context.SaveChanges();
        transaction.Commit();
        return AwaitResult.Added;
    }

    /// <summary>
    /// Takes a title off what one person waits for.
    /// </summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <param name="mediaType">The kind of title.</param>
    /// <param name="tmdbId">Its TMDB id.</param>
    /// <returns><c>true</c> when it was on their list.</returns>
    public bool RemoveAwaitedTitle(Guid userId, string mediaType, int tmdbId)
    {
        using var context = CreateContext();
        return context.AwaitedTitles
            .Where(a => a.UserId == userId && a.MediaType == mediaType && a.TmdbId == tmdbId && a.AnnouncedAt == null)
            .ExecuteDelete() > 0;
    }

    /// <summary>
    /// Settles what a title's arrival means for everyone who waited for it, in one step.
    /// </summary>
    /// <param name="mediaType">The kind of title that arrived.</param>
    /// <param name="tmdbId">Its TMDB id, when Jellyfin knows it.</param>
    /// <param name="tvdbId">Its TVDB id, when Jellyfin knows it.</param>
    /// <param name="itemId">What arrived, kept for the people it is too early to tell.</param>
    /// <param name="decide">
    /// What each row not told yet comes to, also one held for another copy: whichever copy can be
    /// told first ends the wait (#361).
    /// </param>
    /// <returns>The rows to announce now, kept as told.</returns>
    /// <remarks>
    /// One transaction, so two arrivals of the same title at once, two episodes of a season
    /// that came in one go, cannot both announce it: the second finds nobody waiting.
    /// </remarks>
    public List<AwaitedTitle> SettleArrival(
        string mediaType,
        int? tmdbId,
        int? tvdbId,
        Guid itemId,
        Func<AwaitedTitle, AwaitedOutcome> decide)
    {
        ArgumentNullException.ThrowIfNull(decide);

        if (tmdbId is null && tvdbId is null)
        {
            return [];
        }

        IQueryable<AwaitedTitle> Waiting(IQueryable<AwaitedTitle> rows) =>
            OfTitle(rows, mediaType, tmdbId, tvdbId).Where(a => a.AnnouncedAt == null);

        // Read first, without the write lock: a library scan adds thousands of items that
        // nobody waits for, and each would otherwise hold the lock for nothing.
        using (var reading = CreateContext())
        {
            if (!Waiting(reading.AwaitedTitles).Any())
            {
                return [];
            }
        }

        return Settle(Waiting, decide, itemId);
    }

    /// <summary>
    /// Settles the arrivals held back, by a pause or until their metadata came.
    /// </summary>
    /// <param name="decide">
    /// What each held row comes to now. It names the copy to announce in the row's
    /// <see cref="AwaitedTitle.ArrivedItemId"/>, when that is another one than the one held.
    /// </param>
    /// <returns>The rows to announce now, kept as told.</returns>
    public List<AwaitedTitle> SettleHeld(Func<AwaitedTitle, AwaitedOutcome> decide)
    {
        ArgumentNullException.ThrowIfNull(decide);
        return Settle(rows => rows.Where(a => a.ArrivedItemId != null && a.AnnouncedAt == null), decide, arrived: null);
    }

    /// <summary>
    /// Who the new item message about a title leaves out: the people who waited for it and
    /// whose arrival is settled (#289).
    /// </summary>
    /// <param name="mediaType">The kind of title.</param>
    /// <param name="tmdbId">Its TMDB id, when Jellyfin knows it.</param>
    /// <param name="tvdbId">Its TVDB id, when Jellyfin knows it.</param>
    /// <param name="itemId">The item the message is about.</param>
    /// <param name="since">The earliest telling about this item that belongs to the message.</param>
    /// <param name="copiesSince">The earliest telling about another copy of the title that counts.</param>
    /// <returns>The people, by their Jellyfin user id.</returns>
    /// <remarks>
    /// Told about this item since the message's arrival began; told about another copy of the
    /// title, a 4K library beside the main one, since the second moment; or held by a pause,
    /// which the task tells once it ends. Matched by the title's ids, since each copy is an item
    /// of its own, or by the item when Jellyfin hands it back without its ids (#297).
    /// </remarks>
    public HashSet<Guid> WhoWaitedFor(string mediaType, int? tmdbId, int? tvdbId, Guid itemId, DateTime since, DateTime copiesSince)
    {
        using var context = CreateContext();
        var rows = context.AwaitedTitles.AsNoTracking();

        // With an id, that says which title it is: the item may have been identified again since.
        var about = tmdbId is null && tvdbId is null
            ? rows.Where(a => a.MediaType == mediaType && a.ArrivedItemId == itemId)
            : OfTitle(rows, mediaType, tmdbId, tvdbId);

        return [.. about
            .Where(a => a.ArrivedItemId != null
                && (a.AnnouncedAt == null
                    || (a.ArrivedItemId == itemId && a.AnnouncedAt >= since)
                    || (a.ArrivedItemId != itemId && a.AnnouncedAt >= copiesSince)))
            .Select(a => a.UserId)];
    }

    /// <summary>
    /// Whether a new item message of a kind may have somebody to leave out, which is when one
    /// without its title's id is worth holding for the id (#289).
    /// </summary>
    /// <param name="mediaType">The kind of title.</param>
    /// <param name="toldSince">The earliest telling a copy of its title would still leave out.</param>
    /// <returns>
    /// <c>true</c> while somebody waits for a title of that kind, a pause holds one back from
    /// somebody, or somebody was told about one since the moment.
    /// </returns>
    public bool MayLeaveSomebodyOut(string mediaType, DateTime toldSince)
    {
        using var context = CreateContext();
        return context.AwaitedTitles.Any(a => a.MediaType == mediaType
            && (a.AnnouncedAt == null || a.AnnouncedAt >= toldSince));
    }

    // The rows about a title, by its kind and either of its ids. One place, so the arrival a
    // person is told about and the new item message that leaves them out match the same rows.
    private static IQueryable<AwaitedTitle> OfTitle(IQueryable<AwaitedTitle> rows, string mediaType, int? tmdbId, int? tvdbId)
    {
        // Ids are positive, so -1 matches nothing.
        var tmdb = tmdbId ?? -1;
        var tvdb = tvdbId ?? -1;

        return rows.Where(a => a.MediaType == mediaType && (a.TmdbId == tmdb || a.TvdbId == tvdb));
    }

    /// <summary>
    /// Puts arrivals back as held, when the message telling them never left: the awaited
    /// titles task tells them at its next run (#289).
    /// </summary>
    /// <param name="told">The rows, as they were settled.</param>
    /// <returns>How many were put back.</returns>
    /// <remarks>
    /// Loaded and saved rather than updated in place: the build for 10.11 runs on Jellyfin 12,
    /// whose EF Core changed <c>ExecuteUpdate</c>.
    /// </remarks>
    public int Untell(IEnumerable<AwaitedTitle> told)
    {
        ArgumentNullException.ThrowIfNull(told);

        using var context = CreateContext();
        using var transaction = context.Database.BeginTransaction();
        var changed = 0;

        foreach (var sent in told)
        {
            var row = context.AwaitedTitles.SingleOrDefault(a => a.UserId == sent.UserId && a.MediaType == sent.MediaType && a.TmdbId == sent.TmdbId);

            // Only the telling that failed: a row told again since, or waited for afresh, is
            // left as it is.
            if (row is { AnnouncedAt: { } announced } && announced == sent.AnnouncedAt)
            {
                row.AnnouncedAt = null;
                changed++;
            }
        }

        context.SaveChanges();
        transaction.Commit();
        return changed;
    }

    /// <summary>
    /// Forgets who was told about what before a moment.
    /// </summary>
    /// <param name="cutoff">Every telling before it goes.</param>
    /// <returns>How many were forgotten.</returns>
    public int ForgetAnnouncedBefore(DateTime cutoff)
    {
        using var context = CreateContext();
        return context.AwaitedTitles
            .Where(a => a.AnnouncedAt != null && a.AnnouncedAt < cutoff)
            .ExecuteDelete();
    }

    /// <summary>
    /// Every title everyone waits for, for a backup.
    /// </summary>
    /// <returns>The titles, without the ones people were told about.</returns>
    public List<AwaitedTitle> AllAwaitedTitles()
    {
        using var context = CreateContext();
        return [.. context.AwaitedTitles.AsNoTracking().Where(a => a.AnnouncedAt == null)];
    }

    /// <summary>
    /// Replaces every title everyone waits for, in one go.
    /// </summary>
    /// <param name="titles">What a backup holds.</param>
    public void ReplaceAwaitedTitles(IEnumerable<AwaitedTitle> titles)
    {
        ArgumentNullException.ThrowIfNull(titles);

        using var context = CreateContext();
        using var transaction = context.Database.BeginTransaction();

        // Who was just told stays told, unless the backup waits for that same title again.
        context.AwaitedTitles.Where(a => a.AnnouncedAt == null).ExecuteDelete();
        var told = context.AwaitedTitles.ToList();

        foreach (var title in titles)
        {
            var same = told.Find(a => a.UserId == title.UserId && a.MediaType == title.MediaType && a.TmdbId == title.TmdbId);
            if (same is null)
            {
                context.AwaitedTitles.Add(title);
            }
            else
            {
                Wait(same, title);
            }
        }

        context.SaveChanges();
        transaction.Commit();
    }

    // A row told about before becomes this wait. Updated in place: its key is the same.
    private static void Wait(AwaitedTitle row, AwaitedTitle wait)
    {
        row.TvdbId = wait.TvdbId;
        row.Title = wait.Title;
        row.Year = wait.Year;
        row.AddedAt = wait.AddedAt;
        row.ArrivedItemId = wait.ArrivedItemId;
        row.AnnouncedAt = null;
    }

    private List<AwaitedTitle> Settle(
        Func<IQueryable<AwaitedTitle>, IQueryable<AwaitedTitle>> which,
        Func<AwaitedTitle, AwaitedOutcome> decide,
        Guid? arrived)
    {
        using var context = CreateContext();
        using var transaction = context.Database.BeginTransaction();

        var announce = new List<AwaitedTitle>();
        var now = _time.GetUtcNow().UtcDateTime;

        foreach (var row in which(context.AwaitedTitles).ToList())
        {
            switch (decide(row))
            {
                case AwaitedOutcome.Announce:
                    announce.Add(row);
                    // Kept as told rather than deleted, so the new item message about the same
                    // title leaves them out (#289). Forgotten a little over a day later.
                    row.ArrivedItemId = arrived ?? row.ArrivedItemId;
                    row.AnnouncedAt = now;
                    break;
                case AwaitedOutcome.Drop:
                    context.AwaitedTitles.Remove(row);
                    break;
                case AwaitedOutcome.Hold:
                    // Which copy does not matter: the task looks at every one the library has.
                    row.ArrivedItemId ??= arrived;
                    break;
                case AwaitedOutcome.KeepWaiting:
                    // They cannot open what came, but another copy may be held for them: only the
                    // task, which looks at every copy, has them wait again.
                    if (arrived is null)
                    {
                        row.ArrivedItemId = null;
                    }

                    break;
            }
        }

        context.SaveChanges();
        transaction.Commit();
        return announce;
    }

    /// <summary>
    /// Carries device tokens over from the hand written store, once.
    /// </summary>
    /// <remarks>
    /// Failure is not fatal. A server that cannot read the old file still starts,
    /// keeps working with an empty table, and tries again next time, which is the
    /// only acceptable behaviour for something that runs during plugin activation.
    /// </remarks>
    /// <param name="context">An open context on the new database.</param>
    private void ImportLegacyDeviceTokens(StreamyfinDbContext context)
    {
        if (context.ImportMarkers.Any(m => m.Name == ImportMarker.LegacyDeviceTokens))
        {
            return;
        }

        if (!File.Exists(LegacyDbFilePath))
        {
            MarkImported(context, 0);
            return;
        }

        List<DeviceToken> legacy;
        try
        {
            legacy = LegacyDeviceTokenReader.Read(LegacyDbFilePath);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                ex,
                "Could not read the previous database at {Path}. Device tokens were not imported and the import will be retried on the next start",
                LegacyDbFilePath);
            return;
        }

        try
        {
            var known = context.DeviceTokens.Select(t => t.DeviceId).ToHashSet();
            var fresh = legacy.Where(t => !known.Contains(t.DeviceId)).ToList();

            using var transaction = context.Database.BeginTransaction();
            context.DeviceTokens.AddRange(fresh);
            context.ImportMarkers.Add(new ImportMarker
            {
                Name = ImportMarker.LegacyDeviceTokens,
                ImportedAt = _time.GetUtcNow(),
                RowsImported = fresh.Count
            });
            context.SaveChanges();
            transaction.Commit();

            _logger?.LogInformation(
                "Imported {Count} device token(s) from {Path}. The old file is left in place and is not read again",
                fresh.Count,
                LegacyDbFilePath);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                ex,
                "Could not import device tokens from {Path}. The import will be retried on the next start",
                LegacyDbFilePath);
        }
    }

    /// <summary>
    /// Leaves each push token on one row, the one registered last.
    /// </summary>
    /// <remarks>
    /// Registration keeps it that way from this version on. This is for the rows stored
    /// before, by an earlier build or by the import, where a reinstalled iOS device could
    /// be on two rows under two accounts. One statement, and it runs on every start since
    /// it has nothing to do once the table is clean. Failure is not fatal, for the same
    /// reason the import's is not.
    /// </remarks>
    /// <param name="context">An open context on the new database.</param>
    private void KeepOneRowPerToken(StreamyfinDbContext context)
    {
        try
        {
            // The device id breaks a tie between two rows stamped at the same moment, so
            // exactly one of them stays.
            var removed = context.Database.ExecuteSqlRaw("""
                DELETE FROM DeviceTokens
                WHERE trim(Token) <> ''
                  AND EXISTS (
                    SELECT 1 FROM DeviceTokens AS newer
                    WHERE newer.Token = DeviceTokens.Token
                      AND (newer.Timestamp > DeviceTokens.Timestamp
                           OR (newer.Timestamp = DeviceTokens.Timestamp AND newer.DeviceId > DeviceTokens.DeviceId)))
                """);

            if (removed > 0)
            {
                _logger?.LogInformation(
                    "Removed {Count} device registration(s) whose push token a newer registration carries",
                    removed);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                ex,
                "Could not remove the older registrations of a push token. This is tried again on the next start");
        }
    }

    /// <summary>
    /// Removes the registrations whose push token is longer than <see cref="DeviceToken.LongestToken"/>.
    /// </summary>
    /// <remarks>
    /// Registration refuses them from this version on. Earlier builds stored any length, and
    /// the import carries what they stored, so a token of a megabyte would otherwise go out
    /// to Expo in every send that included its device. Not fatal, like the statement above.
    /// </remarks>
    /// <param name="context">An open context on the new database.</param>
    private void RemoveTokensPastTheBound(StreamyfinDbContext context)
    {
        try
        {
            // Measured here, the way the route measures, rather than by SQLite's length(),
            // which counts characters where the route counts UTF-16 units and stops at the
            // first NUL: a token the route refuses could have stayed. Read without tracking
            // and removed by statement, like the step above, so that this writes nothing but
            // the removals.
            var past = context.DeviceTokens
                .AsNoTracking()
                .Select(t => new { t.DeviceId, t.Token })
                .AsEnumerable()
                .Where(t => t.Token.Length > DeviceToken.LongestToken)
                .Select(t => t.DeviceId)
                .ToList();

            var removed = 0;
            foreach (var deviceId in past)
            {
                removed += context.DeviceTokens.Where(t => t.DeviceId == deviceId).ExecuteDelete();
            }

            if (removed > 0)
            {
                _logger?.LogWarning(
                    "Removed {Count} device registration(s) whose push token is longer than {Longest} characters",
                    removed,
                    DeviceToken.LongestToken);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                ex,
                "Could not remove the registrations whose push token is too long. This is tried again on the next start");
        }
    }

    /// <summary>
    /// Leaves each account its <see cref="DeviceToken.MostPerAccount"/> most recent devices.
    /// </summary>
    /// <remarks>
    /// Registration keeps it that way from this version on, for the account registering. This is
    /// for one an earlier build let past it and that registers nothing any more. Not fatal, like
    /// the statements above.
    /// </remarks>
    /// <param name="context">An open context on the new database.</param>
    private void KeepTheMostRecentDevices(StreamyfinDbContext context)
    {
        try
        {
            // In the order registration keeps them, a date in the future last.
            var now = _time.GetUtcNow().ToFileTime();
            var removed = context.Database.ExecuteSqlInterpolated($"""
                DELETE FROM DeviceTokens
                WHERE DeviceId IN (
                    SELECT DeviceId FROM (
                        SELECT DeviceId, ROW_NUMBER() OVER (
                            PARTITION BY UserId ORDER BY Timestamp > {now}, Timestamp DESC, DeviceId DESC) AS Place
                        FROM DeviceTokens)
                    WHERE Place > {DeviceToken.MostPerAccount})
                """);

            if (removed > 0)
            {
                _logger?.LogInformation(
                    "Removed {Count} device registration(s) past the {Most} most recent of their account",
                    removed,
                    DeviceToken.MostPerAccount);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                ex,
                "Could not remove the oldest devices of the accounts that have too many. This is tried again on the next start");
        }
    }

    // The name tidied, or an exception when the rule refuses it: the routes and a restore say
    // why before they get here, so this is for a writer that did not ask.
    private static string Named(string? name) =>
        GroupName.Problem(name) is { } problem ? throw new ArgumentException(problem, nameof(name)) : GroupName.Tidy(name);

    /// <summary>
    /// Gives every stored group a name the rule takes: the builds before it stored any name, and
    /// the server's own backup was then refused on restore for one. Each is repaired to the
    /// nearest name taken, told apart from another that came out the same by a number, and the
    /// log names each change. Not fatal: the next start tries again.
    /// </summary>
    /// <remarks>
    /// The groups are loaded and saved rather than updated in place: the build for 10.11 runs on
    /// Jellyfin 12 as well, whose EF Core changed <c>ExecuteUpdate</c>, and on 12 the plugin did
    /// not start; BannedSymbols.txt refuses it now.
    /// </remarks>
    /// <param name="context">A context of its own, from <see cref="Step"/>.</param>
    private void RepairGroupNames(StreamyfinDbContext context)
    {
        try
        {
            var groups = context.SettingsGroups.ToList();
            bool Taken(string name) => GroupName.Problem(name) is null && GroupName.Tidy(name) == name;

            // The names that are fine keep them, and a repaired name never takes one of them.
            var used = new HashSet<string>(groups.Where(g => Taken(g.Name)).Select(g => g.Name), StringComparer.Ordinal);
            var renamed = new List<string>();

            foreach (var group in groups.Where(g => !Taken(g.Name)).ToList())
            {
                var name = GroupName.Repaired(group.Name);
                for (var n = 2; !used.Add(name); n++)
                {
                    name = GroupName.WithSuffix(GroupName.Repaired(group.Name), $" ({n})");
                }

                group.Name = name;
                renamed.Add($"{group.Id} to \"{name}\"");
            }

            if (renamed.Count > 0)
            {
                context.SaveChanges();
                _logger?.LogWarning(
                    "Renamed {Count} group(s) whose name the dashboard no longer takes: {Renamed}",
                    renamed.Count,
                    string.Join(", ", renamed));
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not repair the names of the groups. This is tried again on the next start");
        }
    }

    private static void Upsert(StreamyfinDbContext context, string id, string configJson)
    {
        var existing = context.GlobalConfigurations.FirstOrDefault(c => c.Id == id);

        if (existing is null)
        {
            context.GlobalConfigurations.Add(new GlobalConfiguration
            {
                Id = id,
                ConfigJson = configJson
            });
        }
        else
        {
            existing.ConfigJson = configJson;
        }
    }

    private void MarkImported(StreamyfinDbContext context, int rows)
    {
        context.ImportMarkers.Add(new ImportMarker
        {
            Name = ImportMarker.LegacyDeviceTokens,
            ImportedAt = _time.GetUtcNow(),
            RowsImported = rows
        });
        context.SaveChanges();
    }
}
