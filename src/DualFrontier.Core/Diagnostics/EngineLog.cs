using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using DualFrontier.Core.Modding;

namespace DualFrontier.Core.Diagnostics;

/// <summary>
/// The one way to the console. Any thread may write, inside a tick too: <see cref="Write"/> neither waits
/// nor throws. A thread of the log puts the entries out, one line each and in the order they came, whatever
/// their stream. The last ones stay readable for a screen.
///
/// <para>
/// A stream can be a pipe that nobody reads, and a write to it then never comes back. What waits is bounded,
/// and the oldest goes first, because the last words of a process say why it ended. A thread that is caught in
/// such a write is given up while another line waits, and another thread serves the other stream.
/// </para>
///
/// <para>
/// A line can be lost when the process dies while it waits. Whoever writes what may be a last word calls
/// <see cref="Flush"/>; whoever ends the process calls <see cref="FlushBeforeTheEnd"/>. The log of the process
/// does the latter itself at an exit and at an exception that nothing catches.
/// </para>
/// </summary>
public sealed class EngineLog
{
    /// <summary>The part of a text that is kept. It can come from a mod and has no bound of its own.</summary>
    public const int MaxTextLength = 4000;

    /// <summary>The number of entries that stay readable.</summary>
    public const int MaxKept = 1000;

    /// <summary>Characters that may wait for a stream, each entry with <see cref="EntryWeight"/> more than its line.</summary>
    internal const int MaxWaiting = 4 * 1024 * 1024;

    /// <summary>What an entry counts besides its line, so that short lines are bounded as well.</summary>
    internal const int EntryWeight = 100;

    /// <summary>The lines of mods that may still wait when the process ends and its streams are slow.</summary>
    internal const int KeptAtTheEnd = 20;

    private static readonly TimeSpan LastWordWait = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan EndWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CaughtAfter = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan IdleAfter = TimeSpan.FromSeconds(10);

    private readonly Func<TextWriter> _output;
    private readonly Func<TextWriter> _error;

    // Looks after the thread that serves the queue while a line waits behind the one it puts out.
    private readonly Timer _watch;

    // A leaf: nothing is put out and no code of a caller runs under it.
    private readonly object _gate = new();
    private readonly Queue<EngineLogEntry> _waiting = new();
    private readonly Queue<EngineLogEntry> _kept = new();
    private int _waitingWeight;
    private long _lost;

    // Entries that came, and those that are out or given up. Both only grow.
    private long _written;
    private long _done;

    // The thread that serves the queue; one that was given up finds another number here and ends.
    private int _server;
    private bool _serverRuns;
    private EngineLogStream? _busyWith;
    private long _busySince;
    private EngineLogStream? _caught;
    private bool _isWatched;

    // Nobody took a line within a wait, so nobody else waits for one until the next line is out.
    private bool _late;

    /// <param name="output">Finds standard output, anew for each line, because the process can replace it.</param>
    /// <param name="error">The same for standard error.</param>
    public EngineLog(Func<TextWriter> output, Func<TextWriter> error)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _error = error ?? throw new ArgumentNullException(nameof(error));

        // The first use of the log can come from a mod, and what flows with its call would keep the mod loaded.
        AsyncFlowControl? held = ExecutionContext.IsFlowSuppressed() ? null : ExecutionContext.SuppressFlow();
        try
        {
            _watch = new Timer(static log => ((EngineLog)log!).LookAfterTheServer(), this, Timeout.Infinite, Timeout.Infinite);
        }
        finally
        {
            held?.Undo();
        }
    }

    /// <summary>The log of the process, over its two standard streams.</summary>
    public static EngineLog Shared { get; } = OfTheProcess();

    /// <summary>
    /// How many entries have come so far. A reader compares it with the last one it saw instead of copying the
    /// entries anew.
    /// </summary>
    public long Written => Interlocked.Read(ref _written);

    /// <summary>Adds an entry. It does not wait for the stream and it never throws.</summary>
    /// <param name="level">How much it matters.</param>
    /// <param name="source">Who says it.</param>
    /// <param name="text">What it says. Line breaks become spaces, and a long text is cut.</param>
    /// <param name="mark">What the line begins with; null makes it from the level and the source.</param>
    /// <param name="stream">Where the line goes.</param>
    public void Write(
        EngineLogLevel level,
        string source,
        string? text,
        string? mark = null,
        EngineLogStream stream = EngineLogStream.Error)
    {
        try
        {
            // Not local time: the first question for it reads the time zones, and that would be inside a tick.
            var entry = new EngineLogEntry(
                DateTimeOffset.UtcNow, level, source, OneLine(text, MaxTextLength), mark ?? $"[{WordOf(level)}][{source}]", stream);
            lock (_gate)
            {
                Add(entry);
                if (!_serverRuns)
                    StartServer();
                WatchTheServer();
                Monitor.PulseAll(_gate);
            }
        }
        catch (Exception)
        {
            // The caller may be in the middle of a tick or of a crash, and there is no better place to report to.
        }
    }

    /// <summary>
    /// Adds an entry that says what was thrown, and a second one with the stack, so that the first one stays
    /// short enough to be read.
    /// </summary>
    public void WriteWithStack(EngineLogLevel level, string source, string text, Exception exception, string mark)
    {
        Write(level, source, $"{text}: {Guarded(exception, ExceptionText.Describe)}", mark);
        Write(level, source, Guarded(exception, thrown => thrown.ToString()), "[STACK]");
    }

    /// <summary>
    /// Waits briefly until everything that was written before is out, for a line that may be a last word. A
    /// stream that nobody reads costs this once: after a wait in vain the next one returns at once, until a
    /// line has gone out again. Returns whether everything is out.
    /// </summary>
    public bool Flush() => WaitUntilOut(LastWordWait, whateverHappenedBefore: false);

    /// <summary>
    /// The same with more patience, for whoever ends the process next. When the streams do not take everything at
    /// once, the engine speaks first: it can say why the process ends. Of what the mods have said only the newest
    /// lines still wait behind it, and the others are lost.
    /// </summary>
    public bool FlushBeforeTheEnd()
        => WaitUntilOut(LastWordWait, whateverHappenedBefore: true)
            || WaitUntilOut(EndWait, whateverHappenedBefore: true, theEngineFirst: true);

    /// <summary>The last entries, oldest first, those that wait for their stream included.</summary>
    public IReadOnlyList<EngineLogEntry> ReadLast()
    {
        lock (_gate)
            return _kept.ToArray();
    }

    /// <summary>A text on one line, cut after <paramref name="maxLength"/> characters.</summary>
    public static string OneLine(string? text, int maxLength)
    {
        string kept = text ?? string.Empty;
        if (kept.Length > maxLength)
            kept = kept.Substring(0, maxLength) + "...";
        return kept.ReplaceLineEndings(" ");
    }

    private static EngineLog OfTheProcess()
    {
        var log = new EngineLog(() => Console.Out, () => Console.Error);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => log.FlushBeforeTheEnd();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => log.FlushBeforeTheEnd();
        return log;
    }

    private static string WordOf(EngineLogLevel level) => level switch
    {
        EngineLogLevel.Debug => "DEBUG",
        EngineLogLevel.Info => "INFO",
        EngineLogLevel.Warning => "WARNING",
        _ => "ERROR",
    };

    // The text of an exception is virtual, so it can be code of a mod.
    private static string Guarded(Exception exception, Func<Exception, string> describe)
    {
        try
        {
            return describe(exception);
        }
        catch (Exception)
        {
            return $"{exception.GetType()} (its text cannot be read)";
        }
    }

    private void Add(EngineLogEntry entry)
    {
        if (_kept.Count == MaxKept)
            _kept.Dequeue();
        _kept.Enqueue(entry);

        _waiting.Enqueue(entry);
        _waitingWeight += WeightOf(entry);
        while (_waitingWeight > MaxWaiting && _waiting.Count > 1)
            Lose(_waiting.Dequeue());
        Interlocked.Increment(ref _written);
    }

    // A mark and a blank stand before the text.
    private static int WeightOf(EngineLogEntry entry) => entry.Mark.Length + 1 + entry.Text.Length + EntryWeight;

    // For an entry that waited and does not any more.
    private void Lose(EngineLogEntry entry)
    {
        _waitingWeight -= WeightOf(entry);
        _lost++;
        _done++;
    }

    private void PutTheEngineFirst()
    {
        int ofTheMods = 0;
        foreach (EngineLogEntry entry in _waiting)
        {
            if (entry.Stream == EngineLogStream.Output)
                ofTheMods++;
        }
        if (ofTheMods == 0)
            return;

        var behind = new Queue<EngineLogEntry>();
        for (int left = _waiting.Count; left > 0; left--)
        {
            EngineLogEntry entry = _waiting.Dequeue();
            if (entry.Stream == EngineLogStream.Error)
                _waiting.Enqueue(entry);
            else if (ofTheMods-- > KeptAtTheEnd)
                Lose(entry);
            else
                behind.Enqueue(entry);
        }
        foreach (EngineLogEntry entry in behind)
            _waiting.Enqueue(entry);
    }

    private void StartServer()
    {
        int number = ++_server;
        _serverRuns = true;
        try
        {
            // Unsafe, because nothing of the caller, who can be a mod, may live as long as the thread.
            new Thread(() => Serve(number)) { IsBackground = true, Name = "EngineLog" }.UnsafeStart();
        }
        catch (Exception)
        {
            // Without a thread the entries stay readable, and the next one tries again.
            _serverRuns = false;
        }
    }

    // One stream at most is given up: with both caught nobody is left who could read anything.
    private void GiveUpACaughtThread()
    {
        if (_busyWith is null || _caught is not null || Stopwatch.GetElapsedTime(_busySince) < CaughtAfter)
            return;
        _caught = _busyWith;
        _busyWith = null;
        _lost++;
        _done++;
        StartServer();
    }

    // Set once and then left alone until it goes off, so that a line costs no timer.
    private void WatchTheServer()
    {
        if (_isWatched || _busyWith is null || _caught is not null || _waiting.Count == 0)
            return;
        TimeSpan left = CaughtAfter - Stopwatch.GetElapsedTime(_busySince);
        _watch.Change(System.Math.Max(0L, (long)left.TotalMilliseconds + 1L), Timeout.Infinite);
        _isWatched = true;
    }

    private void LookAfterTheServer()
    {
        lock (_gate)
        {
            _isWatched = false;
            GiveUpACaughtThread();
            WatchTheServer();
        }
    }

    private void Serve(int number)
    {
        while (true)
        {
            EngineLogEntry entry;
            long lost;
            lock (_gate)
            {
                while (_waiting.Count == 0)
                {
                    if (!Monitor.Wait(_gate, IdleAfter) && _waiting.Count == 0)
                    {
                        _serverRuns = false;
                        return;
                    }
                }
                entry = _waiting.Dequeue();
                _waitingWeight -= WeightOf(entry);
                if (entry.Stream == _caught)
                {
                    _lost++;
                    Finish();
                    continue;
                }
                lost = _lost;
                _lost = 0;
                _busyWith = entry.Stream;
                _busySince = Stopwatch.GetTimestamp();
                WatchTheServer();
            }

            if (lost > 0)
                PutOut(entry.Stream, $"[WARNING][log] {lost} lines before this one are lost: nobody took them in time.");
            PutOut(entry.Stream, entry.Line);

            lock (_gate)
            {
                if (number != _server)
                {
                    // The stream moves again, and the thread that took over serves it from now on.
                    _caught = null;
                    return;
                }
                _busyWith = null;
                Finish();
            }
        }
    }

    private void Finish()
    {
        _done++;
        _late = false;
        Monitor.PulseAll(_gate);
    }

    private void PutOut(EngineLogStream stream, string line)
    {
        try
        {
            (stream == EngineLogStream.Output ? _output() : _error()).WriteLine(line);
        }
        catch (Exception)
        {
            // An exception that leaves a thread ends the process, and this one only reports.
        }
    }

    private bool WaitUntilOut(TimeSpan limit, bool whateverHappenedBefore, bool theEngineFirst = false)
    {
        long start = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            long last = _written;
            if (_late && !whateverHappenedBefore)
                return _done >= last;

            while (true)
            {
                // Each time anew: another thread can go on writing.
                if (theEngineFirst)
                    PutTheEngineFirst();
                if (_done >= last)
                    return true;

                TimeSpan left = limit - Stopwatch.GetElapsedTime(start);
                if (left <= TimeSpan.Zero)
                {
                    _late = true;
                    return false;
                }

                // In short waits: in a process that ends, the thread of the timer can be late.
                Monitor.Wait(_gate, left < LastWordWait ? left : LastWordWait);
                GiveUpACaughtThread();
            }
        }
    }
}
