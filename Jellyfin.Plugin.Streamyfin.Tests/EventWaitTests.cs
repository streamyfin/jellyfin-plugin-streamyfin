using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// How long two of the same event wait, as the events do it rather than as the tabs say it.
/// </summary>
public class EventWaitTests
{
    private readonly TestClock _clock = new();

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The same event is held back until its wait is over, counted from the one that was sent:
    /// one held back does not start the wait again.
    /// </summary>
    [Fact]
    public void TheSameEventWaitsAndNoLonger()
    {
        var key = $"test-twice-{Guid.NewGuid()}";
        var probe = new Probe(_clock, TimeSpan.FromMinutes(5));

        Assert.False(probe.Seen(key));

        _clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        Assert.True(probe.Seen(key));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(probe.Seen(key));
        Assert.True(probe.Seen(key));
    }

    /// <summary>
    /// An event waits what the Notifications tab says when nothing sets a wait, read from the
    /// same attribute. One whose block is missing from the configuration does too, where the
    /// session and playback events threw instead and the notification was lost.
    /// </summary>
    [Theory]
    [InlineData(typeof(SessionStartEvent), "sessionStarted")]
    [InlineData(typeof(PlaybackStartEvent), "playbackStarted")]
    [InlineData(typeof(TaskFailedService), "taskFailed")]
    [InlineData(typeof(PluginChangedEvent), "pluginChanged")]
    [InlineData(typeof(SignInFailedEvent), "signInFailed")]
    public void AnEventWaitsWhatItsAttributeSays(Type eventType, string eventKey)
    {
        // Built without its services: the wait only reads the configuration, and with no
        // plugin loaded there is none, as on a server whose configuration has no block for it.
        var built = (BaseEvent)RuntimeHelpers.GetUninitializedObject(eventType);

        Assert.Equal(TimeSpan.FromSeconds(RecentEventWaitAttribute.SecondsFor(eventKey)), built.WaitNow);
    }

    /// <summary>
    /// Each event reads its own block, and a wait set there wins over the default, made
    /// positive as the events always made it. Every event has a different wait here, so one
    /// reading another's block, or another's default, cannot pass.
    /// </summary>
    [Theory]
    [InlineData(typeof(SessionStartEvent), 11)]
    [InlineData(typeof(PlaybackStartEvent), 12)]
    [InlineData(typeof(TaskFailedService), 13)]
    [InlineData(typeof(PluginChangedEvent), 14)]
    [InlineData(typeof(SignInFailedEvent), 15)]
    public void AnEventReadsItsOwnWait(Type eventType, double seconds)
    {
        var notifications = new Notifications
        {
            SessionStarted = new NotificationConfiguration { RecentEventThreshold = 11 },
            PlaybackStarted = new NotificationConfiguration { RecentEventThreshold = 12 },
            TaskFailed = new NotificationConfiguration { RecentEventThreshold = 13 },
            PluginChanged = new NotificationConfiguration { RecentEventThreshold = 14 },
            SignInFailed = new NotificationConfiguration { RecentEventThreshold = -15 }
        };
        var waitIn = eventType.GetMethod("WaitIn", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;

        Assert.Equal(TimeSpan.FromSeconds(seconds), (TimeSpan)waitIn.Invoke(null, [notifications])!);
    }

    /// <summary>
    /// The longest wait the server stores is one every event that waits can still count, and
    /// one second more is refused.
    /// </summary>
    /// <remarks>
    /// One second more no longer fits in a <see cref="TimeSpan"/>: the event would throw while
    /// working out its wait, and the notification would be lost.
    /// </remarks>
    [Theory]
    [InlineData(typeof(SessionStartEvent))]
    [InlineData(typeof(PlaybackStartEvent))]
    [InlineData(typeof(TaskFailedService))]
    [InlineData(typeof(PluginChangedEvent))]
    [InlineData(typeof(SignInFailedEvent))]
    public void TheLongestWaitStoredIsOneAnEventCanCount(Type eventType)
    {
        static Notifications Waiting(double seconds) => new()
        {
            SessionStarted = new NotificationConfiguration { RecentEventThreshold = seconds },
            PlaybackStarted = new NotificationConfiguration { RecentEventThreshold = seconds },
            TaskFailed = new NotificationConfiguration { RecentEventThreshold = seconds },
            PluginChanged = new NotificationConfiguration { RecentEventThreshold = seconds },
            SignInFailed = new NotificationConfiguration { RecentEventThreshold = seconds }
        };
        var longest = Waiting(NotificationsValidation.LongestWait);
        var waitIn = eventType.GetMethod("WaitIn", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;

        Assert.Null(NotificationsValidation.Check(longest));
        Assert.Equal(TimeSpan.FromSeconds(NotificationsValidation.LongestWait), (TimeSpan)waitIn.Invoke(null, [longest])!);
        Assert.NotNull(NotificationsValidation.Check(Waiting(NotificationsValidation.LongestWait + 1)));
    }

    /// <summary>
    /// A wait as long as the server can count does not stop every other event's cleanup.
    /// </summary>
    /// <remarks>
    /// Its wait plus the cleanup's margin overflowed, and the cleanup that any of the five
    /// events runs first threw, so none of them notified until the server restarted.
    /// </remarks>
    [Fact]
    public void ACleanupCopesWithTheLongestWait()
    {
        var key = $"test-longest-{Guid.NewGuid()}";
        BaseEvent.RecentEvents[key] = (Now - TimeSpan.FromDays(1), TimeSpan.MaxValue);

        new Probe(_clock, TimeSpan.FromSeconds(5)).Cleanup();

        Assert.True(BaseEvent.RecentEvents.ContainsKey(key));
    }

    /// <summary>
    /// What one event still waits for survives another event's cleanup.
    /// </summary>
    /// <remarks>
    /// The cleanup used the wait of the event that ran it, so a refused sign in told to wait
    /// an hour was forgotten by the next session start after five minutes, and notified again.
    /// </remarks>
    [Fact]
    public void ACleanupKeepsWhatAnotherEventStillWaitsFor()
    {
        var key = $"test-long-{Guid.NewGuid()}";
        BaseEvent.RecentEvents[key] = (Now - TimeSpan.FromMinutes(7), TimeSpan.FromHours(1));

        new Probe(_clock, TimeSpan.FromSeconds(5)).Cleanup();

        Assert.True(new Probe(_clock, TimeSpan.FromHours(1)).Seen(key));
    }

    /// <summary>
    /// A wait raised after an event was sent covers that event too: the cleanup keeps it, and
    /// the next one waits for the new wait.
    /// </summary>
    /// <remarks>
    /// Found by CodeRabbit on #292. The cleanup forgot an entry at the wait it was sent under, so
    /// raising five seconds to an hour let the same event notify again about five minutes later.
    /// </remarks>
    [Fact]
    public void ACleanupKeepsWhatARaisedWaitStillCovers()
    {
        var key = $"test-raised-{Guid.NewGuid()}";
        BaseEvent.RecentEvents[key] = (Now - TimeSpan.FromMinutes(7), TimeSpan.FromSeconds(5));

        new Probe(_clock, TimeSpan.FromHours(1), longest: TimeSpan.FromHours(1)).Cleanup();

        Assert.True(new Probe(_clock, TimeSpan.FromHours(1)).Seen(key));
    }

    /// <summary>
    /// The longest wait in force is the longest of the five events that wait, each as the
    /// server sets it or its own default, made positive as the events make it. A wait on an
    /// event that never waits does not count.
    /// </summary>
    [Fact]
    public void TheLongestWaitInForceIsReadFromTheEventsThatWait()
    {
        Assert.Equal(RecentEventWaitAttribute.SignInFailed, RecentEventWaitAttribute.LongestIn(null));
        Assert.Equal(3600, RecentEventWaitAttribute.LongestIn(new Notifications
        {
            SessionStarted = new NotificationConfiguration { RecentEventThreshold = -3600 },
            ItemAdded = new ItemAddedNotificationConfiguration { RecentEventThreshold = 99999 }
        }));
        Assert.Equal(RecentEventWaitAttribute.SignInFailed, RecentEventWaitAttribute.LongestIn(new Notifications
        {
            ItemAdded = new ItemAddedNotificationConfiguration { RecentEventThreshold = 99999 }
        }));
    }

    /// <summary>
    /// An entry past its own wait and the cleanup's margin goes.
    /// </summary>
    [Fact]
    public void ACleanupForgetsWhatNobodyWaitsForAnyMore()
    {
        var key = $"test-old-{Guid.NewGuid()}";
        BaseEvent.RecentEvents[key] = (Now - TimeSpan.FromMinutes(11), TimeSpan.FromMinutes(5));

        new Probe(_clock, TimeSpan.FromSeconds(5)).Cleanup();

        Assert.False(BaseEvent.RecentEvents.ContainsKey(key));
    }

    /// <summary>
    /// The events that say how long they wait are the five the Notifications tab offers a wait
    /// on: a sixth would have no field there, and nothing would check its wait.
    /// </summary>
    [Fact]
    public void TheEventsThatWaitAreTheOnesTheTabOffersAWaitOn()
    {
        var waiting = typeof(BaseEvent).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(BaseEvent)) && !type.IsAbstract)
            .Where(type => type.GetMethod("GetRecentEventThreshold", BindingFlags.Instance | BindingFlags.NonPublic)!.DeclaringType == type)
            .OrderBy(type => type.Name)
            .ToList();

        Assert.Equal(
            [nameof(PlaybackStartEvent), nameof(PluginChangedEvent), nameof(SessionStartEvent), nameof(SignInFailedEvent), nameof(TaskFailedService)],
            waiting.Select(type => type.Name));

        // Each block gets a wait of its own, so the wait an event reads names the block it
        // reads it from: every block that offers a wait is read, each by one event.
        var blocks = typeof(Notifications).GetProperties()
            .Where(property => property.GetCustomAttribute<RecentEventWaitAttribute>() is not null)
            .ToList();
        var notifications = new Notifications();
        for (var i = 0; i < blocks.Count; i++)
        {
            blocks[i].SetValue(notifications, new NotificationConfiguration { RecentEventThreshold = 101 + i });
        }

        var read = waiting.ToDictionary(
            type => type.Name,
            type => blocks[(int)((TimeSpan)type.GetMethod("WaitIn", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [notifications])!).TotalSeconds - 101].Name);

        Assert.Equal(
            new Dictionary<string, string>
            {
                [nameof(PlaybackStartEvent)] = nameof(Notifications.PlaybackStarted),
                [nameof(PluginChangedEvent)] = nameof(Notifications.PluginChanged),
                [nameof(SessionStartEvent)] = nameof(Notifications.SessionStarted),
                [nameof(SignInFailedEvent)] = nameof(Notifications.SignInFailed),
                [nameof(TaskFailedService)] = nameof(Notifications.TaskFailed),
            },
            read);
        Assert.Equal(blocks.Count, read.Values.Distinct().Count());
    }

    /// <summary>
    /// An event that does not say how long it waits has no wait to give: one that waited
    /// anyway waited 5 seconds, with no field on the tab and nothing checked.
    /// </summary>
    [Theory]
    [InlineData(typeof(UserLockedOutEvent))]
    [InlineData(typeof(ItemAddedService))]
    public void AnEventThatSaysNoWaitHasNone(Type eventType)
    {
        var built = (BaseEvent)RuntimeHelpers.GetUninitializedObject(eventType);

        Assert.Throws<InvalidOperationException>(() => built.WaitNow);
    }

    /// <summary>
    /// The five events run the cleanup first, and it reads every remembered event: it runs at
    /// most once a minute, so a burst of refused sign ins does not pay for a full pass each.
    /// </summary>
    [Fact]
    public void TheCleanupRunsAtMostOnceAMinute()
    {
        // Its own due time, so the plugin's, which every other test's events share, is left alone.
        long due = 0;
        var start = Environment.TickCount64;

        Assert.True(BaseEvent.ClaimCleanup(ref due, start));
        Assert.False(BaseEvent.ClaimCleanup(ref due, start + 59_000));
        Assert.True(BaseEvent.ClaimCleanup(ref due, start + 60_000));
    }

    /// <summary>
    /// An event that read the clock just before another claimed the cleanup does not claim it
    /// again in the same minute.
    /// </summary>
    [Fact]
    public void AStaleSampleDoesNotClaimTheCleanupAgain()
    {
        long due = 0;
        var start = Environment.TickCount64;

        Assert.True(BaseEvent.ClaimCleanup(ref due, start));
        Assert.False(BaseEvent.ClaimCleanup(ref due, start - 1));
    }

    private sealed class Probe(TimeProvider clock, TimeSpan wait, TimeSpan? longest = null) : BaseEvent(
        Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
        new LocalizationHelper(null, null),
        null!,
        null!,
        clock)
    {
        public bool Seen(string key) => HasRecentlyProcessed(key);

        public void Cleanup() => CleanupOldEntries();

        protected override TimeSpan GetRecentEventThreshold() => wait;

        // None by default, so a test sees each entry's own wait unless it raises one.
        protected override TimeSpan LongestWaitInForce() => longest ?? TimeSpan.Zero;
    }
}
