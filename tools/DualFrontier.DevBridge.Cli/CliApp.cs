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
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Verdicts;
using DualFrontier.Runtime.Assets;

namespace DualFrontier.DevBridge.Cli;

/// <summary>
/// The commands. Each call attaches to the engine that <c>start</c> left running, does one thing and
/// prints a verdict first; what went wrong is kept with the run for the verdict of <c>stop</c>.
/// </summary>
internal sealed partial class CliApp
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly CliContext _context;
    private readonly CliArguments _args;
    private readonly string _commandLine;
    private readonly FileNotes _notes = new();

    // The run this command works on, once it is known.
    private TrackedRun? _tracked;

    private CliApp(CliContext context, CliArguments args, string commandLine)
    {
        _context = context;
        _args = args;
        _commandLine = commandLine;
    }

    public static async Task<int> RunAsync(IReadOnlyList<string> args, CliContext context)
    {
        Outcome outcome;
        CliApp? app = null;
        bool json = args.Contains("--json");
        try
        {
            CliArguments parsed = CliArguments.Parse(args);
            if (parsed.Has("help") || parsed.Command is null or "help")
            {
                context.Output.Write(Help.Text);
                return parsed.Command is null && !parsed.Has("help") ? 2 : 0;
            }

            app = new CliApp(context, parsed, string.Join(' ', args));
            outcome = await app.DispatchAsync().ConfigureAwait(false);
        }
        catch (UsageException ex)
        {
            outcome = Outcome.Wrong(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PngDecoderException)
        {
            // A file the caller named, or the state directory before anything was started or asked. A file of
            // a run never comes here: it is a note below the verdict.
            outcome = Outcome.Wrong(ex.Message);
        }
        catch (Exception ex)
        {
            outcome = app?.Failed(ex) ?? Outcome.OfTheTool(ex);
        }

        outcome = outcome with { Notes = app?._notes.Take() ?? [] };
        context.Output.Write(json ? outcome.ToJson() : outcome.ToText());
        return outcome.ExitCode;
    }

    private Task<Outcome> DispatchAsync()
        => _args.Command switch
        {
            "start" => StartAsync(),
            "status" => StatusAsync(),
            "shot" => ShotAsync(),
            "pause" => TimeAsync(client => client.PauseAsync(), (run, sim) => run.Paused(true, sim)),
            "resume" => TimeAsync(client => client.ResumeAsync(), (run, sim) => run.Paused(false, sim)),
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

    private RunStore Store() => new(Path.GetFullPath(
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

    private static UsageException NoEngine() => new("no engine is running; `start` one");

    private Outcome? Failed(Exception exception)
        => _tracked is null
            ? null
            : new Outcome { Verdict = _tracked.ToolFailed(exception, _commandLine), Text = "`stop` closes the run\n" };

    /// <summary>The run that <c>start</c> kept.</summary>
    private TrackedRun Kept()
    {
        RunStore store = Store();
        return _tracked = TrackedRun.Open(store.Load() ?? throw NoEngine(), store, _notes);
    }

    /// <summary>
    /// Attaches to the kept engine and runs <paramref name="action"/>; an engine that is gone is a verdict
    /// of its own.
    /// </summary>
    private async Task<Outcome> WithEngineAsync(Func<Attachment, Task<Outcome>> action)
    {
        DevBridgeClientOptions clientOptions = ClientOptions();
        TrackedRun tracked = Kept();
        if (!tracked.Run.EngineAlive)
        {
            return Problem(await tracked.GoneAsync($"before `{_commandLine}`").ConfigureAwait(false));
        }

        BridgeResult<DevBridgeClient> connected = await tracked.AttachAsync(clientOptions).ConfigureAwait(false);
        if (!connected.IsOk)
        {
            return Problem(tracked.Explain(connected, "attaching"));
        }

        await using Attachment attachment = new(tracked) { Client = connected.Value };
        return await action(attachment).ConfigureAwait(false);
    }

    private static Outcome Problem<T>(Attachment attachment, BridgeResult<T> answer, string during)
        => Problem(attachment.Tracked.Explain(answer, during));

    private static Outcome Problem(CallProblem problem)
        => problem.Verdict is null
            ? Outcome.Wrong(problem.Refusal!)
            : new Outcome { Verdict = problem.Verdict, Text = "`stop` closes the run\n" };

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
