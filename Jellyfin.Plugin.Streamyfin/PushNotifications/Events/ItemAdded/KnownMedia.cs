using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;

// Current physical items, indexed by a location that identifies one movie or one episode.
// Unlike a permanent history, removals do not make a future re-add an update forever.
internal sealed class KnownMedia
{
    private readonly object _gate = new();
    private readonly Dictionary<string, HashSet<Guid>> _byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, string> _byId = [];

    internal void Initialize(Func<IEnumerable<BaseItem>> read)
    {
        lock (_gate)
        {
            foreach (var item in read())
            {
                Add(item);
            }
        }
    }

    internal bool Observe(BaseItem item)
    {
        lock (_gate)
        {
            var key = Key(item);
            var found = key is not null && _byKey.TryGetValue(key, out var ids) && ids.Any(id => id != item.Id);
            Add(item);
            return found;
        }
    }

    internal void Remove(BaseItem item)
    {
        lock (_gate)
        {
            Forget(item.Id);
        }
    }

    private void Add(BaseItem item)
    {
        if (item.Id == Guid.Empty || item.IsVirtualItem)
        {
            return;
        }

        var key = Key(item);
        Forget(item.Id);
        if (key is null)
        {
            return;
        }

        if (!_byKey.TryGetValue(key, out var ids))
        {
            _byKey[key] = ids = [];
        }

        ids.Add(item.Id);
        _byId[item.Id] = key;
    }

    private void Forget(Guid id)
    {
        if (_byId.Remove(id, out var key) && _byKey.TryGetValue(key, out var ids))
        {
            ids.Remove(id);
            if (ids.Count == 0)
            {
                _byKey.Remove(key);
            }
        }
    }

    private static string? Key(BaseItem item) => item switch
    {
        Movie movie => MediaIdentity.MovieFolder(movie),
        Episode { SeriesId: var series, ParentIndexNumber: { } season, IndexNumber: { } number } episode when series != Guid.Empty =>
            $"episode:{series:N}:{season}:{number}:{episode.IndexNumberEnd}",
        _ => null
    };
}
