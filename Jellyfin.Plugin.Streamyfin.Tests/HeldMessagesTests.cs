using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// A new item message held until Jellyfin brought its title's metadata, and the copy of the
/// accounts with parental control held longer, and dropped when they never come (#296, #299).
/// </summary>
public sealed class HeldMessagesTests : IDisposable
{
    private const string HeldBack = "waits for it before it goes to 1 account(s) with parental control";
    private const string NotSent = "was not sent to 1 account(s) with parental control";

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Minute = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TenMinutes = TimeSpan.FromSeconds(600);

    private readonly TestClock _clock = new();

    // What Jellyfin's database holds, by id: the queue reads a title there at each look.
    private readonly Dictionary<Guid, BaseItem> _database = [];
    private readonly List<(Guid Title, Recipients To)> _sent = [];
    private readonly List<IReadOnlyList<BaseItem>> _about = [];
    private readonly List<Guid> _gone = [];
    private readonly List<Exception> _failures = [];
    private readonly RecordingLogger<HeldMessages> _log = new();
    private readonly HeldMessages _held;

    // How many accounts with parental control have a device.
    private int _parental = 1;

    // Whether somebody waits for a title of this kind, or was told about one lately.
    private bool _mayLeaveOut;

    // Runs once, right after the next read: what Jellyfin does while the queue looks.
    private Action? _afterRead;

    // How many times the queue asked the database for an item.
    private int _reads;

    // A title the database fails to read, and how many times it did.
    private Guid _broken;
    private int _failedReads;

    // Whether counting the accounts with parental control fails.
    private bool _countFails;

    public HeldMessagesTests() => _held = Restart();

    public void Dispose() => _held.Dispose();

    // The queue a server that starts makes, on the same database and the same clock.
    private HeldMessages Restart() =>
        new(
            _clock,
            Read,
            () => _countFails ? throw new InvalidOperationException("database is locked") : _parental,
            _log,
            _failures.Add);

    private BaseItem? Read(Guid id)
    {
        // Jellyfin's own read throws on an empty id, so the queue must never ask for one.
        if (id == _broken)
        {
            _failedReads++;
            throw new InvalidOperationException("database is locked");
        }

        _reads++;
        var found = _database.GetValueOrDefault(id);
        var then = _afterRead;
        _afterRead = null;
        then?.Invoke();
        return found;
    }

    // A movie Jellyfin just added, as its database has it.
    private Movie NewMovie(string? rating = null)
    {
        var movie = new Movie { Id = Guid.NewGuid(), OfficialRating = rating };
        _database[movie.Id] = movie;
        _held.Arrived(movie.Id);
        return movie;
    }

    // A title Jellyfin's database holds, which the queue did not see arrive.
    private T AlreadyThere<T>(T title)
        where T : BaseItem
    {
        title.Id = Guid.NewGuid();
        _database[title.Id] = title;
        return title;
    }

    // Jellyfin's refresh saved the title with its rating, then raised ItemUpdated.
    private void Rate(BaseItem title, string rating = "PG-13")
    {
        title.OfficialRating = rating;
        _held.Updated(title.Id);
    }

    // The message enters the queue as its minute ends, not looked at yet.
    private Task Enter(
        BaseItem title,
        TimeSpan? metadataWait = null,
        TimeSpan? ratingWait = null,
        Func<IReadOnlyList<BaseItem>, Recipients, Task>? send = null,
        IEnumerable<BaseItem>? episodes = null,
        HeldMessages? on = null) =>
        (on ?? _held).Add(
            title.Id,
            [.. (episodes ?? []).Select(episode => episode.Id)],
            metadataWait ?? Minute,
            ratingWait ?? TenMinutes,
            mayLeaveSomebodyOut: _ => _mayLeaveOut,
            send: send ?? ((titles, to) =>
            {
                _about.Add(titles);
                _sent.Add((titles[0].Id, to));
                return Task.CompletedTask;
            }),
            gone: () => _gone.Add(title.Id));

    // The same, then the timer's first look at it.
    private void Add(
        BaseItem title,
        TimeSpan? metadataWait = null,
        TimeSpan? ratingWait = null,
        Func<IReadOnlyList<BaseItem>, Recipients, Task>? send = null,
        IEnumerable<BaseItem>? episodes = null,
        HeldMessages? on = null)
    {
        _ = Enter(title, metadataWait, ratingWait, send, episodes, on);
        _clock.Advance(TimeSpan.Zero);
    }

    private bool Logged(string part) => _log.Messages.Any(line => line.Contains(part, StringComparison.Ordinal));

    /// <summary>
    /// Two hours after the start, a title the queue did not see arrive was already there, and never
    /// waits for its metadata: a new batch of episodes of a show whose refreshes keep failing goes
    /// after its minute. Until then it can have come just before the start, and counts as new (#395).
    /// </summary>
    /// <param name="short">How many seconds short of two hours after the start the message comes.</param>
    /// <param name="sent">How many sends its first look makes.</param>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void ATitleNotSeenArrivingIsNewForTwoHoursAfterTheStart(int @short, int sent)
    {
        var show = AlreadyThere(new Series());
        _clock.Advance(HeldMessages.NewFor - TimeSpan.FromSeconds(@short));

        Add(show);

        Assert.Equal(sent, _sent.Count);
        Assert.All(_sent, went => Assert.Equal((show.Id, Recipients.Everyone), went));
        Assert.Equal(1 - sent, _clock.Armed);
    }

    /// <summary>
    /// A show added just before a restart, its metadata still to come, is not taken for an old one
    /// by the queue made after it: the accounts with parental control are told once it is rated (#395).
    /// </summary>
    [Fact]
    public void AShowAddedBeforeARestartIsStillNewAfterIt()
    {
        var show = AlreadyThere(new Series());
        _held.Arrived(show.Id);
        _clock.Advance(TenMinutes);

        using var restarted = Restart();
        Add(show, on: restarted);

        Assert.Empty(_sent);

        _clock.Advance(Minute);

        Assert.Equal([(show.Id, Recipients.WithoutParentalControl)], _sent);

        show.OfficialRating = "TV-Y";
        restarted.Updated(show.Id);
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(show.Id, Recipients.WithoutParentalControl), (show.Id, Recipients.WithParentalControl)], _sent);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>The two hours count from the start of the queue, whatever the clock said then.</summary>
    [Fact]
    public void EachStartCountsItsOwnTwoHours()
    {
        var show = AlreadyThere(new Series());
        _clock.Advance(HeldMessages.NewFor * 3);

        using var restarted = Restart();
        Add(show, on: restarted);

        Assert.Empty(_sent);
    }

    /// <summary>
    /// Just after a start, a show whose metadata never comes does not hold its episodes: they go
    /// after the wait, though not to the accounts with parental control, since nothing says whether
    /// it is an old one or one that just came (#395).
    /// </summary>
    /// <param name="mayLeaveOut">Whether somebody waits for a show, so that everyone's message waits for its id.</param>
    /// <param name="seconds">How long the message then waits.</param>
    [Theory]
    [InlineData(false, 60)]
    [InlineData(true, 600)]
    public void AfterAStartAShowNeverDescribedOnlyHoldsItsEpisodesForTheWait(bool mayLeaveOut, int seconds)
    {
        _mayLeaveOut = mayLeaveOut;
        var show = AlreadyThere(new Series());
        Add(show);

        _clock.Advance(TimeSpan.FromSeconds(seconds) - Second);

        Assert.Empty(_sent);

        _clock.Advance(Second);

        Assert.Equal([(show.Id, Recipients.WithoutParentalControl)], _sent);

        _clock.Advance(TenMinutes);

        Assert.Single(_sent);
        Assert.True(Logged(NotSent));
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>Just after a start, a show Jellyfin already described waits for nothing: nearly all of them.</summary>
    /// <param name="rated">Whether it has a rating, or only the stamp of a refresh.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterAStartADescribedShowGoesToEveryoneAtOnce(bool rated)
    {
        var show = AlreadyThere(new Series { OfficialRating = rated ? "TV-PG" : null });
        show.DateLastRefreshed = rated ? default : _clock.GetUtcNow().UtcDateTime;

        Add(show);

        Assert.Equal([(show.Id, Recipients.Everyone)], _sent);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>A new title Jellyfin already rated goes at once: the usual case.</summary>
    [Fact]
    public void ANewTitleWithItsRatingGoesToEveryoneAtOnce()
    {
        var movie = NewMovie("R");

        Add(movie);

        Assert.Equal([(movie.Id, Recipients.Everyone)], _sent);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>A new title whose refresh is stamped goes at once, rated or not: nothing more is coming.</summary>
    [Fact]
    public void ANewTitleStampedWithoutARatingGoesToEveryoneAtOnce()
    {
        var movie = NewMovie();
        movie.DateLastRefreshed = _clock.GetUtcNow().UtcDateTime;

        Add(movie);

        Assert.Equal([(movie.Id, Recipients.Everyone)], _sent);
    }

    /// <summary>A new title without its metadata waits, on the one timer.</summary>
    [Fact]
    public void ANewTitleWithoutItsMetadataWaits()
    {
        Add(NewMovie());

        Assert.Empty(_sent);
        Assert.Equal(1, _clock.Armed);
    }

    /// <summary>It goes to everyone as soon as the metadata come, once.</summary>
    [Fact]
    public void ItGoesToEveryoneAsSoonAsTheMetadataCome()
    {
        var movie = NewMovie();
        Add(movie);

        _clock.Advance(TimeSpan.FromSeconds(20));
        Rate(movie);
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(movie.Id, Recipients.Everyone)], _sent);

        _clock.Advance(TenMinutes * 2);

        Assert.Single(_sent);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// An update only wakes the timer: nothing is sent inside Jellyfin's ItemUpdated, which it
    /// raises on the thread that saves.
    /// </summary>
    [Fact]
    public void AnUpdateOnlyWakesTheTimer()
    {
        var movie = NewMovie();
        Add(movie);

        Rate(movie);

        Assert.Empty(_sent);

        _clock.Advance(TimeSpan.Zero);

        Assert.Single(_sent);
    }

    /// <summary>
    /// Jellyfin saves a new title once before its providers answer: that update brings neither a
    /// stamp nor a rating, and ends nothing.
    /// </summary>
    [Fact]
    public void TheSaveBeforeTheRefreshEndsNothing()
    {
        var movie = NewMovie();
        Add(movie);

        _held.Updated(movie.Id);
        _clock.Advance(TimeSpan.Zero);

        Assert.Empty(_sent);
        Assert.Equal(1, _clock.Armed);
    }

    /// <summary>An update of a title no message is about wakes nothing: a scan updates every item.</summary>
    [Fact]
    public void AnUpdateOfAnotherTitleWakesNothing()
    {
        _held.Updated(Guid.NewGuid());

        Assert.Equal(0, _clock.Armed);

        Add(NewMovie());
        Rate(NewMovie());
        _clock.Advance(TimeSpan.Zero);

        Assert.Empty(_sent);
    }

    /// <summary>A title is new for two hours, and not a second longer.</summary>
    /// <param name="short">How many seconds short of two hours the message comes.</param>
    /// <param name="sent">How many sends its first look makes.</param>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void ATitleIsNewForTwoHours(int @short, int sent)
    {
        var movie = NewMovie();
        _clock.Advance(HeldMessages.NewFor - TimeSpan.FromSeconds(@short));

        Add(movie);

        Assert.Equal(sent, _sent.Count);
    }

    /// <summary>
    /// A title new when its message came stays new for that message: a show's episodes can come
    /// for close to two hours, and those running out during the wait must not pass for its
    /// metadata, which would tell the accounts with parental control about a title nobody rated.
    /// </summary>
    /// <param name="before">How many seconds before the two hours are over the message comes.</param>
    [Theory]
    [InlineData(30)]
    [InlineData(300)]
    public void ATitleStaysNewWhileItsMessageWaits(int before)
    {
        var movie = NewMovie();
        _clock.Advance(HeldMessages.NewFor - TimeSpan.FromSeconds(before));
        Add(movie);

        _clock.Advance(Minute);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);

        // Another title comes, which sweeps the titles no longer new.
        _clock.Advance(TimeSpan.FromSeconds(400));
        NewMovie();
        _held.Updated(movie.Id);
        _clock.Advance(TenMinutes);

        Assert.Single(_sent);
        Assert.True(Logged(NotSent));
    }

    /// <summary>
    /// The message is about the title as the database has it at that look: no copy is kept from
    /// one look to the next.
    /// </summary>
    [Fact]
    public void TheMessageIsAboutTheTitleAsTheDatabaseHasItThen()
    {
        var movie = NewMovie();
        Add(movie);
        var later = new Movie { Id = movie.Id, OfficialRating = "PG" };

        _database[movie.Id] = later;
        _held.Updated(movie.Id);
        _clock.Advance(TimeSpan.Zero);

        Assert.Same(later, Assert.Single(Assert.Single(_about)));
    }

    /// <summary>
    /// Without metadata when the wait for them is over, the message goes to who has no parental
    /// control, and the copy of the others is held, with a line in the log.
    /// </summary>
    [Fact]
    public void WithoutMetadataItGoesWhenTheWaitIsOverToWhoHasNoParentalControl()
    {
        var movie = NewMovie();
        Add(movie);

        _clock.Advance(Minute - Second);

        Assert.Empty(_sent);

        _clock.Advance(Second);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
        Assert.True(Logged(HeldBack));
        Assert.Equal(1, _clock.Armed);
    }

    /// <summary>The copy of the accounts with parental control goes when the metadata come.</summary>
    [Fact]
    public void TheCopyOfAccountsWithParentalControlGoesWhenTheMetadataCome()
    {
        var movie = NewMovie();
        Add(movie);
        _clock.Advance(Minute);

        _clock.Advance(TimeSpan.FromSeconds(100));
        Rate(movie, "G");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl), (movie.Id, Recipients.WithParentalControl)], _sent);
        Assert.False(Logged(NotSent));
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// When the metadata never come, the copy of the accounts with parental control is never
    /// sent, a line in the log says so, and metadata that come later send nothing.
    /// </summary>
    [Fact]
    public void WithoutMetadataTheCopyOfAccountsWithParentalControlNeverGoes()
    {
        var movie = NewMovie();
        Add(movie);

        _clock.Advance(TenMinutes - Second);

        Assert.False(Logged(NotSent));

        _clock.Advance(Second);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
        Assert.True(Logged(NotSent));
        Assert.Equal(0, _clock.Armed);

        Rate(movie, "G");
        _clock.Advance(TenMinutes);

        Assert.Single(_sent);
    }

    /// <summary>With no account with parental control, nothing is held and nothing is logged.</summary>
    [Fact]
    public void WithNoAccountWithParentalControlNothingIsHeld()
    {
        _parental = 0;
        var movie = NewMovie();
        Add(movie);

        _clock.Advance(Minute);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
        Assert.Empty(_log.Messages);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// A wait of nothing for the metadata sends at once, as before, and the accounts with
    /// parental control still wait for the rating, counted from the same moment.
    /// </summary>
    [Fact]
    public void AWaitOfNothingForTheMetadataSendsAtOnce()
    {
        var movie = NewMovie();

        Add(movie, metadataWait: TimeSpan.Zero);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);

        _clock.Advance(TenMinutes - Second);
        Rate(movie, "G");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal(Recipients.WithParentalControl, _sent[1].To);
    }

    /// <summary>
    /// A wait of nothing for the rating holds no copy: everyone gets the message together,
    /// decided on what Jellyfin has.
    /// </summary>
    [Fact]
    public void AWaitOfNothingForTheRatingHoldsNoCopy()
    {
        var movie = NewMovie();
        Add(movie, ratingWait: TimeSpan.Zero);

        _clock.Advance(Minute - Second);

        Assert.Empty(_sent);

        _clock.Advance(Second);

        Assert.Equal([(movie.Id, Recipients.Everyone)], _sent);
        Assert.Empty(_log.Messages);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>Both waits at nothing send to everyone at once: what the plugin did before.</summary>
    [Fact]
    public void BothWaitsAtNothingSendToEveryoneAtOnce()
    {
        var movie = NewMovie();

        Add(movie, TimeSpan.Zero, TimeSpan.Zero);

        Assert.Equal([(movie.Id, Recipients.Everyone)], _sent);
    }

    /// <summary>
    /// The longer wait is the one that counts: with a wait for the metadata longer than the one
    /// for the rating, the copy of the accounts with parental control has no time left.
    /// </summary>
    [Fact]
    public void TheLongerWaitIsTheOneThatCounts()
    {
        var movie = NewMovie();
        Add(movie, TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(120));

        _clock.Advance(TimeSpan.FromSeconds(300));

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
        Assert.True(Logged(NotSent));
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// Where somebody may be left out, a title without its id waits the longer wait before it
    /// goes to anybody, as it did before.
    /// </summary>
    [Fact]
    public void WhereSomebodyMayBeLeftOutATitleWithoutItsIdWaitsTheLongerWait()
    {
        _mayLeaveOut = true;
        var movie = NewMovie();
        Add(movie);

        _clock.Advance(TenMinutes - Second);

        Assert.Empty(_sent);

        _clock.Advance(Second);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
        Assert.True(Logged(NotSent));
    }

    /// <summary>Once the title has its id, the message waits no longer than the metadata.</summary>
    [Fact]
    public void OnceItHasItsIdItWaitsNoLongerThanTheMetadata()
    {
        _mayLeaveOut = true;
        var movie = NewMovie();
        Add(movie);

        _clock.Advance(TimeSpan.FromSeconds(30));
        movie.ProviderIds[nameof(MetadataProvider.Tmdb)] = "603";
        _held.Updated(movie.Id);
        _clock.Advance(TimeSpan.Zero);

        Assert.Empty(_sent);

        _clock.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
    }

    /// <summary>An id that comes after the wait for the metadata sends at once.</summary>
    [Fact]
    public void AnIdThatComesAfterTheWaitForTheMetadataSendsAtOnce()
    {
        _mayLeaveOut = true;
        var movie = NewMovie();
        Add(movie);

        _clock.Advance(TimeSpan.FromSeconds(200));
        movie.ProviderIds[nameof(MetadataProvider.Tmdb)] = "603";
        _held.Updated(movie.Id);
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
    }

    /// <summary>With its id in its folder's name, a title does not wait for one.</summary>
    [Fact]
    public void WithTheIdInItsFolderNameItDoesNotWaitForIt()
    {
        _mayLeaveOut = true;
        var movie = NewMovie();
        movie.ProviderIds[nameof(MetadataProvider.Tmdb)] = "603";
        Add(movie);

        _clock.Advance(Minute);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
    }

    /// <summary>Without a wait for the rating, the message does not wait for the id either.</summary>
    [Fact]
    public void WithoutAWaitForTheRatingItDoesNotWaitForTheIdEither()
    {
        _mayLeaveOut = true;
        var movie = NewMovie();
        Add(movie, ratingWait: TimeSpan.Zero);

        _clock.Advance(Minute);

        Assert.Equal([(movie.Id, Recipients.Everyone)], _sent);
    }

    /// <summary>
    /// Every held message goes off one timer, in the order their waits end, one after the other:
    /// a scan adding two thousand movies holds two thousand of them.
    /// </summary>
    [Fact]
    public void HeldMessagesGoOffOneTimerInTheOrderTheirWaitsEnd()
    {
        var ten = NewMovie();
        var two = NewMovie();
        var five = NewMovie();
        Add(ten, TenMinutes, TimeSpan.Zero);
        Add(two, TimeSpan.FromMinutes(2), TimeSpan.Zero);
        Add(five, TimeSpan.FromMinutes(5), TimeSpan.Zero);

        Assert.Equal(1, _clock.Armed);

        _clock.Advance(TenMinutes);

        Assert.Equal([two.Id, five.Id, ten.Id], _sent.Select(sent => sent.Title));
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// Another version of a movie waits for its main movie too, is decided on both, and an
    /// update of the main one wakes it: Jellyfin copies the rating from one to the other.
    /// </summary>
    [Fact]
    public void AnotherVersionWaitsForItsMainMovieToo()
    {
        var main = NewMovie();
        var version = NewMovie("PG");
        version.OwnerId = main.Id;
        Add(version);

        Assert.Empty(_sent);

        Rate(main, "PG");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(version.Id, Recipients.Everyone)], _sent);
        Assert.Equal<IEnumerable<BaseItem>>([version, main], Assert.Single(_about));
    }

    /// <summary>
    /// The main movie stays new to the message too, from its first look: its two hours running
    /// out while the version waits does not pass for its metadata.
    /// </summary>
    [Fact]
    public void AMainMovieStaysNewWhileItsVersionWaits()
    {
        var main = NewMovie();
        var version = NewMovie();
        version.OwnerId = main.Id;
        _clock.Advance(HeldMessages.NewFor - TimeSpan.FromSeconds(300));
        Add(version);

        _clock.Advance(TimeSpan.FromSeconds(400));
        Rate(version, "G");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(version.Id, Recipients.WithoutParentalControl)], _sent);
    }

    /// <summary>
    /// A movie whose message comes always came after the start, but the main movie of another version
    /// can have come before it: not described, it is waited for too (#395).
    /// </summary>
    [Fact]
    public void AfterAStartAnotherVersionWaitsForItsMainMovieNotDescribedYet()
    {
        var main = AlreadyThere(new Movie());
        var version = NewMovie("G");
        version.OwnerId = main.Id;
        Add(version);

        Assert.Empty(_sent);

        Rate(main, "R");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(version.Id, Recipients.Everyone)], _sent);
    }

    /// <summary>Another version of a movie that was already there waits only for itself.</summary>
    [Fact]
    public void AnotherVersionOfAMovieAlreadyThereWaitsOnlyForItself()
    {
        _clock.Advance(HeldMessages.NewFor);
        var main = AlreadyThere(new Movie());
        var version = NewMovie();
        version.OwnerId = main.Id;
        Add(version);

        Assert.Empty(_sent);

        Rate(version);
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(version.Id, Recipients.Everyone)], _sent);
        Assert.Equal<IEnumerable<BaseItem>>([version, main], Assert.Single(_about));
    }

    /// <summary>A main movie that is gone is left out: the version is decided alone.</summary>
    [Fact]
    public void AMainMovieThatIsGoneIsLeftOut()
    {
        var version = NewMovie("PG");
        version.OwnerId = Guid.NewGuid();

        Add(version);

        Assert.Equal<IEnumerable<BaseItem>>([version], Assert.Single(_about));
    }

    /// <summary>A title that is gone sends nothing, and says so, so what it held is given back.</summary>
    [Fact]
    public void ATitleThatIsGoneSendsNothingAndSaysSo()
    {
        var movie = NewMovie();
        Add(movie);

        _database.Remove(movie.Id);
        _held.Removed(movie.Id);
        _clock.Advance(Minute);

        Assert.Empty(_sent);
        Assert.Equal([movie.Id], _gone);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// A title that goes after the first send ends the message quietly: what the message held
    /// went with that send, and saying it is gone would take it from a later arrival.
    /// </summary>
    [Fact]
    public void ATitleGoneAfterTheFirstSendEndsTheMessageQuietly()
    {
        var movie = NewMovie();
        Add(movie);
        _clock.Advance(Minute);

        _database.Remove(movie.Id);
        _held.Removed(movie.Id);
        _clock.Advance(TenMinutes);

        Assert.Single(_sent);
        Assert.Empty(_gone);
        Assert.False(Logged(NotSent));
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// A title removed and added again under the same id is still new: a file replaced in
    /// place is waited for like the first one.
    /// </summary>
    [Fact]
    public void ATitleRemovedAndAddedAgainIsStillNew()
    {
        var movie = NewMovie();
        Add(movie);

        _held.Removed(movie.Id);
        _held.Arrived(movie.Id);
        _clock.Advance(Minute);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
    }

    /// <summary>
    /// One failed read, a locked database, does not lose the message: it is looked at again ten
    /// seconds later (#395). The next message does not wait for it.
    /// </summary>
    [Fact]
    public void ALookThatFailsIsTriedAgainAndTheNextMessageStillGoes()
    {
        var unreadable = NewMovie("PG");
        var fine = NewMovie("PG");
        _broken = unreadable.Id;

        Add(unreadable);
        Add(fine);

        Assert.Equal([(fine.Id, Recipients.Everyone)], _sent);
        Assert.True(Logged("tried again in 10 seconds"));

        _broken = default;
        _clock.Advance(TimeSpan.FromSeconds(9));

        Assert.Single(_sent);

        _clock.Advance(Second);

        Assert.Equal([(fine.Id, Recipients.Everyone), (unreadable.Id, Recipients.Everyone)], _sent);
        Assert.Empty(_failures);
        Assert.Empty(_gone);

        _clock.Advance(TenMinutes * 2);

        Assert.Equal(2, _sent.Count);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// A title that can never be read is given up after a last try: reported once, with what its
    /// message held given back.
    /// </summary>
    [Fact]
    public void AMessageWhoseLooksKeepFailingIsGivenUp()
    {
        var unreadable = NewMovie("PG");
        _broken = unreadable.Id;

        Add(unreadable);
        _clock.Advance(TimeSpan.FromSeconds(219));

        Assert.Equal(4, _failedReads);
        Assert.Empty(_failures);
        Assert.Empty(_gone);

        _clock.Advance(Second);

        Assert.Equal(5, _failedReads);
        Assert.Single(_failures);
        Assert.Equal([unreadable.Id], _gone);
        Assert.Empty(_sent);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// A scan saves a title several times in a second. Those updates do not use up the tries of a
    /// message whose look failed.
    /// </summary>
    [Fact]
    public void UpdatesDoNotHastenTheNextTry()
    {
        var unreadable = NewMovie("PG");
        _broken = unreadable.Id;
        Add(unreadable);

        for (var update = 0; update < 10; update++)
        {
            _held.Updated(unreadable.Id);
            _clock.Advance(TimeSpan.Zero);
        }

        Assert.Equal(1, _failedReads);

        _broken = default;
        _clock.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal([(unreadable.Id, Recipients.Everyone)], _sent);
    }

    /// <summary>Only failures in a row count: a look that works gives the message all its tries back.</summary>
    [Fact]
    public void ALookThatWorksGivesTheTriesBack()
    {
        var movie = NewMovie();

        for (var round = 0; round < 3; round++)
        {
            _broken = movie.Id;
            if (round == 0)
            {
                Add(movie, metadataWait: TenMinutes * 3, ratingWait: TenMinutes * 3);
            }
            else
            {
                _held.Updated(movie.Id);
            }

            _clock.Advance(TimeSpan.FromSeconds(100));
            _broken = default;
            _clock.Advance(TimeSpan.FromSeconds(120));
        }

        Assert.Equal(12, _failedReads);
        Assert.Empty(_failures);

        Rate(movie);
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(movie.Id, Recipients.Everyone)], _sent);
    }

    /// <summary>
    /// The copy of the accounts with parental control is tried again too, and nobody told before
    /// is told twice.
    /// </summary>
    [Fact]
    public void ACopyWhoseLookFailsIsTriedAgainWithoutTellingAnybodyTwice()
    {
        var movie = NewMovie();
        Add(movie);
        _clock.Advance(Minute);

        _broken = movie.Id;
        Rate(movie, "G");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);

        _broken = default;
        _clock.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl), (movie.Id, Recipients.WithParentalControl)], _sent);

        _clock.Advance(TenMinutes * 2);

        Assert.Equal(2, _sent.Count);
        Assert.Empty(_failures);
    }

    /// <summary>
    /// A title is as old as when its message came, not as when a look at last works: two hours that
    /// run out between two tries would tell the accounts with parental control about a title nobody
    /// rated (#395).
    /// </summary>
    /// <param name="seen">Whether the queue saw the title arrive, or it was there at the start.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATitleStaysNewWhileItsLooksFail(bool seen)
    {
        // Far from the start, which a title seen arriving does not count from.
        _clock.Advance(seen ? HeldMessages.NewFor * 3 : TimeSpan.Zero);
        var title = seen ? NewMovie() : AlreadyThere(new Movie());
        _clock.Advance(HeldMessages.NewFor - TimeSpan.FromSeconds(5));
        _broken = title.Id;
        Add(title);

        // Another title comes meanwhile, which sweeps the titles no longer new.
        _clock.Advance(TimeSpan.FromSeconds(6));
        NewMovie("PG");
        _broken = default;
        _clock.Advance(TimeSpan.FromSeconds(4));

        Assert.Empty(_sent);

        _clock.Advance(TenMinutes);

        Assert.Equal([(title.Id, Recipients.WithoutParentalControl)], _sent);
    }

    /// <summary>
    /// A count of the accounts with parental control that fails is tried again without telling
    /// everyone else twice.
    /// </summary>
    [Fact]
    public void ACountThatFailsTellsNobodyTwice()
    {
        var movie = NewMovie();
        _countFails = true;
        Add(movie, metadataWait: TimeSpan.Zero);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);

        _countFails = false;
        _clock.Advance(TimeSpan.FromSeconds(10));

        Assert.True(Logged(HeldBack));

        Rate(movie, "G");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl), (movie.Id, Recipients.WithParentalControl)], _sent);
    }

    /// <summary>
    /// As the server stops, a count of the accounts with parental control that fails is reported, and
    /// does not keep the message from everyone else.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task StoppingWithACountThatFailsStillTellsEveryoneElse()
    {
        var movie = NewMovie();
        Add(movie);
        _countFails = true;

        await _held.SendAll();

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
        Assert.Single(_failures);
        Assert.Empty(_gone);
    }

    /// <summary>
    /// As the server stops there is no later: a message between two tries has its last look then,
    /// and one that still cannot be read is reported.
    /// </summary>
    /// <param name="readable">Whether the title can be read by then.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoppingIsTheLastTryOfAMessage(bool readable)
    {
        var movie = NewMovie("PG");
        _broken = movie.Id;
        Add(movie);
        _broken = readable ? default : movie.Id;

        await _held.SendAll();
        _clock.Advance(TenMinutes);

        Assert.Equal(readable ? 1 : 0, _sent.Count);
        Assert.Equal(readable ? 0 : 1, _failures.Count);
        Assert.Equal(readable ? 0 : 1, _gone.Count);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// A send that throws read something back and sent nothing: tried again like a look that
    /// failed. One that fails or ends canceled may have reached somebody: reported, and not sent
    /// again. None stops the others.
    /// </summary>
    [Fact]
    public void ASendThatFailsIsReportedAndOnlyOneThatThrowsIsTriedAgain()
    {
        var movie = NewMovie("PG");
        var tries = 0;
        Add(movie, send: (titles, to) =>
        {
            if (++tries == 1)
            {
                throw new InvalidOperationException("database is locked");
            }

            _sent.Add((titles[0].Id, to));
            return Task.CompletedTask;
        });
        Add(NewMovie("PG"), send: (_, _) => Task.FromException(new InvalidOperationException("Expo is down")));
        Add(NewMovie("PG"), send: (_, _) => Task.FromCanceled(new CancellationToken(canceled: true)));
        Add(NewMovie("PG"));

        Assert.Equal(2, _failures.Count);
        Assert.Single(_sent);

        _clock.Advance(TenMinutes);

        Assert.Equal(2, tries);
        Assert.Equal(2, _failures.Count);
        Assert.Equal(2, _sent.Count);
        Assert.Equal((movie.Id, Recipients.Everyone), _sent[1]);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// An update that comes during a look, after the title was read, is not lost: the message
    /// is looked at again rather than left to wait for an update that already came.
    /// </summary>
    [Fact]
    public void AnUpdateThatComesDuringALookIsNotLost()
    {
        var movie = NewMovie();
        _afterRead = () =>
        {
            _database[movie.Id] = new Movie { Id = movie.Id, OfficialRating = "PG" };
            _held.Updated(movie.Id);
        };

        Add(movie);

        // One more turn of the timer, for a queue that arms it rather than look again itself.
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(movie.Id, Recipients.Everyone)], _sent);
    }

    /// <summary>
    /// As the server stops, a message still waiting goes to who has no parental control, and
    /// the copy of the others does not: in doubt they are not told.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task StoppingSendsWhatIsHeldToWhoHasNoParentalControl()
    {
        var movie = NewMovie();
        Add(movie);

        await _held.SendAll();

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
        Assert.True(Logged(NotSent));
        Assert.Equal(0, _clock.Armed);

        Rate(movie, "G");
        _clock.Advance(TenMinutes);

        Assert.Single(_sent);
    }

    /// <summary>A message the timer has not looked at yet is looked at as the server stops.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task StoppingLooksAtAMessageTheTimerHasNotSeen()
    {
        var movie = NewMovie("PG");
        _ = Enter(movie);

        await _held.SendAll();

        Assert.Equal([(movie.Id, Recipients.Everyone)], _sent);
    }

    /// <summary>
    /// As the server stops, the copy of the accounts with parental control goes only when the
    /// database has the metadata by then.
    /// </summary>
    /// <param name="rated">Whether the rating is in the database when the server stops.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoppingSendsTheCopyOfAccountsWithParentalControlOnlyWithTheMetadata(bool rated)
    {
        var movie = NewMovie();
        Add(movie);
        _clock.Advance(Minute);
        movie.OfficialRating = rated ? "G" : null;

        await _held.SendAll();

        Assert.Equal(rated ? 2 : 1, _sent.Count);
        Assert.Equal(!rated, Logged(NotSent));
    }

    /// <summary>Without a wait for the rating, stopping sends a held message to everyone.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task StoppingWithoutAWaitForTheRatingSendsToEveryone()
    {
        var movie = NewMovie();
        Add(movie, ratingWait: TimeSpan.Zero);

        await _held.SendAll();

        Assert.Equal([(movie.Id, Recipients.Everyone)], _sent);
    }

    /// <summary>
    /// Once the server stopped, a message is looked at when it comes and nothing is held: a
    /// batch closing as it stops would wait for a timer the stop leaves behind.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task OnceTheServerStoppedAMessageIsLookedAtAtOnce()
    {
        await _held.SendAll();
        var movie = NewMovie();

        await Enter(movie);

        Assert.Equal([(movie.Id, Recipients.WithoutParentalControl)], _sent);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// Stopping waits for the sends still in flight and for its own, so the server does not go
    /// before they do.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task StoppingWaitsForTheSendsInFlightAndItsOwn()
    {
        var inFlight = new TaskCompletionSource();
        var own = new TaskCompletionSource();
        Add(NewMovie("PG"), send: (_, _) => inFlight.Task);
        _ = Enter(NewMovie("PG"), send: (_, _) => own.Task);

        var stopping = _held.SendAll();

        Assert.False(stopping.IsCompleted);
        inFlight.SetResult();
        Assert.False(stopping.IsCompleted);
        own.SetResult();
        await stopping;
    }

    /// <summary>
    /// The timer and the stop looking at one message at the same moment send it once.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheTimerAndTheStopSendAMessageOnce()
    {
        Exception? failed = null;

        for (var i = 0; i < 2000; i++)
        {
            var clock = new TestClock();
            var movie = new Movie { Id = Guid.NewGuid(), OfficialRating = "PG" };
            var sent = 0;
            using var held = new HeldMessages(clock, _ => movie, () => 0, _log, _failures.Add);
            using var start = new Barrier(2);
            Task? stopping = null;
            _ = held.Add(
                movie.Id,
                episodes: [],
                Minute,
                TenMinutes,
                mayLeaveSomebodyOut: _ => false,
                send: (_, _) =>
                {
                    Interlocked.Increment(ref sent);
                    return Task.CompletedTask;
                },
                gone: () => { });

            // Caught here and looked at after the join: thrown on a thread of its own, it would
            // end the whole test run rather than this test.
            void Run(Action action)
            {
                try
                {
                    start.SignalAndWait();
                    action();
                }
                catch (Exception e)
                {
                    Interlocked.CompareExchange(ref failed, e, null);
                }
            }

            var timer = new Thread(() => Run(() => clock.Advance(TimeSpan.Zero)));
            var stop = new Thread(() => Run(() => stopping = held.SendAll()));
            timer.Start();
            stop.Start();
            timer.Join();
            stop.Join();

            Assert.Null(failed);
            await stopping!;
            Assert.Equal(1, Volatile.Read(ref sent));
        }

        Assert.Empty(_failures);
    }

    /// <summary>Disposed, nothing held is sent any more.</summary>
    [Fact]
    public void DisposedNothingIsSent()
    {
        var movie = NewMovie();
        Add(movie);

        _held.Dispose();
        _clock.Advance(TenMinutes * 2);

        Assert.Empty(_sent);
    }

    // A show the library already had, and the episodes Jellyfin just added to it.
    private (Series Show, List<Episode> Episodes) Batch(int count, string? rating = null)
    {
        var show = new Series { Id = Guid.NewGuid(), OfficialRating = "TV-PG" };
        _database[show.Id] = show;
        var episodes = Enumerable.Range(1, count).Select(_ => new Episode { Id = Guid.NewGuid(), OfficialRating = rating }).ToList();
        episodes.ForEach(episode => _database[episode.Id] = episode);
        return (show, episodes);
    }

    /// <summary>
    /// An episode can be rated above its show, and until its own rating came Jellyfin judges it by
    /// its show's: the accounts with parental control wait for the rating of every episode the
    /// message counts, and nobody else does (#362).
    /// </summary>
    [Fact]
    public void AccountsWithParentalControlWaitForTheRatingOfEveryEpisode()
    {
        var (show, episodes) = Batch(2);
        Add(show, episodes: episodes);

        Assert.Equal([(show.Id, Recipients.WithoutParentalControl)], _sent);
        Assert.True(Logged(HeldBack));

        _clock.Advance(TimeSpan.FromSeconds(100));
        Rate(episodes[1], "TV-PG");
        _clock.Advance(TimeSpan.Zero);

        Assert.Single(_sent);

        Rate(episodes[0], "TV-MA");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(show.Id, Recipients.WithoutParentalControl), (show.Id, Recipients.WithParentalControl)], _sent);
        Assert.False(Logged(NotSent));
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>Episodes Jellyfin described within their minute, the usual case, go to everyone at once.</summary>
    [Fact]
    public void ABatchWithItsMetadataGoesToEveryoneAtOnce()
    {
        var (show, episodes) = Batch(3, "TV-PG");
        episodes[1].OfficialRating = null;
        episodes[1].DateLastRefreshed = _clock.GetUtcNow().UtcDateTime;

        Add(show, episodes: episodes);

        Assert.Equal([(show.Id, Recipients.Everyone)], _sent);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// An episode never described, one image that failed is enough, does not keep the others from
    /// the accounts with parental control: their message goes when the wait is over, and counts
    /// the episodes described.
    /// </summary>
    [Fact]
    public void AnEpisodeNeverDescribedOnlyHoldsTheBatchUntilTheWaitIsOver()
    {
        var (show, episodes) = Batch(2);
        Add(show, episodes: episodes);
        Rate(episodes[0], "TV-PG");

        _clock.Advance(TenMinutes - Second);

        Assert.Single(_sent);

        _clock.Advance(Second);

        Assert.Equal([(show.Id, Recipients.WithoutParentalControl), (show.Id, Recipients.WithParentalControl)], _sent);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// Nothing says who may open a show never described, whatever came of its episodes: the
    /// accounts with parental control are not told.
    /// </summary>
    [Fact]
    public void AShowNeverDescribedKeepsTheBatchFromAccountsWithParentalControl()
    {
        var (show, episodes) = Batch(1, "TV-PG");
        show.OfficialRating = null;
        _held.Arrived(show.Id);
        Add(show, episodes: episodes);

        _clock.Advance(TenMinutes);

        Assert.Equal([(show.Id, Recipients.WithoutParentalControl)], _sent);
        Assert.True(Logged(NotSent));
    }

    /// <summary>
    /// The show of a new batch is waited for by everyone, then its episodes by the accounts with
    /// parental control: a large import brings the show's rating minutes before the last episodes'.
    /// </summary>
    [Fact]
    public void ANewShowIsWaitedForByEveryoneAndItsEpisodesByAccountsWithParentalControl()
    {
        var (show, episodes) = Batch(1);
        show.OfficialRating = null;
        _held.Arrived(show.Id);
        Add(show, episodes: episodes);

        Assert.Empty(_sent);

        Rate(show, "TV-PG");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(show.Id, Recipients.WithoutParentalControl)], _sent);

        Rate(episodes[0], "TV-14");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal((show.Id, Recipients.WithParentalControl), _sent[1]);
    }

    /// <summary>An episode removed during the wait is not waited for: the message does not count it.</summary>
    [Fact]
    public void AnEpisodeRemovedIsNotWaitedFor()
    {
        var (show, episodes) = Batch(2);
        Add(show, episodes: episodes);
        Rate(episodes[0], "TV-PG");
        _clock.Advance(TimeSpan.Zero);

        _database.Remove(episodes[1].Id);
        _held.Removed(episodes[1].Id);
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal((show.Id, Recipients.WithParentalControl), _sent[1]);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// An episode removed and added again under the same id is waited for: the message will count it.
    /// </summary>
    [Fact]
    public void AnEpisodeAddedAgainIsWaitedFor()
    {
        var (show, episodes) = Batch(2);
        Add(show, episodes: episodes);

        _database.Remove(episodes[1].Id);
        _held.Removed(episodes[1].Id);
        _clock.Advance(TimeSpan.Zero);
        _database[episodes[1].Id] = new Episode { Id = episodes[1].Id };
        Rate(episodes[0], "TV-PG");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(show.Id, Recipients.WithoutParentalControl)], _sent);
    }

    /// <summary>
    /// An episode described already, then removed and added again under the same id without its
    /// rating, is waited for again: every episode is looked at once more before the message goes.
    /// </summary>
    [Fact]
    public void AnEpisodeDescribedThenAddedAgainWithoutItsRatingIsWaitedForAgain()
    {
        var (show, episodes) = Batch(2);
        episodes[1].OfficialRating = "TV-PG";
        Add(show, episodes: episodes);

        _held.Removed(episodes[1].Id);
        _database[episodes[1].Id] = new Episode { Id = episodes[1].Id };
        Rate(episodes[0], "TV-PG");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(show.Id, Recipients.WithoutParentalControl)], _sent);

        Rate(_database[episodes[1].Id], "TV-MA");
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal((show.Id, Recipients.WithParentalControl), _sent[1]);
    }

    /// <summary>An episode's update that comes while it is read is not lost.</summary>
    [Fact]
    public void AnEpisodeRatedDuringALookIsNotLost()
    {
        var (show, episodes) = Batch(1);
        _afterRead = () => _afterRead = () =>
        {
            _database[episodes[0].Id] = new Episode { Id = episodes[0].Id, OfficialRating = "TV-PG" };
            _held.Updated(episodes[0].Id);
        };

        Add(show, episodes: episodes);
        _clock.Advance(TimeSpan.Zero);

        Assert.Equal([(show.Id, Recipients.WithoutParentalControl), (show.Id, Recipients.WithParentalControl)], _sent);
    }

    /// <summary>With no wait for the rating, or nobody to wait for it, a batch holds nothing.</summary>
    /// <param name="wait">The wait for the rating, in seconds.</param>
    /// <param name="parental">How many accounts with parental control have a device.</param>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(600, 0)]
    public void WithNothingToWaitForABatchHoldsNothing(int wait, int parental)
    {
        _parental = parental;
        var (show, episodes) = Batch(2);

        Add(show, ratingWait: TimeSpan.FromSeconds(wait), episodes: episodes);

        Assert.Equal([(show.Id, wait == 0 ? Recipients.Everyone : Recipients.WithoutParentalControl)], _sent);
        Assert.Empty(_log.Messages);
        Assert.Equal(0, _clock.Armed);
    }

    /// <summary>
    /// A season described one episode after the other does not have each of them read again at
    /// each update: the queue only follows the one it waits for.
    /// </summary>
    /// <param name="lastFirst">Whether the last episode is described first.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALargeBatchIsNotReadAgainAtEachUpdate(bool lastFirst)
    {
        var (show, episodes) = Batch(200);
        Add(show, episodes: episodes);
        _reads = 0;

        foreach (var episode in lastFirst ? episodes.AsEnumerable().Reverse() : episodes)
        {
            Rate(episode, "TV-PG");
            _clock.Advance(TimeSpan.Zero);
        }

        Assert.Equal((show.Id, Recipients.WithParentalControl), _sent[^1]);
        Assert.InRange(_reads, 200, 800);
    }
}
