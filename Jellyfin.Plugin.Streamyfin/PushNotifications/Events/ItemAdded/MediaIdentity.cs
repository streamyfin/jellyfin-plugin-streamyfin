using System.IO;
using MediaBrowser.Controller.Entities.Movies;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;

// A mixed folder may hold different movies, so its path is not a movie identity.
internal static class MediaIdentity
{
    internal static string? MovieFolder(Movie movie) =>
        !movie.IsInMixedFolder && !string.IsNullOrEmpty(movie.Path)
            && Path.GetDirectoryName(movie.Path) is { Length: > 0 } folder
                ? "movie:" + folder
                : null;
}
