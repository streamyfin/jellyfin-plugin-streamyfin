using System;
using System.Threading.Tasks;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;
using MediaBrowser.Controller.Entities.Movies;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>Movie arrivals wait briefly for a removal, even when it comes afterwards.</summary>
public class ArrivalDelayTests
{
    [Fact]
    public void ARemovalAfterTheAdditionIsRecognizedBeforeTheMessageGoes()
    {
        var clock = new TestClock();
        var removed = new RemovedMedia();
        using var delay = new ArrivalDelay(clock, _ => throw new InvalidOperationException());
        var movie = new Movie { Path = "/movies/Example/new.mkv" };
        bool? result = null;
        delay.Add(() => { result = removed.Take(movie, clock.GetUtcNow().UtcDateTime); return Task.CompletedTask; });
        clock.Advance(TimeSpan.FromSeconds(30));
        removed.Remember(new Movie { Path = "/movies/Example/old.mkv" }, clock.GetUtcNow().UtcDateTime);
        Assert.Null(result);
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True(result);
    }

    [Fact]
    public async Task StoppingSendsWaitingMoviesOnce()
    {
        var clock = new TestClock();
        using var delay = new ArrivalDelay(clock, _ => throw new InvalidOperationException());
        var sent = 0;
        delay.Add(() => { sent++; return Task.CompletedTask; });
        await delay.SendAll();
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, sent);
    }

    [Fact]
    public async Task StoppingWaitsForAMovieAlreadyBeingSent()
    {
        var clock = new TestClock();
        using var delay = new ArrivalDelay(clock, _ => throw new InvalidOperationException());
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        delay.Add(() => sending.Task);
        clock.Advance(TimeSpan.FromMinutes(1));

        var stopping = delay.SendAll();
        Assert.False(stopping.IsCompleted);
        sending.SetResult();
        await stopping;
    }
}
