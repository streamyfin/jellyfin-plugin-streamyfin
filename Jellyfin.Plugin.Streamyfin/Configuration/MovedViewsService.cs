using System;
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
/// On every start rather than once: a backup made before the move can be restored after it, and
/// a former id is never one an administrator could pick on 12.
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
        // The build for 10.11 runs on 12 as well, so it is the server that is asked.
        if (applicationHost.ApplicationVersion.Major < 12 || StreamyfinPlugin.Instance is not { } plugin)
        {
            return Task.CompletedTask;
        }

        // Not fatal: a hosted service that throws stops the whole server.
        try
        {
            var folder = playlistManager.GetPlaylistsFolder();
            plugin.Settings.FollowMovedViews(MovedViews.Between(
                key => libraryManager.GetNewItemId(key, typeof(UserView)),
                Path.Combine(paths.InternalMetadataPath, "views", "livetv"),
                localization.GetLocalizationOptions().Select(option => localization.GetLocalizedString("HeaderLiveTV", option.Value)),
                folder?.Id ?? Guid.Empty,
                new[] { "Playlists", folder?.Name ?? "Playlists" }.Distinct(StringComparer.Ordinal),
                userManager.GetUsers().Select(user => user.Id)));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not look for hidden views that Jellyfin 12 gave another id. This is tried again on the next start");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
