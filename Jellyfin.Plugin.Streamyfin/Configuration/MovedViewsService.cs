using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Streamyfin.Configuration;

/// <summary>
/// Keeps Live TV and Playlists hidden on a server that moved to Jellyfin 12 (#255).
/// </summary>
/// <remarks>
/// On every start rather than once: a former id is never one an administrator could pick on 12.
/// A backup made before the move goes through <see cref="Moved"/> as well when it is restored.
/// </remarks>
public class MovedViewsService(
    IServerApplicationHost applicationHost,
    IServerApplicationPaths paths,
    ILibraryManager libraryManager,
    IPlaylistManager playlistManager,
    IUserManager userManager,
    ILocalizationManager localization,
    ILogger<MovedViewsService> logger) : IHostedService
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Not fatal: a hosted service that throws stops the whole server.
        try
        {
            StreamyfinPlugin.Instance?.Settings.FollowMovedViews(Moved());
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not replace the former ids of hidden views. This is tried again on the next start");
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Works out which views this server gave another id.
    /// </summary>
    /// <returns>The ids of now, by the former ones; none before Jellyfin 12, or when they cannot be worked out.</returns>
    public IReadOnlyDictionary<Guid, Guid> Moved()
    {
        // The build for 10.11 runs on 12 as well, so it is the server that is asked.
        if (applicationHost.ApplicationVersion.Major < 12)
        {
            return new Dictionary<Guid, Guid>();
        }

        try
        {
            var folder = playlistManager.GetPlaylistsFolder();
            return MovedViews.Between(
                key => libraryManager.GetNewItemId(key, typeof(UserView)),
                Path.Combine(paths.InternalMetadataPath, "views", "livetv"),
                localization.GetLocalizationOptions().Select(option => localization.GetLocalizedString("HeaderLiveTV", option.Value)),
                folder?.Id ?? Guid.Empty,
                new[] { "Playlists", folder?.Name ?? "Playlists" }.Distinct(StringComparer.Ordinal),
                userManager.GetUsers().Select(user => user.Id));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not look for hidden views that Jellyfin 12 gave another id. This is tried again on the next start");
            return new Dictionary<Guid, Guid>();
        }
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
