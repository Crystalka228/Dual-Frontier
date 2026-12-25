using System;
using System.Text.Json;
using DualFrontier.Application.Loop;

namespace DualFrontier.DevBridge;

/// <summary>The reply of the status operation.</summary>
internal static class StatusJson
{
    /// <param name="scene">The scene that runs, or null.</param>
    /// <param name="scenesStarted">How many have started, that one included.</param>
    public static ReadOnlySpan<byte> Write(BridgeScene? scene, int scenesStarted) => BridgeJson.Write(json =>
    {
        EngineHealth health = scene?.Probe.Health ?? EngineHealth.Normal;
        json.WriteStartObject();
        json.WriteStartObject("scene");
        json.WriteBoolean("running", scene is not null);
        json.WriteNumber("started", scenesStarted);
        json.WriteEndObject();

        json.WriteNumber("tick", scene?.Probe.Tick ?? 0);
        json.WriteBoolean("paused", scene is not null && scene.IsPaused);
        json.WriteString("health", health.Kind == EngineHealthKind.Normal ? "normal" : "degraded");

        json.WriteStartArray("reasons");
        foreach (DegradedReason reason in health.Reasons)
        {
            json.WriteStartObject();
            json.WriteString("source", reason.Source == DegradedSource.Mod ? "mod" : "core");
            json.WriteString("mod", reason.ModId);
            json.WriteString("fault", reason.FaultClass);
            json.WriteNumber("tick", reason.TickId);
            json.WriteString("advice", reason.Advice);
            json.WriteEndObject();
        }
        json.WriteEndArray();

        json.WriteStartArray("mods");
        foreach (ModStatus mod in scene?.Probe.ReadMods() ?? [])
        {
            json.WriteStartObject();
            json.WriteString("id", mod.Id);
            json.WriteString("version", mod.Version);
            json.WriteString("state", mod.FirstFault is null ? "active" : "faulted");
            json.WriteString("fault", mod.FirstFault);
            json.WriteEndObject();
        }
        json.WriteEndArray();

        json.WriteStartArray("systems");
        foreach (SystemStatus system in scene?.Probe.ReadSystems() ?? [])
        {
            json.WriteStartObject();
            json.WriteString("name", system.Name);
            json.WriteNumber("phase", system.Phase);
            json.WriteString("owner", system.Owner);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    });
}
