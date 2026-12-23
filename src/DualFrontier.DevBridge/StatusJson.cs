using System;
using System.Text.Json;
using DualFrontier.Application.Loop;

namespace DualFrontier.DevBridge;

/// <summary>The reply of the status operation.</summary>
internal static class StatusJson
{
    public static ReadOnlySpan<byte> Write(EngineProbe probe) => BridgeJson.Write(json =>
    {
        EngineHealth health = probe.Health;
        json.WriteStartObject();
        json.WriteNumber("tick", probe.Tick);
        json.WriteBoolean("paused", probe.PauseOwners != PauseOwners.None);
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
        foreach (ModStatus mod in probe.ReadMods())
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
        foreach (SystemStatus system in probe.ReadSystems())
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
