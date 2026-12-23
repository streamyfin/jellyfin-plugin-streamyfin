using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.Streamyfin.Api;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// The trial on a real server calls every route as every kind of caller, from a table
/// (scripts/trial/routes.json). A route that is not in it is one nobody tries.
/// </summary>
public class TrialRouteTableTests
{
    [Fact]
    public void EveryRouteTheControllerServesHasARow() => Assert.Empty(Served().Except(Rows()));

    [Fact]
    public void EveryRowIsARouteTheControllerServes() => Assert.Empty(Rows().Except(Served()));

    private static IReadOnlyList<string> Served() =>
        typeof(StreamyfinController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .SelectMany(method => method.GetCustomAttributes<HttpMethodAttribute>())
            .Where(attribute => attribute.Template is not null)
            .SelectMany(attribute => attribute.HttpMethods, (attribute, verb) => Shape($"{verb} {attribute.Template}"))
            .Distinct()
            .ToList();

    private static IReadOnlyList<string> Rows()
    {
        using var table = JsonDocument.Parse(File.ReadAllText(Path.Combine(SourceTree.Root(), "scripts", "trial", "routes.json")));

        return table.RootElement.EnumerateArray()
            .Select(row => Shape(row.GetProperty("route").GetString()!))
            .Distinct()
            .ToList();
    }

    // The table names what goes into a path ({userId}), the controller names its parameter ({id}).
    private static string Shape(string route) => Regex.Replace(route, @"\{[^}]*\}", "{}");
}
