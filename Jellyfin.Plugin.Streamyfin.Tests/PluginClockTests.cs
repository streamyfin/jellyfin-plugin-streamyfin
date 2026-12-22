using System;
using System.Reflection;
using Jellyfin.Plugin.Streamyfin.Db;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// The plugin's database and what reads it run on one clock, the registered one.
/// </summary>
/// <remarks>
/// Creating the plugin sets its static instance, so it runs with no other test beside it.
/// </remarks>
[Collection(StaticLibrary.Name)]
public sealed class PluginClockTests : IDisposable
{
    private readonly string _directory = TestDirectory.Create();

    /// <summary>
    /// A device registers at the time the notifications are sent at: with two clocks, one that
    /// registers after a push could be removed by what Expo says about the device before it.
    /// </summary>
    [Fact]
    public void TheDatabaseRunsOnTheRegisteredClock()
    {
        var clock = new TestClock();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(DispatchProxy.Create<IXmlSerializer, Silent>());
        var paths = DispatchProxy.Create<IApplicationPaths, Silent>();
        ((Silent)(object)paths).Text = _directory;
        services.AddSingleton(paths);
        new PluginServiceRegistrator().RegisterServices(services, null!);

        // As Jellyfin creates it.
        using var provider = services.BuildServiceProvider();
        var plugin = ActivatorUtilities.CreateInstance<StreamyfinPlugin>(provider);
        var device = plugin.Database.AddDeviceToken(new DeviceToken { DeviceId = Guid.NewGuid(), Token = "token", UserId = Guid.NewGuid() });

        Assert.Same(clock, provider.GetRequiredService<TimeProvider>());
        Assert.Equal(clock.GetUtcNow().ToFileTime(), device.Timestamp);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        typeof(StreamyfinPlugin).GetProperty(nameof(StreamyfinPlugin.Instance))!.SetValue(null, null);
        TestDirectory.Delete(_directory);
    }

    /// <summary>
    /// Answers every text with one value, and nothing else.
    /// </summary>
    public class Silent : DispatchProxy
    {
        /// <summary>Gets or sets the answer.</summary>
        public string? Text { get; set; }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.ReturnType == typeof(string) ? Text : null;
    }
}
