using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
using Jellyfin.Plugin.Streamyfin.Db;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Streamyfin.Configuration;

/// <summary>
/// The configuration the server declares for everyone, and the only way to read or
/// write it.
/// </summary>
/// <remarks>
/// Named for the level it holds rather than simply <c>ConfigurationStore</c>, which
/// Jellyfin already has in <c>MediaBrowser.Common.Configuration</c> and which means
/// something else entirely.
/// </remarks>
/// <remarks>
/// It lived in Jellyfin's plugin configuration XML until P1.5, which left the three
/// targeting levels in two stores: the global one in a file the server owned, groups
/// and per user overrides in the plugin's own database. Anything reasoning about all
/// three had to know about both, and only one of them could be read inside a
/// transaction.
///
/// <para>
/// The XML is imported once and never written to or deleted, so a downgrade to a build
/// that still reads it finds it exactly as it was left, which is the same rollback path
/// the device token import took in P0.4. It is still read on every start: what that
/// build changes in it is named in the log on the way back up, see
/// <see cref="LegacyFileChanges"/>.
/// </para>
/// </remarks>
public sealed class GlobalConfigurationStore
{
    /// <summary>
    /// The file Jellyfin writes a plugin's configuration to, named after the assembly.
    /// </summary>
    internal const string LegacyFileName = "Jellyfin.Plugin.Streamyfin.xml";

    private readonly PluginDatabase _database;
    private readonly SerializationHelper _serialization;
    private readonly ILogger<GlobalConfigurationStore>? _logger;
    private readonly object _gate = new();

    private Config? _cached;

    // The version of what is stored, worked out when somebody asks for it after a write.
    private string? _version;

    /// <summary>
    /// Initializes a new instance of the <see cref="GlobalConfigurationStore"/> class.
    /// </summary>
    /// <param name="database">The plugin's database.</param>
    /// <param name="serialization">The plugin's serializer.</param>
    /// <param name="logger">Optional logger.</param>
    public GlobalConfigurationStore(
        PluginDatabase database,
        SerializationHelper serialization,
        ILogger<GlobalConfigurationStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(serialization);

        _database = database;
        _serialization = serialization;
        _logger = logger;
    }

    /// <summary>
    /// Gets the current configuration.
    /// </summary>
    /// <remarks>
    /// Held in memory between writes. A playback event reads this, and going to SQLite
    /// on every notification to deserialise a document that changes a few times a year
    /// would be a poor trade.
    /// </remarks>
    public Config Current
    {
        get
        {
            lock (_gate)
            {
                return _cached ??= Read();
            }
        }
    }

    /// <summary>
    /// Gets the version of the stored configuration, for <see cref="SaveOver"/>.
    /// </summary>
    /// <remarks>
    /// A digest of what is stored rather than a number kept beside it: it needs no column, a
    /// restart does not change it, and the same configuration stored again is the same version.
    /// </remarks>
    public string Version
    {
        get
        {
            lock (_gate)
            {
                return _version ??= Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes(_database.GetGlobalConfigJson() ?? string.Empty)).AsSpan(0, 16));
            }
        }
    }

    /// <summary>
    /// Replaces the configuration, whatever it is.
    /// </summary>
    /// <param name="config">The new configuration.</param>
    public void Save(Config config)
    {
        ArgumentNullException.ThrowIfNull(config);

        lock (_gate)
        {
            Write(config);
        }
    }

    /// <summary>
    /// Replaces the configuration, unless it is no longer the one the new one was made from
    /// (#284).
    /// </summary>
    /// <param name="config">The new configuration.</param>
    /// <param name="version">
    /// The <see cref="Version"/> the new one was made from, or <c>null</c> from a caller that
    /// does not say, whose document is stored as it always was.
    /// </param>
    /// <returns>
    /// The version of what was written, read before anybody else can write, or <c>null</c> when
    /// another configuration was stored since and nothing was written.
    /// </returns>
    public string? SaveOver(Config config, string? version)
    {
        ArgumentNullException.ThrowIfNull(config);

        lock (_gate)
        {
            if (version is not null && !string.Equals(version, Version, StringComparison.Ordinal))
            {
                return null;
            }

            Write(config);
            return Version;
        }
    }

    // Under the lock.
    private void Write(Config config)
    {
        _version = null;
        _database.SaveGlobalConfigJson(_serialization.SerializeToJson(config));
        _cached = config;
    }

    /// <summary>
    /// Turns the awaited titles on, once, on a server whose configuration never mentions
    /// them (#225).
    /// </summary>
    /// <remarks>
    /// An event the configuration does not mention reads as off, which is right for the alerts
    /// about the server itself. A person asks for these one title at a time, so they are on
    /// unless an administrator turns them off, and writing that down makes the pages say so.
    /// The marker keeps an administrator's later "off" from being turned back on.
    /// </remarks>
    public void SwitchOnAwaitedTitles()
    {
        // Not fatal, like the clean up below: it runs in the plugin's constructor.
        try
        {
            if (_database.HasMarker(ImportMarker.AwaitedTitlesOn))
            {
                return;
            }

            lock (_gate)
            {
                var config = _cached ??= Read();
                config.notifications ??= new Notifications.Notifications();

                if (config.notifications.AwaitedTitle is null)
                {
                    config.notifications.AwaitedTitle = new NotificationConfiguration { Enabled = true };
                    Write(config);
                    _logger?.LogInformation("Turned on the awaited titles notification, which this server had never mentioned");
                }
            }

            // After the configuration: a failure in between runs this again rather than leaving
            // the event off.
            _database.Mark(ImportMarker.AwaitedTitlesOn);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not turn on the awaited titles notification. This is tried again on the next start");
        }
    }

    /// <summary>
    /// Sets the playback quality at Max, once, where an earlier version stored it empty by an
    /// administrator's choice.
    /// </summary>
    /// <remarks>
    /// The earlier versions labelled the empty value Max, and the apps before Auto read it as no
    /// cap. This version names Max and leaves the empty value to the app's own default, Auto.
    /// The server's level ships an unlocked empty value, the app's default then too, so only a
    /// locked one is carried there; a group or a person holds only what was picked for them, so
    /// theirs is carried locked or not. The marker keeps an administrator who chooses the app's
    /// default afterwards from being moved to Max.
    /// </remarks>
    public void KeepLockedMaxBitrate()
    {
        // Not fatal, like the switch above: it runs in the plugin's constructor.
        try
        {
            if (_database.HasMarker(ImportMarker.LockedMaxBitrate))
            {
                return;
            }

            lock (_gate)
            {
                var config = _cached ??= Read();
                if (LockedMaxBitrate.CarryOver(config.settings))
                {
                    Write(config);
                    _logger?.LogInformation("Locked the playback quality at Max, which an earlier version stored as no value");
                }
            }

            // A group or a person above the server's level wins over it: they are carried too.
            // A row that cannot be saved is logged and passed over, so the marker is written: a
            // second pass could not tell an old empty value from the app's default chosen since.
            foreach (var group in _database.GetSettingsGroups())
            {
                var settings = ReadRow(group.SettingsJson, $"group {group.Id}");
                if (LockedMaxBitrate.CarryOver(settings, aboveServer: true))
                {
                    SaveRow($"group {group.Id}", () =>
                    {
                        group.SettingsJson = _serialization.SerializeToJson(settings!);
                        _database.SaveSettingsGroup(group);
                    });
                }
            }

            foreach (var person in _database.GetAllUserSettingsOverrides())
            {
                var settings = ReadRow(person.SettingsJson, $"user {person.UserId}");
                if (LockedMaxBitrate.CarryOver(settings, aboveServer: true))
                {
                    SaveRow($"user {person.UserId}", () =>
                        _database.SaveUserSettingsOverride(person.UserId, _serialization.SerializeToJson(settings!), person.NotificationsJson));
                }
            }

            // After the server's level: a failure there runs this again.
            _database.Mark(ImportMarker.LockedMaxBitrate);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not lock the playback quality at Max. This is tried again on the next start");
        }
    }

    /// <summary>
    /// Names the hidden views Jellyfin 12 gave another id by the one they have now, at every level
    /// (#255).
    /// </summary>
    /// <param name="moved">The ids of now, by the former ones.</param>
    public void FollowMovedViews(IReadOnlyDictionary<Guid, Guid> moved)
    {
        ArgumentNullException.ThrowIfNull(moved);

        // A level that cannot be read or saved does not stop the ones after it.
        try
        {
            lock (_gate)
            {
                var config = _cached ??= Read();
                if (MovedViews.Follow(config.settings, moved))
                {
                    Save(config);
                    _logger?.LogInformation("The hidden libraries of the server name the views Jellyfin 12 gave another id by their new one");
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not replace the former ids of hidden views in the settings of the server. This is tried again on the next start");
        }

        foreach (var group in _database.GetSettingsGroups())
        {
            Row($"group {group.Id}", group.SettingsJson, json =>
            {
                group.SettingsJson = json;
                _database.SaveSettingsGroup(group);
            });
        }

        foreach (var person in _database.GetAllUserSettingsOverrides())
        {
            Row($"user {person.UserId}", person.SettingsJson, json => _database.SaveUserSettingsOverride(person.UserId, json, person.NotificationsJson));
        }

        void Row(string what, string stored, Action<string> save)
        {
            try
            {
                var settings = _serialization.DeserializeJson<Settings.Settings>(stored);
                if (MovedViews.Follow(settings, moved))
                {
                    save(_serialization.SerializeToJson(settings!));
                    _logger?.LogInformation("The hidden libraries of {Row} name the views Jellyfin 12 gave another id by their new one", what);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Could not look for hidden views Jellyfin 12 gave another id in the settings of {Row}", what);
            }
        }
    }

    private void SaveRow(string what, Action save)
    {
        try
        {
            save();
            _logger?.LogInformation("Set the playback quality of {Row} at Max, which an earlier version stored as no value", what);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not set the playback quality of {Row} at Max, which an earlier version stored as no value. Set it again in the Targeting tab", what);
        }
    }

    // A row that does not parse is left as it is: one bad row would otherwise stop the
    // carry-over of the rows after it, and keep the marker out for every later start.
    private Settings.Settings? ReadRow(string json, string what)
    {
        try
        {
            return _serialization.DeserializeJson<Settings.Settings>(json);
        }
        catch (System.Text.Json.JsonException ex)
        {
            _logger?.LogWarning(ex, "Could not read the settings stored for {What}. Its playback quality was left as it is", what);
            return null;
        }
    }

    /// <summary>
    /// Takes the example text earlier versions stored where a value goes out of the stored
    /// configuration, and names the settings it was in (#279).
    /// </summary>
    /// <remarks>
    /// The configuration in use is already without it, from <see cref="Read"/>; this writes it
    /// out of the database too, and says so once, since the next start finds none. Not fatal:
    /// an exception out of the plugin's constructor leaves the plugin Malfunctioned, so a
    /// failure is logged and the next start tries again.
    /// </remarks>
    public void ForgetPlaceholders()
    {
        try
        {
            lock (_gate)
            {
                var json = _database.GetGlobalConfigJson();
                if (string.IsNullOrWhiteSpace(json))
                {
                    return;
                }

                // Taken out before the block is folded, as Read does, so the text in the block
                // does not write over a real address beside it.
                var stored = _serialization.DeserializeJson<Config>(json) ?? new Config();
                var taken = Placeholders.TakeOut(stored.settings);
                if (taken.Count == 0)
                {
                    return;
                }

                IntegrationBlocks.Fold(stored.settings);

                Write(stored);
                _logger?.LogInformation(
                    "Took out the placeholder text an earlier version of the plugin stored in {Settings}",
                    string.Join(", ", taken));
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not take the placeholder text out of the stored configuration. This is tried again on the next start");
        }
    }

    /// <summary>
    /// What the plugin does with its configuration as it starts, in this order: the old XML
    /// carried over, the example text taken out of the database and named, then the awaited
    /// titles switched on.
    /// </summary>
    /// <param name="legacy">The configuration as Jellyfin deserialized it.</param>
    /// <param name="pluginConfigurationsPath">
    /// Where Jellyfin keeps plugin configuration files, used only to report the keys it
    /// dropped. Pass <c>null</c> to skip that.
    /// </param>
    /// <remarks>
    /// The switch saves the configuration in use, which holds no example text, so after it the
    /// clean up found nothing left to name: on a server moved from 0.68.1.0 the log never said
    /// which settings were taken out.
    /// </remarks>
    public void Open(Config? legacy, string? pluginConfigurationsPath)
    {
        Import(legacy, pluginConfigurationsPath);
        ForgetPlaceholders();
        SwitchOnAwaitedTitles();
        KeepLockedMaxBitrate();
    }

    /// <summary>
    /// Carries the configuration over from Jellyfin's plugin XML, once, and on every
    /// later start names what an earlier version of the plugin changed in it.
    /// </summary>
    /// <param name="legacy">The configuration as Jellyfin deserialized it.</param>
    /// <param name="pluginConfigurationsPath">
    /// Where Jellyfin keeps plugin configuration files, used only to report the keys it
    /// dropped. Pass <c>null</c> to skip that.
    /// </param>
    public void Import(Config? legacy, string? pluginConfigurationsPath)
    {
        var json = _serialization.SerializeToJson(legacy ?? new Config());

        if (!_database.ImportGlobalConfiguration(json))
        {
            ReportLaterChanges(json);
            return;
        }

        lock (_gate)
        {
            _cached = null;
        }

        _logger?.LogInformation(
            "Imported the configuration from {File}. The file is left in place and never written; "
            + "a setting an earlier version of the plugin changes in it is named at the next start",
            LegacyFileName);

        ReportKeysJellyfinDropped(pluginConfigurationsPath);
    }

    /// <summary>
    /// Names what an earlier version of the plugin changed in the old file since this
    /// version last read it.
    /// </summary>
    /// <param name="fileJson">The file's configuration as it stands, as JSON.</param>
    /// <remarks>
    /// Runs during plugin activation, so a failure is logged and the next start tries
    /// again, with the copy of the file left as it was.
    /// </remarks>
    private void ReportLaterChanges(string fileJson)
    {
        try
        {
            var lastRead = _database.GetLegacyFileJson();

            if (lastRead is null)
            {
                // Imported by a build that kept no copy. A change made before this start
                // cannot be told apart from what was imported, so this start is the
                // reference and later changes are the ones named.
                _database.SaveLegacyFileJson(fileJson);
                return;
            }

            var before = Normalized(lastRead);
            var now = Normalized(fileJson);

            if (LegacyFileChanges.Same(before, now))
            {
                return;
            }

            if (LegacyFileChanges.Same(now, Normalized(_serialization.SerializeToJson(PluginConfiguration.DefaultConfig()))))
            {
                // Jellyfin writes a plugin's defaults over a file that is missing or that it
                // cannot read. Nobody chose those values, so they are not listed as changes.
                _logger?.LogInformation(
                    "{File} holds this version's defaults, which is what Jellyfin writes when the file is missing or unreadable",
                    LegacyFileName);
            }
            else
            {
                var entries = LegacyFileChanges.NotUsedHere(before, now, Normalized(_database.GetGlobalConfigJson()));

                if (entries.Count > 0)
                {
                    // Names only: a setting can be a credential. An older version fills a
                    // missing file with its own defaults, which cannot be told apart from
                    // choices, hence the second half of the message.
                    _logger?.LogWarning(
                        "{File} was changed since this version last read it, most likely by an earlier version of the plugin. "
                        + "{Count} setting(s) there differ from the ones used here and were not applied: {Keys}. "
                        + "If they were changed on that version, set them again in the dashboard. "
                        + "If the file was deleted while it ran, these are that version's defaults and can be ignored",
                        LegacyFileName,
                        entries.Count,
                        string.Join(", ", entries));
                }
            }

            // Only once the change has been said, so a start that fails before that names it
            // on the next one. From here the file as it stands is the reference.
            _database.SaveLegacyFileJson(fileJson);
        }
        catch (Exception ex)
        {
            // Not fatal, like the device token import: a server that cannot compare the
            // file still starts with the configuration it had.
            _logger?.LogWarning(
                ex,
                "Could not compare {File} with the copy taken when it was last read. It will be compared again on the next start",
                LegacyFileName);
        }
    }

    // The same tidying every read path applies, so a section that only gained its kind
    // here, or an address that was only trimmed, is not mistaken for a change.
    private JsonObject Normalized(string? json)
    {
        var config = string.IsNullOrWhiteSpace(json)
            ? new Config()
            : _serialization.DeserializeJson<Config>(json) ?? new Config();

        Sections.Declare(config.settings);
        Sections.Sort(config.settings);
        SettingsValidation.Tidy(config.settings);

        return JsonNode.Parse(_serialization.SerializeToJson(config)) as JsonObject ?? [];
    }

    /// <summary>
    /// Finds settings in the old file that this plugin no longer declares.
    /// </summary>
    /// <param name="pluginConfigurationsPath">Where Jellyfin keeps plugin configuration files.</param>
    /// <remarks>
    /// The XML deserializer drops an element it has no property for, silently and before
    /// anything here sees it. So an administrator who set a key that was later removed or
    /// renamed has been running with a value that does nothing, and no way to find out.
    /// Reading the file directly is the only way to say so.
    ///
    /// <para>
    /// It reports rather than guesses. A removed setting has no new home to move a value
    /// into, and inventing one would be worse than saying the value is not used.
    /// </para>
    /// </remarks>
    private void ReportKeysJellyfinDropped(string? pluginConfigurationsPath)
    {
        if (string.IsNullOrWhiteSpace(pluginConfigurationsPath))
        {
            return;
        }

        var path = Path.Combine(pluginConfigurationsPath, LegacyFileName);

        if (!File.Exists(path))
        {
            return;
        }

        List<string> unknown;

        try
        {
            unknown = UnknownSettingKeys(XDocument.Load(path));
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            _logger?.LogDebug(ex, "Could not read {Path} to check for settings that are no longer used", path);
            return;
        }

        if (unknown.Count == 0)
        {
            return;
        }

        _logger?.LogWarning(
            "{Count} setting(s) in {File} are not used by this version and were not carried over: {Keys}. "
            + "They were removed or renamed in an earlier release, and the values have not been doing anything",
            unknown.Count,
            LegacyFileName,
            string.Join(", ", unknown));
    }

    /// <summary>
    /// The settings in an old configuration file that this version does not declare.
    /// </summary>
    /// <param name="document">The parsed file.</param>
    /// <returns>The key names, in the order the file lists them.</returns>
    internal static List<string> UnknownSettingKeys(XDocument document)
    {
        var settings = document?.Root?.Element("Config")?.Element("settings");

        if (settings is null)
        {
            return [];
        }

        return settings.Elements()
            .Select(element => element.Name.LocalName)
            .Where(name => SettingsSchema.Find(name) is null)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private Config Read()
    {
        var json = _database.GetGlobalConfigJson();

        if (string.IsNullOrWhiteSpace(json))
        {
            return new Config();
        }

        try
        {
            var config = _serialization.DeserializeJson<Config>(json) ?? new Config();

            // Out of the configuration in use before anything reads it, the routes that read
            // it without tidying included; ForgetPlaceholders writes it out of the database.
            // Before the fold: folded first, the text in the block wrote over a real address.
            Placeholders.TakeOut(config.settings);

            // The builds of develop since #198 stored Seerr's block beside the keys it was
            // copied onto. Served back with it, the next save that changed a key by itself
            // disagreed with the block and was refused, so it is folded as a level is.
            IntegrationBlocks.Fold(config.settings);
            return config;
        }
        catch (System.Text.Json.JsonException ex)
        {
            // Serving an empty configuration beats refusing to start. Every setting then
            // reads as "the server has no opinion", which is the same as a fresh install.
            _logger?.LogError(ex, "The stored configuration could not be read. Serving an empty one");
            return new Config();
        }
    }
}
