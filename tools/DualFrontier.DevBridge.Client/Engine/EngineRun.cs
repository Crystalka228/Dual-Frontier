using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>
/// One started engine: its keeper, its display and its process, as the record in the run directory
/// names them. A tool that started it owns it until <see cref="Release"/>; a later tool opens it again
/// by the directory and the keeper's identity. Only processes whose start time was read are signalled.
/// </summary>
public sealed class EngineRun : IEngineObserver, IAsyncDisposable
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(20);

    private Process? _keeperProcess;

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

    internal KeeperRecord Record => KeeperRecord.Read(Path.Combine(Directory, "record"));

    /// <summary>A run that another process started.</summary>
    public static EngineRun Open(string directory, ProcessIdentity keeper) => new(directory, keeper, null);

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
        return new EngineLoss(EngineAlive, code, LogTail(40), detail);
    }

    /// <summary>
    /// Ends the engine in good order through <paramref name="client"/>, by force when it does not end,
    /// and says what was wrong. Without a client the engine can only be ended by force.
    /// </summary>
    public async Task<StopReport> StopAsync(
        DevBridgeClient? client, TimeSpan quitTimeout, CancellationToken cancellation = default)
    {
        List<RunFailure> failures = new();
        FrameImage? frame = null;
        EngineStatus? status = null;
        bool asked = false;

        if (!EngineAlive)
        {
            int? ended = await WaitForExitAsync(Grace, cancellation).ConfigureAwait(false);
            failures.Add(RunFailures.Ended(ended, LogTail(40), "before the stop"));
        }
        else if (client is not null)
        {
            BridgeResult<FrameImage> picture = await client.CaptureFrameAsync(cancellation).ConfigureAwait(false);
            frame = picture.Value;
            Add(failures, RunFailures.Of(picture, "taking the last picture"));
            if (picture.Outcome != BridgeOutcome.Lost)
            {
                BridgeResult<EngineStatus> state = await client.StatusAsync(cancellation).ConfigureAwait(false);
                status = state.Value;
                Add(failures, RunFailures.Of(state, "reading the status at the stop"));
                if (status is { Degraded: true })
                {
                    Add(failures, RunFailures.Degraded(status, "seen at the stop"));
                }

                if (state.Outcome != BridgeOutcome.Lost)
                {
                    BridgeResult<bool> quit = await client.QuitAsync(cancellation).ConfigureAwait(false);
                    asked = true;

                    // A connection that ends right after the request is the engine leaving.
                    if (quit.Outcome != BridgeOutcome.Lost)
                    {
                        Add(failures, RunFailures.Of(quit, "asking the engine to quit"));
                        asked = quit.IsOk;
                    }
                }
            }
        }

        int? code = await WaitForExitAsync(asked ? quitTimeout : TimeSpan.Zero, cancellation).ConfigureAwait(false);
        if (code is null && EngineAlive)
        {
            Add(failures, new RunFailure(
                FailureCodes.EngineKilled,
                "the engine had to be killed",
                "stopping it",
                asked
                    ? $"it did not end within {quitTimeout.TotalSeconds:0} seconds of being asked to quit"
                    : "it could not be asked to quit"));
            Kill();
        }
        else if (code is not null and not 0 && !Has(failures, FailureCodes.EngineCrashed))
        {
            Add(failures, new RunFailure(
                FailureCodes.EngineCrashed, "the engine crashed", "shutting down",
                ExitWords.Explain(code) + RunFailures.Cause(LogTail(40))));
        }

        await CloseAsync(cancellation).ConfigureAwait(false);
        return new StopReport(failures, frame, status, code);
    }

    /// <summary>Waits for the keeper to take the display down, and ends what stays.</summary>
    public async Task CloseAsync(CancellationToken cancellation = default)
    {
        if (!await KeeperEndsAsync(Grace, cancellation).ConfigureAwait(false))
        {
            Kill();
        }

        TryDelete(SocketPath);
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

        if (Keeper.IsAlive)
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

    private static void Add(List<RunFailure> failures, RunFailure? failure)
    {
        if (failure is not null)
        {
            failures.Add(failure);
        }
    }

    private static bool Has(List<RunFailure> failures, string code) => failures.Exists(f => f.Code == code);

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
