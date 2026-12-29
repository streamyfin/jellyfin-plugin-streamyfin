using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.Streamyfin.Configuration;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Db;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller.Events.Updates;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Model.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// The events about the server itself reach whoever the Targeting tab sends them to, from
/// Jellyfin's event to what Expo receives, also when the server has them off.
/// </summary>
/// <remarks>
/// Creating the plugin sets its static instance, so it runs with no other test beside it.
/// </remarks>
[Collection(StaticLibrary.Name)]
public sealed class TargetedAdminEventsTests : IDisposable
{
    private const string AlicesPhone = "ExponentPushToken[alice]";

    private readonly string _directory = TestDirectory.Create();
    private readonly string _unique = Guid.NewGuid().ToString("N");
    private readonly StreamyfinPlugin _plugin;
    private readonly NotificationHelper _helper;
    private readonly Expo _expo = new();
    private readonly User _alice = Somebody("alice");
    private readonly User _admin = Somebody("admin");

    /// <summary>
    /// Initializes a new instance of the <see cref="TargetedAdminEventsTests"/> class.
    /// </summary>
    public TargetedAdminEventsTests()
    {
        _admin.SetPermission(Jellyfin.Database.Implementations.Enums.PermissionKind.IsAdministrator, true);
        _plugin = new StreamyfinPlugin(
            Proxy<IApplicationPaths>((_, _) => _directory),
            Proxy<IXmlSerializer>((_, _) => new PluginConfiguration()),
            NullLoggerFactory.Instance);

        // Off for everybody: they are on unless somebody turns them off.
        var config = _plugin.Settings.Current;
        config.notifications = new Notifications
        {
            SignInFailed = new NotificationConfiguration { Enabled = false },
            TaskFailed = new NotificationConfiguration { Enabled = false },
            PluginChanged = new NotificationConfiguration { Enabled = false }
        };
        _plugin.Settings.Save(config);
        _helper = new NotificationHelper(
            null,
            Proxy<IUserManager>((method, args) => method == nameof(IUserManager.GetUserById)
                ? new[] { _alice, _admin }.FirstOrDefault(user => user.Id.Equals(args[0]))
                : null),
            new SerializationHelper(),
            new Factory(_expo),
            ExpoRetry.Immediate);

        Device(_alice, AlicesPhone);
        Device(_admin, "ExponentPushToken[admin]");
    }

    /// <summary>
    /// Off for everybody and on for Alice, who is no administrator: she is told, and only she.
    /// </summary>
    /// <param name="eventKey">The event.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("signInFailed")]
    [InlineData("taskFailed")]
    [InlineData("pluginChanged")]
    public async Task AnEventOffOnTheServerStillReachesWhoAskedForIt(string eventKey)
    {
        AliceSays(eventKey, true);

        await Raise(eventKey);

        var sent = await _expo.First(TimeSpan.FromSeconds(10));
        Assert.Contains(AlicesPhone, sent, StringComparison.Ordinal);
        Assert.Contains(_unique, sent, StringComparison.Ordinal);
        Assert.DoesNotContain("ExponentPushToken[admin]", string.Concat(_expo.Sent), StringComparison.Ordinal);
    }

    /// <summary>
    /// Off for everybody, and asked for by nobody or turned down: nothing is written, and the
    /// event does not use up its wait.
    /// </summary>
    /// <param name="eventKey">The event.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("signInFailed")]
    [InlineData("taskFailed")]
    [InlineData("pluginChanged")]
    public async Task AnEventNobodyWantsGoesNowhere(string eventKey)
    {
        AliceSays(eventKey, false);
        await Raise(eventKey);
        Assert.Empty(_expo.Sent);

        // The same event again, once somebody asked for it: the first one held nothing back.
        AliceSays(eventKey, true);
        await Raise(eventKey);
        Assert.Contains(AlicesPhone, await _expo.First(TimeSpan.FromSeconds(10)), StringComparison.Ordinal);
    }

    /// <summary>
    /// A machine trying passwords gets there at every one: while the event waits, the targeting is
    /// not read again. Its table is gone after the first one, so a read would throw.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ARefusedSignInThatWaitsDoesNotReadTheTargeting()
    {
        var config = _plugin.Settings.Current;
        config.notifications!.SignInFailed = new NotificationConfiguration { Enabled = true };
        _plugin.Settings.Save(config);
        await Raise("signInFailed");
        await _expo.First(TimeSpan.FromSeconds(10));

        await using (var database = new SqliteConnection($"Data Source={Directory.GetFiles(_directory, "streamyfin.db", SearchOption.AllDirectories).Single()}"))
        {
            await database.OpenAsync();
            await using var drop = database.CreateCommand();
            drop.CommandText = "DROP TABLE SettingsGroupMembers; DROP TABLE SettingsGroups;";
            await drop.ExecuteNonQueryAsync();
        }

        Assert.Throws<SqliteException>(() => _plugin.Database.NotificationLevels());
        await Raise("signInFailed");

        Assert.Single(_expo.Sent);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        typeof(StreamyfinPlugin).GetProperty(nameof(StreamyfinPlugin.Instance))!.SetValue(null, null);
        TestDirectory.Delete(_directory);
    }

    // The event as Jellyfin raises it, about something no other test names: the waits are static.
    private async Task Raise(string eventKey)
    {
        var localization = new LocalizationHelper(null, null);
        switch (eventKey)
        {
            case "signInFailed":
                await new SignInFailedEvent(NullLoggerFactory.Instance, localization, null!, _helper).Tell(_unique, null, known: true);
                break;
            case "pluginChanged":
                await new PluginChangedEvent(Proxy<IPluginManager>((_, _) => null), NullLoggerFactory.Instance, localization, null!, _helper)
                    .OnEvent(new PluginUninstalledEventArgs(new PluginInfo(_unique, new Version(1, 0), string.Empty, Guid.NewGuid(), true)));
                break;
            case "taskFailed":
                EventHandler<TaskCompletionEventArgs>? completed = null;
                var tasks = Proxy<ITaskManager>((method, args) =>
                {
                    completed = method == "add_TaskCompleted" ? (EventHandler<TaskCompletionEventArgs>)args[0]! : completed;
                    return null;
                });
                await new TaskFailedService(tasks, NullLoggerFactory.Instance, localization, null!, _helper).StartAsync(CancellationToken.None);
                completed!(tasks, new TaskCompletionEventArgs(Proxy<IScheduledTaskWorker>((_, _) => null), new TaskResult { Name = _unique, Key = _unique, Status = TaskCompletionStatus.Failed }));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(eventKey), eventKey, "not raised here");
        }
    }

    private void AliceSays(string eventKey, bool enabled) => _plugin.Database.SaveUserSettingsOverride(
        _alice.Id,
        "{}",
        JsonSerializer.Serialize(new Dictionary<string, object> { [eventKey] = new { enabled } }));

    private void Device(User user, string token) => _plugin.Database.AddDeviceToken(new DeviceToken
    {
        Token = token,
        DeviceId = Guid.NewGuid(),
        UserId = user.Id,
        Language = "en"
    });

    private static User Somebody(string name)
    {
        var user = new User(name, "Default", "Default") { Id = Guid.NewGuid() };
        user.AddDefaultPermissions();
        user.AddDefaultPreferences();
        return user;
    }

    private static T Proxy<T>(Func<string, object?[], object?> answer)
        where T : class
    {
        var proxy = DispatchProxy.Create<T, Answers>();
        ((Answers)(object)proxy).Answer = answer;
        return proxy;
    }

    /// <summary>Answers every call of an interface with one function.</summary>
    public class Answers : DispatchProxy
    {
        /// <summary>Gets or sets what answers, from the method's name and its arguments.</summary>
        public Func<string, object?[], object?>? Answer { get; set; }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            Answer?.Invoke(targetMethod!.Name, args ?? []);
    }

    // Keeps what it is sent, and takes it as Expo does.
    private sealed class Expo : HttpMessageHandler
    {
        private readonly TaskCompletionSource<string> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentQueue<string> Sent { get; } = new();

        public Task<string> First(TimeSpan wait) => _first.Task.WaitAsync(wait);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Sent.Enqueue(body);
            _first.TrySetResult(body);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":[{"status":"ok","id":"1"}]}""", Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
