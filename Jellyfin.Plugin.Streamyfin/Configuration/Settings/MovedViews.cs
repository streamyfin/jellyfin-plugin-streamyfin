using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Jellyfin.Plugin.Streamyfin.Configuration.Settings;

/// <summary>
/// The views Jellyfin 12 gave another id, which the settings naming a library still name by the former one
/// (#255).
/// </summary>
/// <remarks>
/// The id of the Live TV view, and of each account's Playlists view, is a digest of a key that held
/// the view's name until 12 and no longer does (jellyfin/jellyfin#17714). Jellyfin moves what it
/// stores itself and keeps no record of the former ids, so they are worked out again from the
/// former keys.
/// </remarks>
public static class MovedViews
{
    // What 10.11 called Live TV in the languages whose translation is another one on 12: Arabic,
    // Georgian, Mongolian, Thai and both Portuguese, whose capitals count.
    private static readonly string[] FormerLiveTvNames =
        ["التلفاز المباشر", "ცოცხალი TV", "Шууд", "ทีวีสด", "TV em Direto", "TV Em Direto"];

    /// <summary>
    /// Works out which id each former one became.
    /// </summary>
    /// <param name="idOf">Jellyfin's id for the key of a view.</param>
    /// <param name="liveTvPath">The folder of the Live TV view.</param>
    /// <param name="liveTvNames">What Jellyfin calls Live TV, in every language it knows.</param>
    /// <param name="playlistsFolder">The id of the folder that holds the playlists.</param>
    /// <param name="playlistsNames">What that folder is or was called.</param>
    /// <param name="users">The accounts, each with a Playlists view of its own.</param>
    /// <returns>The ids of 12, by the former ones.</returns>
    public static Dictionary<Guid, Guid> Between(
        Func<string, Guid> idOf,
        string liveTvPath,
        IEnumerable<string> liveTvNames,
        Guid playlistsFolder,
        IEnumerable<string> playlistsNames,
        IEnumerable<Guid> users)
    {
        ArgumentNullException.ThrowIfNull(idOf);
        ArgumentNullException.ThrowIfNull(playlistsNames);
        ArgumentNullException.ThrowIfNull(users);

        var moved = new Dictionary<Guid, Guid>();

        var liveTv = idOf(liveTvPath + "_namedview_livetv");
        foreach (var name in liveTvNames.Concat(FormerLiveTvNames))
        {
            moved[idOf(liveTvPath + "_namedview_" + name)] = liveTv;
        }

        var names = playlistsNames.ToArray();
        foreach (var user in users)
        {
            var owner = string.Create(CultureInfo.InvariantCulture, $"{user:N}{playlistsFolder:N}playlists");
            var playlists = idOf("38_namedview_" + owner);
            foreach (var name in names)
            {
                moved[idOf("38_namedview_" + name + owner)] = playlists;
            }
        }

        return moved;
    }

    /// <summary>
    /// Names the views to hide, and the one in the tab bar, by the ids they have now.
    /// </summary>
    /// <param name="settings">The server's, a group's or a person's settings.</param>
    /// <param name="moved">The ids of now, by the former ones.</param>
    /// <returns>Whether the settings changed.</returns>
    public static bool Follow(Settings? settings, IReadOnlyDictionary<Guid, Guid> moved)
    {
        ArgumentNullException.ThrowIfNull(moved);

        // Both, whether or not the first one changed.
        return FollowHidden(settings?.hiddenLibraries, moved) | FollowTab(settings?.tabBarLibrary, moved);
    }

    private static bool FollowHidden(Lockable<string[]>? hidden, IReadOnlyDictionary<Guid, Guid> moved)
    {
        if (hidden?.value is not { } stored)
        {
            return false;
        }

        var now = stored.Select(id => IdNow(id, moved)).ToArray();
        if (now.SequenceEqual(stored, StringComparer.Ordinal))
        {
            return false;
        }

        // Another array rather than this one changed: a request may be reading it.
        hidden.value = now.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return true;
    }

    private static bool FollowTab(Lockable<string>? tab, IReadOnlyDictionary<Guid, Guid> moved)
    {
        if (tab?.value is not { } stored || IdNow(stored, moved) is var now && now == stored)
        {
            return false;
        }

        tab.value = now;
        return true;
    }

    // Jellyfin and the app write an id with or without its dashes: it stays as it was written.
    private static string IdNow(string id, IReadOnlyDictionary<Guid, Guid> moved) =>
        Guid.TryParse(id, out var former) && moved.TryGetValue(former, out var current)
            ? current.ToString(id.Contains('-', StringComparison.Ordinal) ? "D" : "N", CultureInfo.InvariantCulture)
            : id;
}
