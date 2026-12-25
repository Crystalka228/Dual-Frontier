using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>
/// Starts a virtual display and on it the Launcher with the bridge, and attaches a client. The two are
/// children of a keeper script in a session of its own, which ends them when the tool that started them
/// dies before it released them.
/// </summary>
public static class EngineProcess
{
    // The address of a Unix socket holds 108 bytes, the closing zero included.
    private const int MaxSocketPathBytes = 107;

    private const string Starting = "starting the engine";

    public static async Task<EngineStart> StartAsync(
        EngineProcessOptions options, CancellationToken cancellation = default)
    {
        IReadOnlyList<string>? command = options.EngineCommand;
        string? workingDirectory = null;
        if (command is null)
        {
            if (options.Launcher is null || !File.Exists(options.Launcher))
            {
                return Refuse(
                    $"no built Launcher was found{(options.Launcher is null ? "" : " at " + options.Launcher)}; " +
                    $"name it (--launcher, or {LauncherLocator.Variable}) or build it:\n{LauncherLocator.BuildCommands}");
            }

            if (!LauncherLocator.HasBridge(options.Launcher))
            {
                return Refuse(
                    $"the Launcher at {options.Launcher} was built without the development bridge; build it with:\n" +
                    LauncherLocator.BuildCommands);
            }

            command = [DotnetHost(), options.Launcher];
            workingDirectory = Path.GetDirectoryName(options.Launcher);
        }

        string directory = Path.GetFullPath(options.RunDirectory);
        string socket = Path.Combine(directory, "s");
        if (Encoding.UTF8.GetByteCount(socket) > MaxSocketPathBytes)
        {
            return Refuse($"the path {socket} is too long for a socket; choose a shorter directory");
        }

        PrivateDirectory.Create(directory);
        EngineRun run;
        try
        {
            run = StartKeeper(options, directory, socket, command, workingDirectory);
        }
        catch (Win32Exception ex)
        {
            return new EngineStart(
                new EngineRun(directory, default, null), null,
                new RunFailure(
                    FailureCodes.StartFailed, $"{options.KeeperCommand[0]} could not be run, so nothing was started",
                    Starting, ex.Message),
                null);
        }

        try
        {
            (DevBridgeClient? client, RunFailure? failure) =
                await AttachAsync(run, options, cancellation).ConfigureAwait(false);
            if (client is not null)
            {
                return new EngineStart(run, client, null, null);
            }

            run.Kill();
            await run.CloseAsync(CancellationToken.None).ConfigureAwait(false);
            return new EngineStart(run, null, failure, null);
        }
        catch
        {
            run.Kill();
            await run.CloseAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<(DevBridgeClient?, RunFailure?)> AttachAsync(
        EngineRun run, EngineProcessOptions options, CancellationToken cancellation)
    {
        Stopwatch clock = Stopwatch.StartNew();
        string lastProblem = "the socket did not appear";
        while (true)
        {
            // In this order: what a keeper wrote before it ended is then in the record.
            bool keeperGone = !run.Keeper.IsAlive;
            KeeperRecord record = run.Record;
            if (record.DisplayFailed)
            {
                string last = LastLine(Path.Combine(run.Directory, "display.log"));
                string display = options.DisplayCommand[0];
                return (null, new RunFailure(
                    FailureCodes.StartFailed,
                    last.Contains($"{display}: command not found", StringComparison.Ordinal)
                        ? $"the virtual display did not start: {display} is not installed or not on the PATH"
                        : "the virtual display did not start",
                    Starting,
                    "the display server ended at once" + last));
            }

            if (record.ExitCode is int code)
            {
                return (null, RunFailures.EndedAtTheStart(code, run.LogTail(EngineRun.CauseLines), Starting));
            }

            if (keeperGone)
            {
                // The script opens its log before anything else.
                string log = Path.Combine(run.Directory, "keeper.log");
                return (null, new RunFailure(
                    FailureCodes.StartFailed,
                    record.Engine is null
                        ? "the engine could not be started"
                        : "the start was given up, because the keeper of the engine ended",
                    Starting,
                    File.Exists(log)
                        ? "the keeper of the processes ended" + LastLine(log)
                        : $"the keeper script did not run; is {options.KeeperCommand[^1]} installed?"));
            }

            // Not before the keeper has written who the engine is: every later question about the run
            // goes by that line.
            if (record.Engine is not null && File.Exists(run.SocketPath))
            {
                BridgeResult<DevBridgeClient> attached = await DevBridgeClient
                    .ConnectAsync(run.SocketPath, options.Client, run, cancellation)
                    .ConfigureAwait(false);
                if (attached.IsOk)
                {
                    return (attached.Value, null);
                }

                if (attached.Outcome == BridgeOutcome.Broken)
                {
                    return (null, new RunFailure(
                        FailureCodes.BridgeFailed, "the bridge does not speak this tool's contract", Starting,
                        attached.Message));
                }

                // Bound and not yet listening, or the engine ending: the record tells which.
                lastProblem = attached.Message;
            }

            if (clock.Elapsed >= options.StartTimeout)
            {
                if (record.Engine is null)
                {
                    return (null, new RunFailure(
                        FailureCodes.StartFailed, "the virtual display did not become ready", Starting,
                        $"waited {options.StartTimeout.TotalSeconds:0} seconds" +
                        LastLine(Path.Combine(run.Directory, "display.log"))));
                }

                return (null, RunFailures.StillThereAfterRefusal(
                    run.LogTail(EngineRun.CauseLines), Starting, options.StartTimeout) ?? new RunFailure(
                    FailureCodes.StartFailed,
                    "the engine runs but the bridge did not answer",
                    Starting,
                    $"waited {options.StartTimeout.TotalSeconds:0} seconds: {lastProblem}. " +
                    "A Launcher built without the bridge behaves so; build it with -p:DevBridge=true"));
            }

            await Task.Delay(50, cancellation).ConfigureAwait(false);
        }
    }

    private static EngineRun StartKeeper(
        EngineProcessOptions options,
        string directory,
        string socket,
        IReadOnlyList<string> command,
        string? workingDirectory)
    {
        string script = Path.Combine(directory, "keeper.sh");
        using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("keeper.sh")!)
        using (FileStream file = File.Create(script))
        {
            resource.CopyTo(file);
        }

        ProcessStartInfo start = new(options.KeeperCommand[0])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory ?? directory,
        };
        foreach (string word in options.KeeperCommand.Skip(1))
        {
            start.ArgumentList.Add(word);
        }

        start.ArgumentList.Add(script);
        start.ArgumentList.Add(directory);
        foreach (string word in options.DisplayCommand)
        {
            start.ArgumentList.Add(word);
        }

        start.ArgumentList.Add("--");
        foreach (string word in command)
        {
            start.ArgumentList.Add(word);
        }

        start.ArgumentList.Add($"--dev-bridge={socket}");
        if (options.Paused)
        {
            start.ArgumentList.Add("--dev-bridge-paused");
        }

        if (options.StartInMenu)
        {
            start.ArgumentList.Add("--dev-bridge-menu");
        }

        // A path that is not absolute does not count there, and the home of the user would take its place.
        start.Environment["XDG_CONFIG_HOME"] = Path.GetFullPath(options.ConfigHome ?? Path.Combine(directory, "config"));

        // A Wayland session would take the window away from the virtual display. The software driver
        // gives equal pictures on one machine; the real card needs the software presentation path there.
        start.Environment.Remove("WAYLAND_DISPLAY");
        start.Environment.Remove("VK_LOADER_DRIVERS_SELECT");
        start.Environment.Remove("MESA_VK_WSI_DEBUG");
        if (options.UseGpu)
        {
            start.Environment["MESA_VK_WSI_DEBUG"] = "sw";
        }
        else
        {
            start.Environment["VK_LOADER_DRIVERS_SELECT"] = "*lvp*";
        }

        Process keeper = Process.Start(start)!;
        keeper.StandardOutput.Close();
        keeper.StandardError.Close();
        ProcessIdentity identity = ProcessIdentity.Of(keeper.Id) ?? new ProcessIdentity(keeper.Id, 0);
        return new EngineRun(directory, identity, keeper);
    }

    private static string DotnetHost()
    {
        string? own = Environment.ProcessPath;
        if (own is not null && Path.GetFileName(own) == "dotnet")
        {
            return own;
        }

        string? root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        return root is not null && File.Exists(Path.Combine(root, "dotnet")) ? Path.Combine(root, "dotnet") : "dotnet";
    }

    private static string LastLine(string path)
    {
        IReadOnlyList<string> tail = LogFile.Tail(path, 1);
        return tail.Count == 0 ? string.Empty : $"; it said: {tail[0]}";
    }

    private static EngineStart Refuse(string reason) => new(null, null, null, reason);
}
