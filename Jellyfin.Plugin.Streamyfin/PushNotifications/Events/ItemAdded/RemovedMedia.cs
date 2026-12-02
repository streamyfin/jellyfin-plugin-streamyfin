using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;

// Remembers removals briefly. A dedicated movie folder or a numbered episode in a
// season identifies what a replacement can safely be matched against.
internal sealed class RemovedMedia
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private readonly Dictionary<string, DateTime> _removed = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private DateTime _nextSweep = DateTime.MinValue;

    internal void Remember(BaseItem item, DateTime now)
    {
        var key = Key(item);
        if (key is null)
        {
            return;
        }

        lock (_gate)
        {
            if (now >= _nextSweep)
            {
                foreach (var old in _removed.Where(pair => now - pair.Value > Window).Select(pair => pair.Key).ToArray())
                {
                    _removed.Remove(old);
                }

                _nextSweep = now.AddMinutes(1);
            }

            _removed[key] = now;
        }
    }

    internal bool Take(BaseItem item, DateTime now)
    {
        var key = Key(item);
        if (key is null)
        {
            return false;
        }

        lock (_gate)
        {
            return _removed.Remove(key, out var removed) && now >= removed && now - removed <= Window;
        }
    }

    private static string? Key(BaseItem item) => item switch
    {
        Movie movie => MediaIdentity.MovieFolder(movie),
        Episode { SeasonId: var season, IndexNumber: { } number } episode when season != Guid.Empty =>
            $"episode:{season:N}:{number}:{episode.IndexNumberEnd}",
        _ => null
    };
}
