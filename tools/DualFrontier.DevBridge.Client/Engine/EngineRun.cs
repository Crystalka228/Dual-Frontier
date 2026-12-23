using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>
/// One started engine: its keeper, its display and its process, as the record in the run directory
/// names them. A tool that started it owns it until <see cref="Release"/>; a later tool opens it again
/// by the directory and the identities it was given. Only processes whose start time was read are signalled.
/// </summary>
public sealed class EngineRun : IEngineObserver, IAsyncDisposable
{
    /// <summary>How far back the cause of an end is looked for: a stack trace follows the line that names it.</summary>
    internal const int CauseLines = 400;

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(20);

    private Process? _keeperProcess;

    // What the record said when it was last read: it may be gone at the next look.
    private KeeperRecord _seen = KeeperRecord.Empty;

    internal EngineRun(string directory, ProcessIdentity keeper, Process? keeperProcess)
    {
        Directory = directory;
        Keeper = keeper;
        _keeperProcess = keeperProcess;
    }

    public string Directory { get; }

    public ProcessIdentity Keeper { get; }

    public string SocketPath => Path.Combine(Directory, "s");

    public string EngineLogPath => Path.Combine(Directory, "engine.log");

    /// <summary>The engine process, once the keeper has started it.</summary>
    public ProcessIdentity? Engine => Record.Engine;

    public ProcessIdentity? Display => Record.Display;

    public string? DisplayNumber => Record.DisplayNumber;

    public int? ExitCode => Record.ExitCode;

    public bool EngineAlive => Record is { ExitCode: null, Engine: { IsAlive: true } };

    internal KeeperRecord Record => _seen = KeeperRecord.Read(Path.Combine(Directory, KeeperRecord.FileName)).Over(_seen);

    /// <summary>
    /// A run that another process started. <paramref name="engine"/> and <paramref name="display"/> are used
    /// when the record of the run does not name them.
    /// </summary>
    public static EngineRun Open(
        string directory, ProcessIdentity keeper, ProcessIdentity? engine = null, ProcessIdentity? display = null)
        => new(directory, keeper, null) { _seen = KeeperRecord.Empty with { Engine = engine, Display = display } };

    public IReadOnlyList<string> LogTail(int maxLines, string? filter = null)
        => LogFile.Tail(EngineLogPath, maxLines, filter);

    /// <summary>Leaves the engine running after this process ends; a later one stops it.</summary>
    public void Release()
    {
        if (_keeperProcess is null)
        {
            return;
        }

        try
        {
            _keeperProcess.StandardInput.Write("keep\n");
            _keeperProcess.StandardInput.Close();
        }
        catch (IOException)
        {
            // A keeper that is gone has nothing left to keep.
        }

        _keeperProcess.Dispose();
        _keeperProcess = null;
    }

    /// <summary>The exit code, or null when the engine still runs after the timeout or nobody saw it end.</summary>
    public async Task<int?> WaitForExitAsync(TimeSpan timeout, CancellationToken cancellation = default)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (true)
        {
            KeeperRecord record = Record;
            if (record.ExitCode is not null)
            {
                return record.ExitCode;
            }

            // Without a keeper nobody will write the code.
            bool nobodyWillSay = !Keeper.IsAlive && record.Engine is not { IsAlive: true };
            if (nobodyWillSay || clock.Elapsed >= timeout)
            {
                return Record.ExitCode;
            }

            await Task.Delay(Poll, cancellation).ConfigureAwait(false);
        }
    }

    public async Task<EngineLoss> DescribeLossAsync(string detail, TimeSpan settle, CancellationToken cancellation)
    {
        int? code = await WaitForExitAsync(settle, cancellation).ConfigureAwait(false);
        if (!System.IO.Directory.Exists(Directory))
        {
            detail += $"; the run directory {Directory} is gone, and the socket with it";
        }

        return new EngineLoss(EngineAlive, code, LogTail(CauseLines), detail);
    }

    /// <summary>
    /// Waits for the keeper to take the display down, and ends what stays: a keeper that was killed has left
    /// the display behind.
    /// </summary>
    public async Task CloseAsync(CancellationToken cancellation = default)
    {
        if (!await KeeperEndsAsync(Grace, cancellation).ConfigureAwait(false))
        {
            Kill();
        }

        Display?.Kill();
        TryDelete(SocketPath);

        // The part of a killed keeper that watches the pipe waits for its end.
        _keeperProcess?.StandardInput.Close();
        _keeperProcess?.Dispose();
        _keeperProcess = null;
    }

    /// <summary>
    /// Ends the engine at once, then the display and the keeper. The keeper is given time to take the
    /// display down in good order and to write the exit code.
    /// </summary>
    public void Kill()
    {
        KeeperRecord record = Record;
        record.Engine?.Kill();

        // An owner also closes its pipe: the keeper then ends its whole group, what it has not recorded
        // yet included.
        _keeperProcess?.StandardInput.Close();
        Stopwatch clock = Stopwatch.StartNew();
        while (Keeper.IsAlive && clock.Elapsed < Grace)
        {
            Thread.Sleep(Poll);
        }

        record = Record;
        record.Engine?.Kill();
        record.Display?.Kill();
        Keeper.Kill();
    }

    /// <summary>A run still owned ends with its owner.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_keeperProcess is null)
        {
            return;
        }

        if (Keeper.IsAlive || EngineAlive)
        {
            Kill();
        }

        await CloseAsync().ConfigureAwait(false);
    }

    /// <summary>What a crash of the owner does to the keeper: its input ends without a word.</summary>
    internal void CloseOwnerPipe()
    {
        _keeperProcess?.StandardInput.Close();
    }

    private async Task<bool> KeeperEndsAsync(TimeSpan timeout, CancellationToken cancellation)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (Keeper.IsAlive)
        {
            if (clock.Elapsed >= timeout)
            {
                return false;
            }

            await Task.Delay(Poll, cancellation).ConfigureAwait(false);
        }

        return true;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover socket file harms nothing.
        }
    }
}
