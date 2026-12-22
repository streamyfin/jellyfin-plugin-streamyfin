using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Streamyfin.Db;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// When the hourly task asks Expo what became of a push, and when it stops asking.
/// </summary>
public sealed class ExpoReceiptTaskTests : IDisposable
{
    private readonly string _directory = TestDirectory.Create();
    private readonly TestClock _clock = new();
    private readonly PluginDatabase _db;
    private readonly Expo _expo = new();
    private readonly ExpoReceiptTask _task;
    private readonly Guid _device = Guid.NewGuid();

    /// <summary>
    /// Initializes a new instance of the <see cref="ExpoReceiptTaskTests"/> class: a device
    /// registered, and a push sent to it a minute later.
    /// </summary>
    public ExpoReceiptTaskTests()
    {
        _db = new PluginDatabase(_directory, time: _clock);
        var helper = new NotificationHelper(null, null, new SerializationHelper(), new Factory(_expo), ExpoRetry.Immediate, time: _clock);
        _task = new ExpoReceiptTask(helper, NullLoggerFactory.Instance, _clock);

        _db.AddDeviceToken(new DeviceToken { DeviceId = _device, Token = "ExponentPushToken[a]", UserId = Guid.NewGuid() });
        _clock.Advance(TimeSpan.FromMinutes(1));
        _db.AddExpoReceipts([("ticket", "ExponentPushToken[a]")], _clock.GetUtcNow().UtcDateTime);
    }

    /// <summary>
    /// Expo is asked once a push is fifteen minutes old, not before, and a device it reports as
    /// gone is forgotten.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task APushIsAskedAboutAfterFifteenMinutes()
    {
        _clock.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
        await _task.Collect(_db, null, CancellationToken.None);

        Assert.Equal(0, _expo.Calls);
        Assert.NotNull(_db.GetDeviceTokenForDeviceId(_device));

        _clock.Advance(TimeSpan.FromSeconds(1));
        await _task.Collect(_db, null, CancellationToken.None);

        Assert.Equal(1, _expo.Calls);
        Assert.Null(_db.GetDeviceTokenForDeviceId(_device));
        Assert.Empty(_db.GetExpoReceiptsSentBefore(DateTime.MaxValue, 10));
    }

    /// <summary>
    /// A push a day old is dropped without asking: Expo no longer keeps its receipt.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task APushADayOldIsDroppedWithoutAsking()
    {
        _clock.Advance(TimeSpan.FromHours(24));
        await _task.Collect(_db, null, CancellationToken.None);

        Assert.Equal(0, _expo.Calls);
        Assert.Empty(_db.GetExpoReceiptsSentBefore(DateTime.MaxValue, 10));
        Assert.NotNull(_db.GetDeviceTokenForDeviceId(_device));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _expo.Dispose();
        TestDirectory.Delete(_directory);
    }

    // Expo, saying the one device is gone.
    private sealed class Expo : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"data":{"ticket":{"status":"error","details":{"error":"DeviceNotRegistered"}}}}""",
                    Encoding.UTF8,
                    "application/json")
            });
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
