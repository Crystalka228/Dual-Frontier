using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>
/// The replies of an engine as text below a verdict, the same from every front end. None ends with a line
/// break.
/// </summary>
public static class ReplyText
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string Of(EngineStatus status)
    {
        StringBuilder text = new();
        text.Append(status.Scene.Running
            ? $"scene {status.Scene.Started} runs: tick {status.Tick}, {(status.Paused ? "paused" : "running")}"
            : $"no scene runs, {status.Scene.Started} started so far");
        text.Append($", health {status.Health}\n");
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

        return text.ToString().TrimEnd('\n');
    }

    public static string Of(CameraView view) => string.Create(
        CultureInfo.InvariantCulture,
        $"x {view.X}, y {view.Y}, zoom {view.Zoom}, window {view.ViewportWidth}x{view.ViewportHeight}");

    public static string Of(InputSent sent)
        => $"{sent.Events} events, {sent.Taken} taken" +
           (sent.Taken == 0 ? "; nothing that takes input is open in the game" : "");

    /// <summary>Without the numbers of the types: a request names a component, and a number holds for one run only.</summary>
    public static string Of(IEnumerable<ComponentInfo> components) => string.Join(
        '\n', components.Select(c => $"{c.Name}  ({c.Owner}, {c.Size} bytes, {c.Rows} rows)"));

    public static string Of(EntityPage page) => string.Join('\n', page.Entities);

    public static string Of(ComponentValue component)
        => $"{component.Component} of {component.Entity} ({component.Owner})\n" +
           JsonSerializer.Serialize(component.Fields, Indented);

    /// <summary>What was started, and where its files are.</summary>
    public static string Of(EngineHello engine, EngineRun run, bool onTheRealCard)
        => $"engine: pid {engine.ProcessId}, contract {engine.Contract}, " +
           $"native provider {(engine.HasNativeProvider ? "present" : "absent")}\n" +
           $"display: :{run.DisplayNumber}, {(onTheRealCard ? "the real card" : "the software driver")}\n" +
           $"run: {run.Directory}";

    /// <summary>How a run ended, with every failure when the verdict could name one of several only.</summary>
    public static string Of(RunClosing closing, EngineRun run)
    {
        StringBuilder text = new();
        text.Append($"exit code: {closing.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "not seen"}\n");
        text.Append($"the engine ended: {closing.Ending}\n");
        text.Append($"run: {run.Directory}");
        if (closing.Failures.Count > 1)
        {
            text.Append("\neverything that went wrong:");
            foreach (RunFailure failure in closing.Failures)
            {
                text.Append($"\n  {failure.Sentence}");
            }
        }

        return text.ToString();
    }
}
