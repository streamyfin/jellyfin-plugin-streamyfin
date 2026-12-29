using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Jellyfin.Plugin.Streamyfin.Configuration.Settings;

/// <summary>
/// Which versions of the app read each setting.
/// </summary>
/// <remarks>
/// Read from <c>AppSettingsVersions.json</c>, which <c>scripts/app-settings-manifest.js</c>
/// takes from the app's tags: nobody types a version here.
/// </remarks>
internal static class AppVersions
{
    private static readonly Lazy<VersionsFile> _file = new(ReadFile);
    private static readonly Lazy<Dictionary<string, string?>> _since = new(ReadSince);

    /// <summary>
    /// Gets the last version of the app released when the file was written.
    /// </summary>
    internal static string Latest => _file.Value.Latest;

    /// <summary>
    /// Gets every version the file names, a release or the one being written.
    /// </summary>
    internal static IEnumerable<string> Known =>
        new[] { _file.Value.Floor, Latest }
            .Concat(_file.Value.Since.Values.OfType<string>())
            .Concat(_file.Value.Until.Values)
            .Select(version => version.TrimStart('>'))
            .Distinct();

    /// <summary>
    /// The first version that reads a setting, or <c>null</c> when every app does or none.
    /// </summary>
    /// <param name="key">The setting's key, under any name the app reads it.</param>
    /// <returns>A version, or <c>&gt;0.55.2</c> for one newer than that and not numbered yet.</returns>
    internal static string? Since(string key) => _since.Value.GetValueOrDefault(key);

    /// <summary>
    /// The first version that no longer reads a retired setting, or <c>null</c> for any other.
    /// </summary>
    /// <param name="key">The setting's key.</param>
    /// <returns>A version, written as in <see cref="Since"/>.</returns>
    internal static string? Until(string key) => _file.Value.Until.GetValueOrDefault(key);

    /// <summary>
    /// Whether no version of the app reads a setting yet.
    /// </summary>
    /// <param name="key">The setting's key, under any name the app reads it.</param>
    /// <returns><c>true</c> for a setting declared ahead of the app.</returns>
    internal static bool Unread(string key) => !_since.Value.ContainsKey(key) && !_file.Value.Until.ContainsKey(key);

    private static VersionsFile ReadFile()
    {
        using var stream = typeof(AppVersions).Assembly.GetManifestResourceStream("Jellyfin.Plugin.Streamyfin.AppSettingsVersions.json")!;
        return JsonSerializer.Deserialize<VersionsFile>(stream, JsonSerializerOptions.Web)!;
    }

    // The file names a setting by its key in the app, and the plugin may declare another name of it.
    private static Dictionary<string, string?> ReadSince() =>
        AppDefaults.EntriesOf("AppSettingsManifest.json")
            .Select(entry => AppDefaults.NamesOf(entry).ToArray())
            .Where(names => _file.Value.Since.ContainsKey(names[0]))
            .SelectMany(names => names.Select(name => (Name: name, Since: _file.Value.Since[names[0]])))
            .ToDictionary(one => one.Name, one => one.Since, StringComparer.Ordinal);

    private sealed record VersionsFile(string Floor, string Latest, Dictionary<string, string?> Since, Dictionary<string, string> Until);
}
