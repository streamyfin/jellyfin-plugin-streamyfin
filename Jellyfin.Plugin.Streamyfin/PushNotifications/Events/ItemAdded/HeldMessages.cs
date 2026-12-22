using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Streamyfin.Extensions;
using MediaBrowser.Controller.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events.ItemAdded;

/// <summary>
/// Holds the message about a new title until Jellyfin brought the title's metadata, for a while
/// at most, and longer for the accounts with parental control, who are only told about a title
/// once its rating says they may open it (#296, #299).
/// </summary>
/// <remarks>
/// One timer for everything held, which looks at one message after the other: with a timer per
/// title, a scan adding two thousand movies sent two thousand messages at once, on the threads
/// the server answers requests with.
///
/// <para>
/// No copy of a title is kept: each look reads it back from the database, which is up to date
/// before Jellyfin raises the update that wakes the queue. A copy kept, or the library's cache,
/// can be from before the metadata.
/// </para>
/// </remarks>
internal sealed class HeldMessages : IDisposable
{
    /// <summary>How long a title counts as new after Jellyfin added it.</summary>
    internal static readonly TimeSpan NewFor = TimeSpan.FromHours(2);

    // Held for the length of one look, so no two looks ever meet. Taken before the gate.
    private readonly object _turn = new();
    // Guards the fields below, for a moment only: Jellyfin's own threads wait on it.
    private readonly object _gate = new();
    // When each new title was added.
    private readonly Dictionary<Guid, TimeSpan> _new = [];
    // Every message, by its title and by its main movie, also while it is looked at.
    private readonly Dictionary<Guid, List<Message>> _byTitle = [];
    // The messages waiting for a look, the next one first. One being looked at is not in it.
    private readonly SortedSet<Message> _waiting = new(
        Comparer<Message>.Create((a, b) => (a.Due, a.Number).CompareTo((b.Due, b.Number))));
    private readonly HashSet<Task> _inFlight = [];
    private readonly TimeProvider _time;
    // Counted from a timestamp, which a change of the server's clock does not move.
    private readonly long _origin;
    private readonly Func<Guid, BaseItem?> _read;
    private readonly Func<int> _withParentalControl;
    private readonly ILogger _logger;
    private readonly Action<Exception> _failed;
    private readonly ITimer _timer;
    private TimeSpan _nextSweep;
    private TimeSpan? _armedFor;
    private long _numbered;
    // The timer is looking at what is due: it arms itself again once it is done.
    private bool _looking;
    // Once the server stopped, nothing is held: the timer would outlive it.
    private bool _stopped;

    /// <summary>
    /// Initializes a new instance of the <see cref="HeldMessages"/> class.
    /// </summary>
    /// <param name="time">The clock the waits are counted on.</param>
    /// <param name="read">A title as Jellyfin's database has it now, or null when it is gone.</param>
    /// <param name="withParentalControl">How many accounts with parental control have a device.</param>
    /// <param name="logger">Hears of a copy held back, and of one that never went.</param>
    /// <param name="failed">Hears of a look or a send that failed.</param>
    public HeldMessages(TimeProvider time, Func<Guid, BaseItem?> read, Func<int> withParentalControl, ILogger logger, Action<Exception> failed)
    {
        _time = time;
        _read = read;
        _withParentalControl = withParentalControl;
        _logger = logger;
        _failed = failed;
        _origin = time.GetTimestamp();
        _timer = time.CreateTimer(_ => LookAtDue(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Notes a movie or a show Jellyfin just added: new for two hours.</summary>
    /// <param name="title">The title added.</param>
    public void Arrived(Guid title)
    {
        lock (_gate)
        {
            var now = Now();
            _new[title] = now;

            // At most once a minute: a scan adds many titles in a row.
            if (now < _nextSweep)
            {
                return;
            }

            _nextSweep = now + TimeSpan.FromMinutes(1);
            foreach (var old in _new.Where(pair => now - pair.Value >= NewFor).Select(pair => pair.Key).ToArray())
            {
                _new.Remove(old);
            }
        }
    }

    /// <summary>Forgets a title Jellyfin removed. A message about it leaves at its next look.</summary>
    /// <param name="title">The title removed.</param>
    public void Removed(Guid title)
    {
        lock (_gate)
        {
            _new.Remove(title);
        }
    }

    /// <summary>
    /// Wakes the timer for the messages about a title Jellyfin updated, or whose main movie it
    /// is. Sends nothing: Jellyfin raises its updates on the thread that saves.
    /// </summary>
    /// <param name="title">The title updated.</param>
    public void Updated(Guid title)
    {
        lock (_gate)
        {
            if (!_byTitle.TryGetValue(title, out var messages))
            {
                return;
            }

            var now = Now();
            foreach (var message in messages)
            {
                // Being looked at, perhaps on what was there before this update: looked at again.
                if (!_waiting.Remove(message))
                {
                    message.Woken = true;
                    continue;
                }

                message.Due = message.Due < now ? message.Due : now;
                _waiting.Add(message);
            }

            Arm();
        }
    }

    /// <summary>Takes a message whose minute is over. The timer looks at it at once.</summary>
    /// <param name="title">The movie, or the show of a batch of episodes.</param>
    /// <param name="metadataWait">How long everyone's message waits for the title's metadata.</param>
    /// <param name="ratingWait">
    /// How long the accounts with parental control wait for them, and everyone for the title's
    /// id where somebody may be left out. Nothing waits for neither.
    /// </param>
    /// <param name="mayLeaveSomebodyOut">
    /// Whether the title's id could say who to leave out. Asked only of a title without one.
    /// </param>
    /// <param name="send">
    /// Sends the message, about the title as the database has it, followed by its main movie when
    /// it is another version of one, to the people it is handed.
    /// </param>
    /// <param name="gone">
    /// Called when the message leaves with nothing sent: its title is gone, or its look failed.
    /// </param>
    /// <returns>A finished task, or, once the server stopped, the send of its one look.</returns>
    public Task Add(
        Guid title,
        TimeSpan metadataWait,
        TimeSpan ratingWait,
        Func<BaseItem, bool> mayLeaveSomebodyOut,
        Func<IReadOnlyList<BaseItem>, Recipients, Task> send,
        Action gone)
    {
        ArgumentNullException.ThrowIfNull(mayLeaveSomebodyOut);
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(gone);

        Message message;
        lock (_gate)
        {
            var now = Now();
            message = new Message(title, now, metadataWait, ratingWait, mayLeaveSomebodyOut, send, gone, ++_numbered);
            Index(title, message);

            // In the queue before its first look, so an update between the two is not missed.
            if (!_stopped)
            {
                _waiting.Add(message);
                Arm();
                return Task.CompletedTask;
            }
        }

        lock (_turn)
        {
            LookAt(message, stopping: true);
        }

        return message.Sending;
    }

    /// <summary>
    /// Looks at everything held one last time as the server stops, every wait taken as over.
    /// </summary>
    /// <returns>Those sends and the ones still in flight, to wait for; it never fails.</returns>
    /// <remarks>
    /// Kept in memory, a held message went with the server: a movie added within the wait before
    /// a restart was announced to nobody, since Jellyfin does not add it again.
    /// </remarks>
    public Task SendAll()
    {
        lock (_gate)
        {
            Stop();
        }

        // After the look the timer is in, which may put its message back.
        lock (_turn)
        {
            while (TakeNext() is { } message)
            {
                LookAt(message, stopping: true);
            }
        }

        lock (_gate)
        {
            return Task.WhenAll([.. _inFlight]);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            Stop();
            _waiting.Clear();
            _byTitle.Clear();
            _new.Clear();
        }

        _timer.Dispose();
    }

    private TimeSpan Now() => _time.GetElapsedTime(_origin);

    // Under the gate.
    private void Stop()
    {
        _stopped = true;
        _armedFor = null;
        _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    // Under the gate: the timer wakes when the next look is due.
    private void Arm()
    {
        if (_looking || _stopped || _waiting.Min is not { } next || _armedFor == next.Due)
        {
            return;
        }

        _armedFor = next.Due;
        var delay = next.Due - Now();
        _timer.Change(delay > TimeSpan.Zero ? delay : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    // The timer's turn: every look that is due, one after the other.
    private void LookAtDue()
    {
        lock (_gate)
        {
            _armedFor = null;
            if (_looking)
            {
                return;
            }

            _looking = true;
        }

        while (LookAtNextDue())
        {
        }
    }

    private bool LookAtNextDue()
    {
        // Let go between two looks, so a server that stops takes over at the next one.
        lock (_turn)
        {
            Message next;
            lock (_gate)
            {
                if (_stopped || _waiting.Min is not { } first || first.Due > Now())
                {
                    _looking = false;
                    Arm();
                    return false;
                }

                next = first;
                _waiting.Remove(next);
            }

            LookAt(next, stopping: false);
            return true;
        }
    }

    private Message? TakeNext()
    {
        lock (_gate)
        {
            var next = _waiting.Min;
            if (next is not null)
            {
                _waiting.Remove(next);
            }

            return next;
        }
    }

    // On the timer's thread, where an exception nobody catches stops the server.
    private void LookAt(Message message, bool stopping)
    {
        TimeSpan? again = null;
        try
        {
            again = Look(message, Now(), stopping);
        }
        catch (Exception e)
        {
            _failed(e);
            GiveBack(message);
        }

        lock (_gate)
        {
            if (again is not { } due)
            {
                Forget(message.Title, message);
                Forget(message.Main, message);
                return;
            }

            message.Due = message.Woken ? Now() : due;
            message.Woken = false;
            _waiting.Add(message);
        }
    }

    // One look at a message. Answers when to look again, or null when the message leaves.
    private TimeSpan? Look(Message message, TimeSpan now, bool stopping)
    {
        if (Read(message) is not { } titles)
        {
            GiveBack(message);
            return null;
        }

        var title = titles[0];
        // Asked of each before any is judged: the asking is what keeps a title new to the message.
        var fresh = titles.Where(read => IsNew(message, read.Id, now)).ToList();
        var settled = fresh.All(TitleMetadata.Came);
        var last = message.Entered + (message.MetadataWait > message.RatingWait ? message.MetadataWait : message.RatingWait);

        if (message.FirstWent)
        {
            // Only the copy of the accounts with parental control is left.
            if (settled)
            {
                Send(message, titles, Recipients.WithParentalControl);
                return null;
            }

            return HoldBack(message, title, last, stopping || now >= last);
        }

        if (settled)
        {
            Send(message, titles, Recipients.Everyone);
            return null;
        }

        // The id says who to leave out, so where somebody may be, everyone's message waits for it.
        var waitsForId = message.RatingWait > TimeSpan.Zero && !TitleMetadata.HasId(title) && message.MayLeaveSomebodyOut(title);
        var deadline = waitsForId ? last : message.Entered + message.MetadataWait;
        if (!stopping && now < deadline)
        {
            return deadline;
        }

        if (message.RatingWait == TimeSpan.Zero)
        {
            Send(message, titles, Recipients.Everyone);
            return null;
        }

        Send(message, titles, Recipients.WithoutParentalControl);
        message.FirstWent = true;
        message.Accounts = _withParentalControl();
        if (message.Accounts == 0)
        {
            return null;
        }

        var over = stopping || now >= last;
        if (!over)
        {
            _logger.LogInformation(
                "The metadata of {Title} has not come yet, so its message waits for it before it goes to {Accounts} account(s) with parental control",
                title.Name.ForLog(),
                message.Accounts);
        }

        return HoldBack(message, title, last, over);
    }

    // The copy of the accounts with parental control waits on, or never goes: in doubt they are
    // not told.
    private TimeSpan? HoldBack(Message message, BaseItem title, TimeSpan last, bool over)
    {
        if (!over)
        {
            return last;
        }

        _logger.LogInformation(
            "The metadata of {Title} did not come in time, so its message was not sent to {Accounts} account(s) with parental control",
            title.Name.ForLog(),
            message.Accounts);
        return null;
    }

    // The title, then its main movie when it is another version of one, which Jellyfin copies the
    // rating and the ids of to the others. Null when the title is gone.
    private List<BaseItem>? Read(Message message)
    {
        if (_read(message.Title) is not { } title)
        {
            return null;
        }

        var main = title.OwnerId;
        if (main != message.Main)
        {
            // Before the main movie is read: an update after that read has to wake the message.
            lock (_gate)
            {
                Forget(message.Main, message);
                message.Main = main;
                Index(main, message);
            }
        }

        return main != Guid.Empty && _read(main) is { } mainMovie ? [title, mainMovie] : [title];
    }

    // Once new to a message, a title stays new to it: its two hours running out during the wait
    // would pass for its metadata, and tell the accounts with parental control in doubt.
    private bool IsNew(Message message, Guid title, TimeSpan now)
    {
        lock (_gate)
        {
            if (_new.TryGetValue(title, out var added) && now - added < NewFor)
            {
                message.New.Add(title);
            }

            return message.New.Contains(title);
        }
    }

    // Nothing went, and nothing will. The first send took what the message held, so after it
    // there is nothing to give back.
    private void GiveBack(Message message)
    {
        if (message.FirstWent)
        {
            return;
        }

        try
        {
            message.Gone();
        }
        catch (Exception e)
        {
            _failed(e);
        }
    }

    private void Send(Message message, IReadOnlyList<BaseItem> titles, Recipients to)
    {
        var sending = Detached.Observe(message.Send(titles, to), _failed);
        message.Sending = sending;
        if (sending.IsCompleted)
        {
            return;
        }

        lock (_gate)
        {
            _inFlight.Add(sending);
        }

        _ = sending.ContinueWith(
            done =>
            {
                lock (_gate)
                {
                    _inFlight.Remove(done);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // Under the gate. A movie that is no other version has no main movie to be found by.
    private void Index(Guid title, Message message)
    {
        if (title == Guid.Empty)
        {
            return;
        }

        if (!_byTitle.TryGetValue(title, out var messages))
        {
            messages = [];
            _byTitle[title] = messages;
        }

        messages.Add(message);
    }

    // Under the gate.
    private void Forget(Guid title, Message message)
    {
        if (_byTitle.TryGetValue(title, out var messages) && messages.Remove(message) && messages.Count == 0)
        {
            _byTitle.Remove(title);
        }
    }

    private sealed class Message(
        Guid title,
        TimeSpan entered,
        TimeSpan metadataWait,
        TimeSpan ratingWait,
        Func<BaseItem, bool> mayLeaveSomebodyOut,
        Func<IReadOnlyList<BaseItem>, Recipients, Task> send,
        Action gone,
        long number)
    {
        public Guid Title { get; } = title;

        // When its minute was over: both waits count from there.
        public TimeSpan Entered { get; } = entered;

        public TimeSpan MetadataWait { get; } = metadataWait;

        public TimeSpan RatingWait { get; } = ratingWait;

        public Func<BaseItem, bool> MayLeaveSomebodyOut { get; } = mayLeaveSomebodyOut;

        public Func<IReadOnlyList<BaseItem>, Recipients, Task> Send { get; } = send;

        public Action Gone { get; } = gone;

        // Tells apart two messages due at the same moment, the first to come first.
        public long Number { get; } = number;

        // When to look at it next. Changed only while it is out of the queue, which it sorts.
        public TimeSpan Due { get; set; } = entered;

        // The movie it is another version of, or an empty id.
        public Guid Main { get; set; }

        // Which of its title and its main movie were new at one of its looks.
        public HashSet<Guid> New { get; } = [];

        // An update came while it was looked at.
        public bool Woken { get; set; }

        // It went to everyone but the accounts with parental control.
        public bool FirstWent { get; set; }

        // How many accounts with parental control had a device then.
        public int Accounts { get; set; }

        // Its last send, which never fails.
        public Task Sending { get; set; } = Task.CompletedTask;
    }
}
