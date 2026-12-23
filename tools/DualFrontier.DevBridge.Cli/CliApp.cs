using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Verdicts;
using DualFrontier.Runtime.Assets;

namespace DualFrontier.DevBridge.Cli;

/// <summary>
/// The commands. Each call attaches to the engine that <c>start</c> left running, does one thing and
/// prints a verdict first; what went wrong is kept with the run for the verdict of <c>stop</c>.
/// </summary>
internal sealed partial class CliApp
{
    private static readonly TimeSpan SettleAfterEnd = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly CliContext _context;
    private readonly CliArguments _args;
    private readonly string _commandLine;

    private CliApp(CliContext context, CliArguments args, string commandLine)
    {
        _context = context;
        _args = args;
        _commandLine = commandLine;
    }

    public static async Task<int> RunAsync(IReadOnlyList<string> args, CliContext context)
    {
        Outcome outcome;
        bool json = args.Contains("--json");
        try
        {
            CliArguments parsed = CliArguments.Parse(args);
            if (parsed.Has("help") || parsed.Command is null or "help")
            {
                context.Output.Write(Help.Text);
                return parsed.Command is null && !parsed.Has("help") ? 2 : 0;
            }

            outcome = await new CliApp(context, parsed, string.Join(' ', args)).DispatchAsync().ConfigureAwait(false);
        }
        catch (UsageException ex)
        {
            outcome = Outcome.Wrong(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PngDecoderException)
        {
            // A file the caller named, or the state directory: nothing of the engine.
            outcome = Outcome.Wrong(ex.Message);
        }

        context.Output.Write(json ? outcome.ToJson() : outcome.ToText());
        return outcome.ExitCode;
    }

    private Task<Outcome> DispatchAsync()
        => _args.Command switch
        {
            "start" => StartAsync(),
            "status" => StatusAsync(),
            "shot" => ShotAsync(),
            "pause" => TimeAsync(client => client.PauseAsync(), "paused"),
            "resume" => TimeAsync(client => client.ResumeAsync(), "released the pause"),
            "step" => StepAsync(),
            "camera" => CameraAsync(),
            "components" => ComponentsAsync(),
            "entities" => EntitiesAsync(),
            "read" => ReadAsync(),
            "log" => LogAsync(),
            "compare" => CompareAsync(),
            "stop" => StopAsync(),
            _ => throw new UsageException($"there is no command `{_args.Command}`; see --help"),
        };

    private StateStore Store() => new(Path.GetFullPath(
        _args.Value("state") ?? _context.StateDirectory, _context.CurrentDirectory));

    private DevBridgeClientOptions ClientOptions()
    {
        int? wait = _args.Int("wait", 1);
        DevBridgeClientOptions options = new();
        return wait is null
            ? options
            : options with
            {
                PendingDeadline = TimeSpan.FromSeconds(wait.Value),
                ReplyTimeout = TimeSpan.FromSeconds(wait.Value),
                ConnectTimeout = TimeSpan.FromSeconds(wait.Value),
                BusyDeadline = TimeSpan.FromSeconds(wait.Value),
            };
    }

    private static FailureExpectation? Expectation(string? text)
    {
        if (text is null)
        {
            return null;
        }

        return FailureExpectation.TryParse(text, out FailureExpectation? expected)
            ? expected
            : throw new UsageException(
                $"\"{text}\" names no failure; the codes are {string.Join(", ", FailureCodes.All)}");
    }

    private static UsageException NoEngine() => new("no engine is running; `start` one");

    /// <summary>
    /// Attaches to the kept engine and runs <paramref name="action"/>; an engine that is gone is a verdict
    /// of its own.
    /// </summary>
    private async Task<Outcome> WithEngineAsync(Func<Attachment, Task<Outcome>> action)
    {
        DevBridgeClientOptions clientOptions = ClientOptions();
        StateStore store = Store();
        SessionState state = store.Load() ?? throw NoEngine();
        EngineRun run = EngineRun.Open(state.RunDirectory, new ProcessIdentity(state.KeeperPid, state.KeeperStart));
        if (!run.EngineAlive)
        {
            return await GoneAsync(state, run, store).ConfigureAwait(false);
        }

        BridgeResult<DevBridgeClient> connected =
            await DevBridgeClient.ConnectAsync(run.SocketPath, clientOptions, run).ConfigureAwait(false);
        if (!connected.IsOk)
        {
            return Problem(new Attachment(state, run), connected, "attaching");
        }

        await using Attachment attachment = new(state, run) { Client = connected.Value };
        return await action(attachment).ConfigureAwait(false);
    }

    private async Task<Outcome> GoneAsync(SessionState state, EngineRun run, StateStore store)
    {
        RunFailure failure = await DeathAsync(state, run, $"before `{_commandLine}`").ConfigureAwait(false);
        store.Save(state);
        return new Outcome { Verdict = Judged(state, run, failure), Text = "`stop` closes the run\n" };
    }

    private static async Task<RunFailure> DeathAsync(SessionState state, EngineRun run, string where)
    {
        int? code = await run.WaitForExitAsync(SettleAfterEnd).ConfigureAwait(false);
        RunFailure failure = RunFailures.Ended(code, run.LogTail(40), where);

        // The first command that saw it is the one that tells where.
        RunFailure? seen = state.Failures.Find(f => f.Code == failure.Code);
        state.Add(seen ?? failure);
        return seen ?? failure;
    }

    private Outcome Problem<T>(Attachment attachment, BridgeResult<T> answer, string during)
    {
        string where = attachment.State.Tick is long tick ? $"during `{during}`, after tick {tick}" : $"during `{during}`";
        if (RunFailures.Of(answer, where) is not RunFailure failure)
        {
            return Outcome.Wrong(
                answer.Status == DevBridgeStatus.CondBusy
                    ? $"the engine is busy, try again: {Explain(answer)}"
                    : $"the engine refused ({answer.Status}): {Explain(answer)}");
        }

        attachment.State.Add(failure);
        Store().Save(attachment.State);
        return new Outcome
        {
            Verdict = Judged(attachment.State, attachment.Run, failure),
            Text = "`stop` closes the run\n",
        };

        static string Explain(BridgeResult<T> answer)
            => answer.Message.Length == 0 ? "it gave no reason" : answer.Message;
    }

    // One command's verdict: what was announced at the start counts, and it is not yet due.
    private static RunVerdict Judged(SessionState state, EngineRun run, RunFailure failure)
        => RunVerdict.Judge(
            [failure], Expectation(state.Expect), runEnded: false, failure.What, failure.Where, state.LastFrame,
            run.LogTail(40));

    private static RunVerdict Judged(Attachment attachment, string intended, string where)
        => RunVerdict.Judge(
            [], Expectation(attachment.State.Expect), runEnded: false, intended, where, attachment.State.LastFrame, []);

    private static void KeepAsLast(Attachment attachment, FrameImage frame)
    {
        string path = Path.Combine(attachment.Run.Directory, "last-frame.png");
        frame.SavePng(path);
        attachment.State.LastFrame = path;
    }

    private static void TryRemove(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
