using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Verdicts;
using ModelContextProtocol.Protocol;

namespace DualFrontier.DevBridge.Mcp;

internal sealed partial class EngineHost
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>
    /// Reads the arguments of a tool, then asks the engine; an engine that is gone is a verdict of its own.
    /// </summary>
    private async Task<CallToolResult> WithEngineAsync(string tool, ToolArguments args, CancellationToken cancellation)
    {
        Running running = Attached(args);
        Func<DevBridgeClient, Task<CallToolResult>> ask = tool switch
        {
            "status" => client => StatusAsync(running, client, cancellation),
            "sim_pause" => Pause(running, args, cancellation),
            "sim_step" => Step(running, args, cancellation),
            "camera" => Camera(running, args, cancellation),
            "entities_query" => Entities(running, args, cancellation),
            "component_read" => Component(running, args, cancellation),
            "screenshot" => Screenshot(running, args, cancellation),
            "frame_compare" => Compare(running, args, cancellation),
            _ => throw new InvalidOperationException($"`{tool}` is listed and not served"),
        };

        if (!running.Tracked.Run.EngineAlive)
        {
            RunVerdict death = await running.Tracked.DiedAsync($"before `{tool}`").ConfigureAwait(false);
            return ToolAnswer.Of(death, "game_stop closes the run");
        }

        (DevBridgeClient? client, RunFailure? failure) =
            await ConnectedAsync(running, cancellation).ConfigureAwait(false);
        if (client is null)
        {
            return failure is null
                ? throw new UsageException("another tool is attached to the bridge; try again")
                : ToolAnswer.Of(running.Tracked.Judge(failure), "game_stop closes the run");
        }

        return await ask(client).ConfigureAwait(false);
    }

    private async Task<CallToolResult> StatusAsync(Running running, DevBridgeClient client, CancellationToken cancellation)
    {
        BridgeResult<EngineStatus> read = await client.StatusAsync(cancellation).ConfigureAwait(false);
        if (!read.IsOk)
        {
            return Problem(running, read, "status");
        }

        EngineStatus status = read.Value!;
        RunVerdict health = running.Tracked.Health(status, "status");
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

        return ToolAnswer.Of(health, text.ToString());
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Pause(Running running, ToolArguments args, CancellationToken cancellation)
    {
        bool paused = args.RequiredFlag("paused");
        return async client =>
        {
            BridgeResult<SimState> answer = paused
                ? await client.PauseAsync(cancellation).ConfigureAwait(false)
                : await client.ResumeAsync(cancellation).ConfigureAwait(false);
            return SimAnswer(running, answer, "sim_pause", paused ? "paused" : "released the pause", before: null);
        };
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Step(Running running, ToolArguments args, CancellationToken cancellation)
    {
        int ticks = args.RequiredWhole("ticks", 1, (int)DevBridgeContract.MaxStepTicks);
        return async client =>
        {
            BridgeResult<SimState> before = await client.SimStateAsync(cancellation).ConfigureAwait(false);
            if (!before.IsOk)
            {
                return Problem(running, before, "sim_step");
            }

            running.Tracked.State.Tick = before.Value!.Tick;
            BridgeResult<SimState> answer = await client.StepAsync(ticks, cancellation).ConfigureAwait(false);
            return SimAnswer(running, answer, "sim_step", "stepped", before.Value.Tick);
        };
    }

    private CallToolResult SimAnswer(
        Running running, BridgeResult<SimState> answer, string during, string did, long? before)
    {
        if (!answer.IsOk)
        {
            return Problem(running, answer, during);
        }

        SimState sim = answer.Value!;
        running.Tracked.State.Tick = sim.Tick;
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
        return ToolAnswer.Of(
            running.Tracked.AsIntended($"{did}: {ran}tick {sim.Tick}, {pause}", $"tick {sim.Tick}"),
            before is long from ? $"tick {from} before, {sim.Tick} after" : "");
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Camera(Running running, ToolArguments args, CancellationToken cancellation)
    {
        float? x = args.Real("x"), y = args.Real("y"), zoom = args.Real("zoom");
        if (zoom is <= 0)
        {
            throw new UsageException($"`zoom` is a number above 0, not {zoom.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        return async client =>
        {
            BridgeResult<CameraView> camera = await client.CameraAsync(cancellation).ConfigureAwait(false);
            bool moved = (x ?? y ?? zoom) is not null;
            if (camera.IsOk && moved)
            {
                CameraView now = camera.Value!;
                camera = await client.SetCameraAsync(x ?? now.X, y ?? now.Y, zoom ?? now.Zoom, cancellation)
                    .ConfigureAwait(false);
            }

            if (!camera.IsOk)
            {
                return Problem(running, camera, "camera");
            }

            CameraView view = camera.Value!;
            return ToolAnswer.Of(
                running.Tracked.AsIntended(moved ? "the camera was moved" : "the camera was read", "camera"),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"x {view.X}, y {view.Y}, zoom {view.Zoom}, window {view.ViewportWidth}x{view.ViewportHeight}"));
        };
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Entities(Running running, ToolArguments args, CancellationToken cancellation)
    {
        string? name = args.Text("component");
        int offset = args.Whole("offset", 0) ?? 0;
        int limit = args.Whole("limit", 1, ToolCatalog.MaxListed) ?? 20;
        return async client =>
        {
            if (name is null)
            {
                return await ComponentTypesAsync(running, client, cancellation).ConfigureAwait(false);
            }

            BridgeResult<EntityPage> page = await client.EntityQueryAsync(name, offset, limit, cancellation)
                .ConfigureAwait(false);
            if (!page.IsOk)
            {
                return Problem(running, page, "entities_query");
            }

            return ToolAnswer.Of(
                running.Tracked.AsIntended($"{page.Value!.Total} entities hold {name}", "entities_query"),
                string.Join('\n', page.Value.Entities.Select(e => e.ToString())));
        };
    }

    private async Task<CallToolResult> ComponentTypesAsync(Running running, DevBridgeClient client, CancellationToken cancellation)
    {
        BridgeResult<IReadOnlyList<ComponentInfo>> list =
            await client.ComponentListAsync(cancellation).ConfigureAwait(false);
        if (!list.IsOk)
        {
            return Problem(running, list, "entities_query");
        }

        // Only the native provider counts entities; without it the list alone is the answer.
        BridgeResult<uint> count = await client.EntityCountAsync(cancellation).ConfigureAwait(false);
        if (!count.IsOk && RunFailures.Of(count, "") is not null)
        {
            return Problem(running, count, "entities_query");
        }

        StringBuilder text = new();
        foreach (ComponentInfo component in list.Value!)
        {
            text.Append($"{component.Name}  ({component.Owner}, {component.Size} bytes, {component.Rows} rows)\n");
        }

        string total = count.IsOk ? $"{count.Value} entities, " : "";
        return ToolAnswer.Of(
            running.Tracked.AsIntended($"{total}{list.Value.Count} component types", "entities_query"), text.ToString());
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Component(Running running, ToolArguments args, CancellationToken cancellation)
    {
        string name = args.RequiredText("component");
        string written = args.RequiredText("entity");
        if (!EntityRef.TryParse(written, out EntityRef entity))
        {
            throw new UsageException($"an entity is index:version or its number, not \"{written}\"");
        }

        return async client =>
        {
            BridgeResult<ComponentValue> value =
                await client.ComponentReadAsync(entity, name, cancellation).ConfigureAwait(false);
            if (!value.IsOk)
            {
                return Problem(running, value, "component_read");
            }

            ComponentValue component = value.Value!;
            return ToolAnswer.Of(
                running.Tracked.AsIntended($"read {component.Component} of {component.Entity}", "component_read"),
                $"{component.Component} of {component.Entity} ({component.Owner})\n" +
                JsonSerializer.Serialize(component.Fields, Indented));
        };
    }

    private async Task<CallToolResult> LogAsync(ToolArguments args, CancellationToken cancellation)
    {
        Running running = Attached(args);
        int lines = args.Whole("lines", 1, ToolCatalog.MaxListed) ?? 40;
        string? filter = args.Text("contains");

        // A dead engine, or one that does not answer, still has its log file.
        if (running.Tracked.Run.EngineAlive
            && (await ConnectedAsync(running, cancellation).ConfigureAwait(false)).Client is DevBridgeClient client)
        {
            BridgeResult<IReadOnlyList<string>> tail =
                await client.LogTailAsync(lines, filter, cancellation).ConfigureAwait(false);
            if (tail.IsOk)
            {
                return ToolAnswer.Of(
                    running.Tracked.AsIntended($"{tail.Value!.Count} lines from the engine", "log_tail"),
                    string.Join('\n', tail.Value));
            }
        }

        IReadOnlyList<string> file = running.Tracked.Run.LogTail(lines, filter);
        RunVerdict verdict = running.Tracked.Run.EngineAlive
            ? running.Tracked.AsIntended($"{file.Count} lines from the log file", "log_tail")
            : await running.Tracked.DiedAsync("before `log_tail`").ConfigureAwait(false);
        return ToolAnswer.Of(verdict, string.Join('\n', file));
    }
}
