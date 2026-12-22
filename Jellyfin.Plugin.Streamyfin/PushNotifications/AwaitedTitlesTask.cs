using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications;

/// <summary>
/// Tells people about the titles they waited for that arrived before they could be told: during
/// a pause of their notifications (#225), or before the title's metadata said whether their
/// parental control lets them open it (#361).
/// </summary>
public class AwaitedTitlesTask : IScheduledTask
{
    private readonly AwaitedTitleAnnouncer _announcer;
    private readonly ILogger<AwaitedTitlesTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="AwaitedTitlesTask"/> class.
    /// </summary>
    /// <param name="announcer">Settles what was held back.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public AwaitedTitlesTask(AwaitedTitleAnnouncer announcer, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _announcer = announcer;
        _logger = loggerFactory.CreateLogger<AwaitedTitlesTask>();
    }

    /// <inheritdoc />
    public string Name => "Streamyfin awaited titles";

    /// <inheritdoc />
    public string Key => "Jellyfin.Plugin.Streamyfin.AwaitedTitles";

    /// <inheritdoc />
    public string Description =>
        "Tells people about the titles they waited for that arrived while their notifications were paused, or before Jellyfin knew whether their parental control lets them open it, and forgets, a little over a day later, who was told about which title.";

    /// <inheritdoc />
    public string Category => "Streamyfin";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromMinutes(15).Ticks
        }
    ];

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);

        var told = await _announcer.SettleHeld().ConfigureAwait(false);
        _announcer.ForgetTold();

        if (told > 0)
        {
            _logger.LogInformation("Told {Count} person(s) about a title that arrived before they could be told", told);
        }

        progress.Report(100);
    }
}
