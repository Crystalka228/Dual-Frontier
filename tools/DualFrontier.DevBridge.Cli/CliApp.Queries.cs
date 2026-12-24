using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Runs;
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
            RunVerdict health = attachment.Tracked.Health(status, _commandLine);
            return new Outcome
            {
                Verdict = health,
                Text = ReplyText.Of(status),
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
            attachment.Tracked.Keep(frame);
            string path = _args.Value("out") is string named
                ? Path.GetFullPath(named, _context.CurrentDirectory)
                : Path.Combine(attachment.Run.Directory, $"shot-t{frame.Tick}-f{frame.FrameIndex}.png");
            try
            {
                frame.SavePng(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Outcome.Wrong($"the picture cannot be written to {path}: {ex.Message}");
            }

            return new Outcome
            {
                Verdict = attachment.Tracked.AsIntended("a picture was taken", $"tick {frame.Tick}"),
                Text = $"{path}\n{frame.Width}x{frame.Height}, tick {frame.Tick}, frame {frame.FrameIndex}\n",
                Result = new JsonObject
                {
                    ["path"] = path, ["width"] = frame.Width, ["height"] = frame.Height,
                    ["tick"] = frame.Tick, ["frameIndex"] = frame.FrameIndex,
                },
            };
        }).ConfigureAwait(false);
    }

    private async Task<Outcome> TimeAsync(
        Func<DevBridgeClient, Task<BridgeResult<SimState>>> ask, Func<TrackedRun, SimState, RunVerdict> judge)
    {
        _args.Allow(0, 0);
        return await WithEngineAsync(attachment => SimOutcomeAsync(attachment, ask, judge)).ConfigureAwait(false);
    }

    private async Task<Outcome> StepAsync()
    {
        _args.Allow(0, 1);
        int ticks = _args.Words.Count == 0 ? 1 : CliArguments.ParseInt("step", _args.Words[0], Limits.StepTicks);
        return await WithEngineAsync(
            attachment => SimOutcomeAsync(
                attachment, client => client.StepAsync(ticks), (run, sim) => run.Stepped(ticks, sim))).ConfigureAwait(false);
    }

    private async Task<Outcome> SimOutcomeAsync(
        Attachment attachment, Func<DevBridgeClient, Task<BridgeResult<SimState>>> ask,
        Func<TrackedRun, SimState, RunVerdict> judge)
    {
        BridgeResult<SimState> answer = await ask(attachment.Client!).ConfigureAwait(false);
        if (!answer.IsOk)
        {
            return Problem(attachment, answer, _commandLine);
        }

        SimState sim = answer.Value!;
        return new Outcome
        {
            Verdict = judge(attachment.Tracked, sim),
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
        float? x = _args.Float("x"), y = _args.Float("y"), zoom = Limits.Zoom("--zoom", _args.Float("zoom"));
        return await WithEngineAsync(async attachment =>
        {
            BridgeResult<CameraView> camera =
                await attachment.Client!.AimCameraAsync(x, y, zoom).ConfigureAwait(false);
            if (!camera.IsOk)
            {
                return Problem(attachment, camera, _commandLine);
            }

            CameraView view = camera.Value!;
            string did = (x ?? y ?? zoom) is null ? "read" : "moved";
            return new Outcome
            {
                Verdict = attachment.Tracked.AsIntended($"the camera was {did}", "camera"),
                Text = ReplyText.Of(view),
                Result = JsonSerializer.SerializeToNode(view, JsonOptions),
            };
        }).ConfigureAwait(false);
    }

    private Task<Outcome> KeyAsync()
    {
        _args.Allow(1, 1, "action", "with", "count");
        KeyInput input = KeyInput.Read(
            _args.Words[0], _args.Value("action"), _args.Value("with"), _args.Int("count", Limits.InputCount));
        return InputAsync($"the key {input.Key} was sent", client => client.SendKeyAsync(input));
    }

    private Task<Outcome> ClickAsync()
    {
        int? count = _args.Int("count", Limits.InputCount);
        string? button = _args.Value("button");
        return MouseAsync("the mouse was clicked", 2, (x, y) => MouseInput.Click(x, y, button, count), "button", "count");
    }

    private Task<Outcome> WheelAsync()
        => MouseAsync("the wheel was turned", 3, (x, y) => MouseInput.Wheel(
            x, y, CliArguments.ParseInt("the number of notches", _args.Words[2], Limits.WheelNotches)));

    private Task<Outcome> MouseAsync(string did, int words, Func<int, int, MouseInput> read, params string[] options)
    {
        _args.Allow(words, words, options);
        MouseInput input = read(
            CliArguments.ParseInt("X", _args.Words[0], Limits.Pixel),
            CliArguments.ParseInt("Y", _args.Words[1], Limits.Pixel));
        return InputAsync(did, client => client.SendMouseAsync(input));
    }

    private Task<Outcome> InputAsync(string did, Func<DevBridgeClient, Task<BridgeResult<InputSent>>> send)
        => WithEngineAsync(async attachment =>
        {
            BridgeResult<InputSent> sent = await send(attachment.Client!).ConfigureAwait(false);
            return sent.IsOk
                ? new Outcome
                {
                    Verdict = attachment.Tracked.AsIntended(did, "input"),
                    Text = ReplyText.Of(sent.Value!),
                    Result = JsonSerializer.SerializeToNode(sent.Value, JsonOptions),
                }
                : Problem(attachment, sent, _commandLine);
        });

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

            return new Outcome
            {
                Verdict = attachment.Tracked.AsIntended($"{list.Value!.Count} component types", "components"),
                Text = ReplyText.Of(list.Value),
                Result = JsonSerializer.SerializeToNode(list.Value, JsonOptions),
            };
        }).ConfigureAwait(false);
    }

    private async Task<Outcome> EntitiesAsync()
    {
        _args.Allow(1, 1, "offset", "limit");
        string name = _args.Words[0];
        int offset = _args.Int("offset", Limits.Offset) ?? 0;
        int limit = _args.Int("limit", Limits.Entities) ?? Limits.DefaultEntities;
        return await WithEngineAsync(async attachment =>
        {
            BridgeResult<EntityPage> page =
                await attachment.Client!.EntityQueryAsync(name, offset, limit).ConfigureAwait(false);
            if (!page.IsOk)
            {
                return Problem(attachment, page, _commandLine);
            }

            JsonArray array = new();
            foreach (EntityRef entity in page.Value!.Entities)
            {
                array.Add(entity.ToString());
            }

            return new Outcome
            {
                Verdict = attachment.Tracked.AsIntended($"{page.Value.Total} entities hold {name}", "entities"),
                Text = ReplyText.Of(page.Value),
                Result = new JsonObject { ["total"] = page.Value.Total, ["entities"] = array },
            };
        }).ConfigureAwait(false);
    }

    private async Task<Outcome> ReadAsync()
    {
        _args.Allow(2, 2);
        string name = _args.Words[0];
        EntityRef entity = EntityRef.Parse(_args.Words[1]);
        return await WithEngineAsync(async attachment =>
        {
            BridgeResult<ComponentValue> value =
                await attachment.Client!.ComponentReadAsync(entity, name).ConfigureAwait(false);
            if (!value.IsOk)
            {
                return Problem(attachment, value, _commandLine);
            }

            ComponentValue component = value.Value!;
            return new Outcome
            {
                Verdict = attachment.Tracked.AsIntended($"read {component.Component} of {component.Entity}", "read"),
                Text = ReplyText.Of(component),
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
        int lines = _args.Int("lines", Limits.LogLines) ?? Limits.DefaultLogLines;
        string? filter = _args.Value("filter");
        DevBridgeClientOptions clientOptions = ClientOptions();
        TrackedRun tracked = Kept();
        DevBridgeClient? client = null;
        try
        {
            LogReading log = await tracked.ReadLogAsync(
                async () =>
                {
                    BridgeResult<DevBridgeClient> connected = await tracked.AttachAsync(clientOptions).ConfigureAwait(false);
                    client = connected.Value;
                    return connected;
                },
                lines, filter, _commandLine).ConfigureAwait(false);
            return LogOutcome(log.Verdict, log.Lines);
        }
        finally
        {
            if (client is not null)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }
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
