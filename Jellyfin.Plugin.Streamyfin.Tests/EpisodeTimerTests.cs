using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;
using MediaBrowser.Controller.Entities.TV;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// The countdown that gathers the episodes of a season before one notification names them.
/// </summary>
/// <remarks>
/// Its callback runs on a <see cref="System.Threading.Timer"/>, where an exception nobody
/// catches ends the whole server's process: a season whose series no longer resolves threw
/// there. And the callback reads the episodes while the library scan may still add some.
/// </remarks>
public class EpisodeTimerTests
{
    /// <summary>
    /// A callback that throws is handed to the countdown's failure callback, not to the timer.
    /// </summary>
    [Fact]
    public void ACallbackThatThrowsIsReportedRatherThanThrown()
    {
        var failures = new List<Exception>();
        var timer = new EpisodeTimer([], _ => throw new InvalidOperationException("the series is gone"), failures.Add);

        timer.Fire(null);

        Assert.Equal("the series is gone", Assert.Single(failures).Message);
    }

    /// <summary>
    /// The batch is told a minute after its last episode, once, and says when it began.
    /// </summary>
    [Fact]
    public void TheMinuteStartsAgainWithEachEpisode()
    {
        var clock = new TestClock();
        var began = clock.GetUtcNow().UtcDateTime;
        var told = 0;
        var timer = new EpisodeTimer([], _ => told++, _ => { }, clock);

        timer.Add(new Episode { Id = Guid.NewGuid() });
        clock.Advance(TimeSpan.FromSeconds(59));
        timer.Add(new Episode { Id = Guid.NewGuid() });
        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(0, told);

        clock.Advance(TimeSpan.FromSeconds(1));
        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(1, told);
        Assert.Equal(began, timer.Began);
    }

    /// <summary>
    /// Every episode added while the batch closes is in it or refused, never lost.
    /// </summary>
    [Fact]
    public async Task EpisodesAddedWhileTheBatchClosesAreInItOrRefused()
    {
        var timer = new EpisodeTimer([], _ => { }, _ => { });
        var taken = 0;

        var closing = Task.Run(() =>
        {
            SpinWait.SpinUntil(() => Volatile.Read(ref taken) > 200);
            return timer.Close();
        });

        Parallel.For(0, 4, _ =>
        {
            for (var i = 0; i < 500; i++)
            {
                if (timer.Add(new Episode { Id = Guid.NewGuid() }))
                {
                    Interlocked.Increment(ref taken);
                }
            }
        });

        Assert.Equal(taken, (await closing).Count);
    }

    /// <summary>
    /// A batch whose message is being written takes no other episode: the one that comes then
    /// starts the next batch. Taken, it put the batch back among those waiting, and people heard
    /// of the same episodes a second time a minute later.
    /// </summary>
    [Fact]
    public void AClosedBatchTakesNoOtherEpisode()
    {
        var timer = new EpisodeTimer([], _ => { }, _ => { });
        var first = new Episode { Id = Guid.NewGuid() };

        Assert.True(timer.Add(first));
        Assert.Equal(first.Id, Assert.Single(timer.Close()).Id);
        Assert.False(timer.Add(new Episode { Id = Guid.NewGuid() }));
        Assert.Empty(timer.Close());
    }
}
