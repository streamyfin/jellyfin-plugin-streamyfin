using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// The libraries the zip ships beside the plugin, which the build copies next to it from the
/// restored packages.
/// </summary>
/// <remarks>
/// Jellyfin loads every DLL in the plugin's folder. The zip shipped Json.NET Schema, which nothing
/// in the plugin calls, published under the AGPL-3.0 or a commercial license (#244).
/// </remarks>
public class PackagedLibrariesTests
{
    // The tests' build folder and the plugin's differ by the project's name alone, with
    // --artifacts-path too.
    private static readonly string _built = AppContext.BaseDirectory
        .Replace("Jellyfin.Plugin.Streamyfin.Tests", "Jellyfin.Plugin.Streamyfin", StringComparison.Ordinal);

    private static List<string> References(string dll)
    {
        using var stream = File.OpenRead(dll);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        return metadata.AssemblyReferences
            .Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))
            .ToList();
    }

    /// <summary>
    /// The zip ships the libraries Jellyfin does not have, and each of them is one the plugin
    /// uses, itself or through another of them.
    /// </summary>
    [Fact]
    public void TheZipShipsTheLibrariesThePluginUsesAndNoOther()
    {
        var plugin = Path.Combine(_built, "Jellyfin.Plugin.Streamyfin.dll");
        // In the folders too, as the zip takes them, where only the translations belong.
        var shipped = Directory.EnumerateFiles(_built, "*.dll", SearchOption.AllDirectories)
            .Where(dll => dll != plugin && !dll.EndsWith(".resources.dll", StringComparison.Ordinal))
            .ToDictionary(dll => Path.GetFileNameWithoutExtension(dll), StringComparer.OrdinalIgnoreCase);

        var used = new SortedSet<string>(StringComparer.Ordinal);
        var next = new Queue<string>(References(plugin));
        while (next.TryDequeue(out var name))
        {
            if (shipped.TryGetValue(name, out var library) && used.Add(name))
            {
                References(library).ForEach(next.Enqueue);
            }
        }

        Assert.Equal(["NJsonSchema", "NJsonSchema.Annotations", "Namotion.Reflection", "YamlDotNet"], used);
        Assert.Equal(used, shipped.Keys.Order(StringComparer.Ordinal));
    }
}
