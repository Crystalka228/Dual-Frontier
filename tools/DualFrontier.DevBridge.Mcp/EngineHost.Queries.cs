using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Verdicts;
using ModelContextProtocol.Protocol;

namespace DualFrontier.DevBridge.Mcp;

internal sealed partial class EngineHost
{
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
            "key_send" => Key(running, args, cancellation),
            "mouse_send" => Mouse(running, args, cancellation),
            "entities_query" => Entities(running, args, cancellation),
            "component_read" => Component(running, args, cancellation),
            "screenshot" => Screenshot(running, args, cancellation),
            "frame_compare" => Compare(running, args, cancellation),
            _ => throw new InvalidOperationException($"`{tool}` is listed and not served"),
        };

        if (!running.Tracked.Run.EngineAlive)
        {
            return Problem(await running.Tracked.GoneAsync($"before `{tool}`").ConfigureAwait(false));
        }

        BridgeResult<DevBridgeClient> connected = await ConnectedAsync(running, cancellation).ConfigureAwait(false);
        return connected.IsOk
            ? await ask(connected.Value!).ConfigureAwait(false)
            : Problem(running, connected, "attaching again");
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
        return ToolAnswer.Of(health, ReplyText.Of(status));
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Pause(Running running, ToolArguments args, CancellationToken cancellation)
    {
        bool paused = args.RequiredFlag("paused");
        return async client =>
        {
            BridgeResult<SimState> answer = paused
                ? await client.PauseAsync(cancellation).ConfigureAwait(false)
                : await client.ResumeAsync(cancellation).ConfigureAwait(false);
            return answer.IsOk
                ? ToolAnswer.Of(running.Tracked.Paused(paused, answer.Value!))
                : Problem(running, answer, "sim_pause");
        };
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Step(Running running, ToolArguments args, CancellationToken cancellation)
    {
        int ticks = args.RequiredWhole("ticks", Limits.StepTicks);
        return async client =>
        {
            BridgeResult<SimState> before = await client.SimStateAsync(cancellation).ConfigureAwait(false);
            if (!before.IsOk)
            {
                return Problem(running, before, "sim_step");
            }

            running.Tracked.State.Tick = before.Value!.Tick;
            BridgeResult<SimState> answer = await client.StepAsync(ticks, cancellation).ConfigureAwait(false);
            return answer.IsOk
                ? ToolAnswer.Of(
                    running.Tracked.Stepped(ticks, answer.Value!),
                    $"tick {before.Value.Tick} before, {answer.Value!.Tick} after")
                : Problem(running, answer, "sim_step");
        };
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Camera(Running running, ToolArguments args, CancellationToken cancellation)
    {
        float? x = args.Real("x"), y = args.Real("y"), zoom = Limits.Zoom("`zoom`", args.Real("zoom"));
        return async client =>
        {
            BridgeResult<CameraView> camera =
                await client.AimCameraAsync(x, y, zoom, cancellation).ConfigureAwait(false);
            if (!camera.IsOk)
            {
                return Problem(running, camera, "camera");
            }

            string did = (x ?? y ?? zoom) is null ? "read" : "moved";
            return ToolAnswer.Of(
                running.Tracked.AsIntended($"the camera was {did}", "camera"), ReplyText.Of(camera.Value!));
        };
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Key(Running running, ToolArguments args, CancellationToken cancellation)
    {
        KeyInput input = KeyInput.Read(
            args.RequiredText("key"), args.Text("action"), args.Text("modifiers"), args.Whole("count", Limits.InputCount));
        return client => InputAsync(
            running, client.SendKeyAsync(input, cancellation), $"the key {input.Key} was sent", "key_send");
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Mouse(Running running, ToolArguments args, CancellationToken cancellation)
    {
        int x = args.RequiredWhole("x", Limits.Pixel), y = args.RequiredWhole("y", Limits.Pixel);
        string action = args.RequiredText("action");
        string? button = args.Text("button");
        int? count = args.Whole("count", Limits.InputCount);
        int? notches = args.Whole("notches", Limits.WheelNotches);
        if (action != "click" && (button is not null || count is not null))
        {
            throw new UsageException("`button` and `count` belong to a click");
        }

        if (action == "wheel" != notches is not null)
        {
            throw new UsageException("the wheel needs `notches`, and nothing else takes them");
        }

        (MouseInput input, string did) = action switch
        {
            "move" => (MouseInput.Move(x, y), "the mouse was moved"),
            "click" => (MouseInput.Click(x, y, button, count), "the mouse was clicked"),
            "wheel" => (MouseInput.Wheel(x, y, notches!.Value), "the wheel was turned"),
            _ => throw new UsageException($"the action of the mouse is move, click or wheel, not \"{action}\""),
        };
        return client => InputAsync(running, client.SendMouseAsync(input, cancellation), did, "mouse_send");
    }

    private static async Task<CallToolResult> InputAsync(
        Running running, Task<BridgeResult<InputSent>> sending, string did, string tool)
    {
        BridgeResult<InputSent> sent = await sending.ConfigureAwait(false);
        return sent.IsOk
            ? ToolAnswer.Of(running.Tracked.AsIntended(did, tool), ReplyText.Of(sent.Value!))
            : Problem(running, sent, tool);
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Entities(Running running, ToolArguments args, CancellationToken cancellation)
    {
        string? name = args.Text("component");
        int offset = args.Whole("offset", Limits.Offset) ?? 0;
        int limit = args.Whole("limit", Limits.Entities) ?? Limits.DefaultEntities;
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
                ReplyText.Of(page.Value));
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

        string total = count.IsOk ? $"{count.Value} entities, " : "";
        return ToolAnswer.Of(
            running.Tracked.AsIntended($"{total}{list.Value!.Count} component types", "entities_query"),
            ReplyText.Of(list.Value));
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Component(Running running, ToolArguments args, CancellationToken cancellation)
    {
        string name = args.RequiredText("component");
        EntityRef entity = EntityRef.Parse(args.RequiredText("entity"));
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
                ReplyText.Of(component));
        };
    }

    private async Task<CallToolResult> LogAsync(ToolArguments args, CancellationToken cancellation)
    {
        Running running = Attached(args);
        int lines = args.Whole("lines", Limits.LogLines) ?? Limits.DefaultLogLines;
        string? filter = args.Text("contains");

        LogReading log = await running.Tracked
            .ReadLogAsync(() => ConnectedAsync(running, cancellation), lines, filter, "log_tail", cancellation)
            .ConfigureAwait(false);
        if (!log.FromEngine)
        {
            running.NoteEnd();
        }

        return ToolAnswer.Of(log.Verdict, string.Join('\n', log.Lines));
    }
}
