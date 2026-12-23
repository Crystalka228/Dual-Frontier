using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop.DevBridge;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>
/// The bridge reads a component whose type lives in the load context of a mod, and keeps nothing of it:
/// the unload chain ends with a warning when anything still holds the context
/// (MOD_OS_ARCHITECTURE section 9.4, the unload chain).
/// </summary>
public sealed class ModUnloadTests
{
    private const string Weather = "dualfrontier.weather";
    private const string State = "DualFrontier.Mod.Weather.WeatherStateComponent";

    [Fact]
    public void AModWhoseComponentWasRead_CanStillBeUnloaded()
    {
        using var engine = new EngineFixture(prepare: LoadWeather);
        using ToolClient tool = engine.Attach();
        tool.Step(3).Status.Should().Be(DevBridgeStatus.Ok);

        // More than once, because the runtime makes itself a faster way for a call that is repeated.
        ToolClient.Reply read = default;
        for (int i = 0; i < 5; i++)
        {
            ulong entity = tool.Query("WeatherStateComponent").AsEntities().Entities.Should().ContainSingle().Which;
            read = tool.Read(entity, "WeatherStateComponent");
            tool.Ask(DevBridgeOp.ComponentList).Status.Should().Be(DevBridgeStatus.Ok);
            tool.Ask(DevBridgeOp.Status).Status.Should().Be(DevBridgeStatus.Ok);
        }
        IReadOnlyList<ValidationWarning> warnings = engine.Pipeline.UnloadMod(Weather);

        read.Json.GetProperty("component").GetString().Should().Be(State);
        read.Json.GetProperty("owner").GetString().Should().Be("mod." + Weather);
        read.Json.GetProperty("fields").EnumerateObject().Select(field => field.Name)
            .Should().Equal("Kind", "Intensity", "LastTransitionTick");
        warnings.Should().BeEmpty();
    }

    /// <summary>The store outlives the mod, and a loaded mod would find its data there again.</summary>
    [Fact]
    public void AfterTheUnload_TheComponentIsListedWithItsRows_AndCannotBeRead()
    {
        using var engine = new EngineFixture(prepare: LoadWeather);
        using ToolClient tool = engine.Attach();
        tool.Step(3);
        string before = tool.Ask(DevBridgeOp.ComponentList).Text;
        ulong entity = tool.Query(State).AsEntities().Entities[0];

        engine.Pipeline.UnloadMod(Weather).Should().BeEmpty();

        before.Should().Contain(State).And.Contain("\"size\":16,\"rows\":1");
        tool.Ask(DevBridgeOp.ComponentList).Text.Should().Be(before);
        ToolClient.Reply read = tool.Read(entity, State);
        read.Status.Should().Be(DevBridgeStatus.CondNotFound);
        read.Text.Should().Contain("not loaded");
        tool.Query(State).Status.Should().Be(DevBridgeStatus.CondNotFound);
    }

    [Fact]
    public void AModAndItsSystems_AreInTheStatus_AndAFaultMarksTheMod()
    {
        using var engine = new EngineFixture(prepare: LoadWeather);
        using ToolClient tool = engine.Attach();

        JsonElement healthy = tool.Ask(DevBridgeOp.Status).Json;
        FaultHandlerOf(engine).ReportFault(Fault("first"));
        FaultHandlerOf(engine).ReportFault(Fault("second"));
        JsonElement faulted = tool.Ask(DevBridgeOp.Status).Json;

        healthy.GetProperty("mods").GetRawText().Should().Be(
            """[{"id":"dualfrontier.weather","version":"0.1.0","state":"active","fault":null}]""");
        healthy.GetProperty("systems").EnumerateArray().Select(system => system.GetProperty("name").GetString())
            .Should().Contain("DualFrontier.Mod.Weather.WeatherSystem");
        healthy.GetProperty("systems")[0].GetProperty("phase").GetInt32().Should().Be(0);
        healthy.GetProperty("systems")[0].GetProperty("owner").GetString().Should().Be("mod." + Weather);
        faulted.GetProperty("mods")[0].GetProperty("state").GetString().Should().Be("faulted");
        faulted.GetProperty("mods")[0].GetProperty("fault").GetString().Should().Be("system 'Tests.System' in Update: Tests.Exception: first");
    }

    private static ModFaultReport Fault(string text)
        => new(Weather, "Tests.System", ModActivity.Update, EventType: null, "Tests.Exception", text);

    private static void LoadWeather(EngineFixture engine)
    {
        string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        PipelineResult applied = engine.Pipeline.Apply(new[]
        {
            Path.Combine(fixtures, "DualFrontier.Mod.Weather.Contracts"),
            Path.Combine(fixtures, "DualFrontier.Mod.Weather"),
        });
        applied.Success.Should().BeTrue(string.Join("; ", applied.Errors));
    }

    private static ModFaultHandler FaultHandlerOf(EngineFixture engine)
        => (ModFaultHandler)engine.Session.GetType()
            .GetField("_faultHandler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(engine.Session)!;
}
