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

namespace DualFrontier.DevBridge.Cli;

internal sealed partial class CliApp
{
    private async Task<Outcome> StatusAsync()
    {
        _args.Allow(0, 0);
        return await WithEngineAsync(async attachment =>
        {
            BridgeResult<EngineStatus> read = await attachment.Client!.StatusAsync().ConfigureAwait(false);
            if (!read.IsOk)
            {
                return Problem(attachment, read, _commandLine);
            }

            EngineStatus status = read.Value!;
            attachment.State.Tick = status.Tick;
            if (status.Degraded)
            {
                attachment.State.Add(RunFailures.Degraded(status, $"seen by `{_commandLine}`"));
            }

            Store().Save(attachment.State);

            StringBuilder text = new();
            text.Append($"tick {status.Tick}, {(status.Paused ? "paused" : "running")}, health {status.Health}\n");
            foreach (HealthReason reason in status.Reasons)
            {
                text.Append($"  fault at tick {reason.Tick} in {reason.Mod ?? reason.Source}: {reason.Fault} ({reason.Advice})\n");
            }

            text.Append($"mods ({status.Mods.Count}):\n");
            foreach (ModState mod in status.Mods)
            {
                text.Append($"  {mod.Id} {mod.Version} {mod.State}{(mod.Fault is null ? "" : ": " + mod.Fault)}\n");
            }

            text.Append($"systems ({status.Systems.Count}):\n");
            foreach (SystemState system in status.Systems)
            {
                text.Append($"  phase {system.Phase}  {system.Name}  ({system.Owner})\n");
            }

            return new Outcome
            {
                Verdict = status.Degraded
                    ? Judged(attachment.State, attachment.Run, RunFailures.Degraded(status, $"seen by `{_commandLine}`"))
                    : Judged(attachment, "the engine is healthy", $"tick {status.Tick}"),
                Text = text.ToString(),
                Result = JsonSerializer.SerializeToNode(status, JsonOptions),
            };
        }).ConfigureAwait(false);
    }

    private async Task<Outcome> ShotAsync()
    {
        _args.Allow(0, 0, "out");
        return await WithEngineAsync(async attachment =>
        {
            BridgeResult<FrameImage> shot = await attachment.Client!.CaptureFrameAsync().ConfigureAwait(false);
            if (!shot.IsOk)
            {
                return Problem(attachment, shot, _commandLine);
            }

            FrameImage frame = shot.Value!;
            string path = _args.Value("out") is string named
                ? Path.GetFullPath(named, _context.CurrentDirectory)
                : Path.Combine(attachment.Run.Directory, $"shot-t{frame.Tick}-f{frame.FrameIndex}.png");
            frame.SavePng(path);
            KeepAsLast(attachment, frame);
            attachment.State.Tick = frame.Tick;
            Store().Save(attachment.State);
            return new Outcome
            {
                Verdict = Judged(attachment, "a picture was taken", $"tick {frame.Tick}"),
                Text = $"{path}\n{frame.Width}x{frame.Height}, tick {frame.Tick}, frame {frame.FrameIndex}\n",
                Result = new JsonObject
                {
                    ["path"] = path, ["width"] = frame.Width, ["height"] = frame.Height,
                    ["tick"] = frame.Tick, ["frameIndex"] = frame.FrameIndex,
                },
            };
        }).ConfigureAwait(false);
    }

    private async Task<Outcome> TimeAsync(Func<DevBridgeClient, Task<BridgeResult<SimState>>> ask, string did)
    {
        _args.Allow(0, 0);
        return await WithEngineAsync(attachment => SimOutcomeAsync(attachment, ask, did)).ConfigureAwait(false);
    }

    private async Task<Outcome> StepAsync()
    {
        _args.Allow(0, 1);
        int ticks = _args.Words.Count == 0 ? 1 : CliArguments.ParseInt("step", _args.Words[0], 1);
        return await WithEngineAsync(
            attachment => SimOutcomeAsync(attachment, client => client.StepAsync(ticks), "stepped")).ConfigureAwait(false);
    }

    private async Task<Outcome> SimOutcomeAsync(
        Attachment attachment, Func<DevBridgeClient, Task<BridgeResult<SimState>>> ask, string did)
    {
        BridgeResult<SimState> answer = await ask(attachment.Client!).ConfigureAwait(false);
        if (!answer.IsOk)
        {
            return Problem(attachment, answer, _commandLine);
        }

        SimState sim = answer.Value!;
        attachment.State.Tick = sim.Tick;
        Store().Save(attachment.State);
        List<string> owners = new();
        if ((sim.PauseOwners & DevBridgeContract.PausedByBridge) != 0)
        {
            owners.Add("the bridge");
        }

        if ((sim.PauseOwners & DevBridgeContract.PausedByEngine) != 0)
        {
            owners.Add("the engine itself");
        }

        string pause = owners.Count == 0 ? "running" : "paused by " + string.Join(" and ", owners);
        string ran = sim.TicksRun == 0 ? "" : $"ran {sim.TicksRun} ticks, ";
        return new Outcome
        {
            Verdict = Judged(attachment, $"{did}: {ran}tick {sim.Tick}, {pause}", $"tick {sim.Tick}"),
            Result = new JsonObject
            {
                ["tick"] = sim.Tick, ["pauseOwners"] = sim.PauseOwners, ["ticksRun"] = sim.TicksRun,
                ["paused"] = sim.Paused,
            },
        };
    }

    private async Task<Outcome> CameraAsync()
    {
        _args.Allow(0, 0, "x", "y", "zoom");
        float? x = _args.Float("x"), y = _args.Float("y"), zoom = _args.Float("zoom");
        return await WithEngineAsync(async attachment =>
        {
            BridgeResult<CameraView> camera = await attachment.Client!.CameraAsync().ConfigureAwait(false);
            if (camera.IsOk && (x ?? y ?? zoom) is not null)
            {
                CameraView now = camera.Value!;
                camera = await attachment.Client.SetCameraAsync(x ?? now.X, y ?? now.Y, zoom ?? now.Zoom)
                    .ConfigureAwait(false);
            }

            if (!camera.IsOk)
            {
                return Problem(attachment, camera, _commandLine);
            }

            CameraView view = camera.Value!;
            return new Outcome
            {
                Verdict = Judged(attachment, "the camera was read", "camera"),
                Text = string.Create(
                    CultureInfo.InvariantCulture,
                    $"x {view.X}, y {view.Y}, zoom {view.Zoom}, window {view.ViewportWidth}x{view.ViewportHeight}\n"),
                Result = JsonSerializer.SerializeToNode(view, JsonOptions),
            };
        }).ConfigureAwait(false);
    }

    private async Task<Outcome> ComponentsAsync()
    {
        _args.Allow(0, 0);
        return await WithEngineAsync(async attachment =>
        {
            BridgeResult<IReadOnlyList<ComponentInfo>> list =
                await attachment.Client!.ComponentListAsync().ConfigureAwait(false);
            if (!list.IsOk)
            {
                return Problem(attachment, list, _commandLine);
            }

            StringBuilder text = new();
            foreach (ComponentInfo component in list.Value!)
            {
                text.Append($"{component.Id,4}  {component.Name}  ({component.Owner}, {component.Size} bytes, {component.Rows} rows)\n");
            }

            return new Outcome
            {
                Verdict = Judged(attachment, $"{list.Value.Count} component types", "components"),
                Text = text.ToString(),
                Result = JsonSerializer.SerializeToNode(list.Value, JsonOptions),
            };
        }).ConfigureAwait(false);
    }

    private async Task<Outcome> EntitiesAsync()
    {
        _args.Allow(1, 1, "offset", "limit");
        string name = _args.Words[0];
        int offset = _args.Int("offset", 0) ?? 0;
        int limit = _args.Int("limit", 0) ?? 20;
        return await WithEngineAsync(async attachment =>
        {
            BridgeResult<EntityPage> page =
                await attachment.Client!.EntityQueryAsync(name, offset, limit).ConfigureAwait(false);
            if (!page.IsOk)
            {
                return Problem(attachment, page, _commandLine);
            }

            string[] entities = page.Value!.Entities.Select(e => e.ToString()).ToArray();
            JsonArray array = new();
            foreach (string entity in entities)
            {
                array.Add(entity);
            }

            return new Outcome
            {
                Verdict = Judged(attachment, $"{page.Value.Total} entities hold {name}", "entities"),
                Text = entities.Length == 0 ? "" : string.Join('\n', entities) + "\n",
                Result = new JsonObject { ["total"] = page.Value.Total, ["entities"] = array },
            };
        }).ConfigureAwait(false);
    }

    private async Task<Outcome> ReadAsync()
    {
        _args.Allow(2, 2);
        string name = _args.Words[0];
        if (!EntityRef.TryParse(_args.Words[1], out EntityRef entity))
        {
            throw new UsageException($"an entity is index:version or its number, not \"{_args.Words[1]}\"");
        }

        return await WithEngineAsync(async attachment =>
        {
            BridgeResult<ComponentValue> value =
                await attachment.Client!.ComponentReadAsync(entity, name).ConfigureAwait(false);
            if (!value.IsOk)
            {
                return Problem(attachment, value, _commandLine);
            }

            ComponentValue component = value.Value!;
            string fields = JsonSerializer.Serialize(component.Fields, new JsonSerializerOptions { WriteIndented = true });
            return new Outcome
            {
                Verdict = Judged(attachment, $"read {component.Component} of {component.Entity}", "read"),
                Text = $"{component.Component} of {component.Entity} ({component.Owner})\n{fields}\n",
                Result = new JsonObject
                {
                    ["entity"] = component.Entity.ToString(), ["component"] = component.Component,
                    ["owner"] = component.Owner, ["fields"] = JsonNode.Parse(component.Fields.GetRawText()),
                },
            };
        }).ConfigureAwait(false);
    }

    private async Task<Outcome> LogAsync()
    {
        _args.Allow(0, 0, "lines", "filter");
        int lines = _args.Int("lines", 1) ?? 40;
        string? filter = _args.Value("filter");
        DevBridgeClientOptions clientOptions = ClientOptions();
        StateStore store = Store();
        SessionState state = store.Load() ?? throw NoEngine();
        EngineRun run = EngineRun.Open(state.RunDirectory, new ProcessIdentity(state.KeeperPid, state.KeeperStart));

        // A dead engine, or one that does not answer, still has its log file.
        if (run.EngineAlive)
        {
            BridgeResult<DevBridgeClient> connected =
                await DevBridgeClient.ConnectAsync(run.SocketPath, clientOptions, run).ConfigureAwait(false);
            if (connected.IsOk)
            {
                await using DevBridgeClient client = connected.Value!;
                BridgeResult<IReadOnlyList<string>> tail = await client.LogTailAsync(lines, filter).ConfigureAwait(false);
                if (tail.IsOk)
                {
                    return LogOutcome(
                        Judged(new Attachment(state, run), $"{tail.Value!.Count} lines from the engine", "log"),
                        tail.Value);
                }
            }
        }

        IReadOnlyList<string> file = run.LogTail(lines, filter);
        RunVerdict verdict = run.EngineAlive
            ? Judged(new Attachment(state, run), $"{file.Count} lines from the log file", "log")
            : Judged(state, run, await DeathAsync(state, run, "before `log`").ConfigureAwait(false));
        store.Save(state);
        return LogOutcome(verdict, file);
    }

    private static Outcome LogOutcome(RunVerdict verdict, IReadOnlyList<string> lines)
    {
        JsonArray array = new();
        foreach (string line in lines)
        {
            array.Add(line);
        }

        return new Outcome
        {
            Verdict = verdict,
            Text = string.Join('\n', lines) + "\n",
            Result = new JsonObject { ["lines"] = array },
        };
    }
}
