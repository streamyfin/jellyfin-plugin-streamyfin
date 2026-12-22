using MediaBrowser.Controller.Entities;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;

/// <summary>
/// What Jellyfin knows of a new title: an id people wait by, and whether its metadata came.
/// </summary>
internal static class TitleMetadata
{
    /// <summary>
    /// Whether Jellyfin knows a title by its TMDB or TVDB id, the ids people wait by.
    /// </summary>
    /// <param name="title">The movie or the show.</param>
    /// <returns><c>true</c> when it has one.</returns>
    internal static bool HasId(BaseItem title) => AwaitedTitleAnnouncer.IdsOf(title) is not (null, null);

    /// <summary>
    /// Whether a title's metadata came: a refresh asked every provider and none failed, which
    /// stamps the title, or one of them brought its rating.
    /// </summary>
    /// <param name="title">The movie or the show, as the database has it.</param>
    /// <returns><c>true</c> when waiting longer would only make its message late.</returns>
    /// <remarks>
    /// Not read from the reason Jellyfin gives for an update: it says <c>MetadataDownload</c>
    /// when no provider answered too, for a title that comes with extras or for another version
    /// of a movie.
    /// </remarks>
    internal static bool Came(BaseItem title) =>
        title.DateLastRefreshed != default
        || !string.IsNullOrEmpty(title.OfficialRating)
        || !string.IsNullOrEmpty(title.CustomRating);
}
