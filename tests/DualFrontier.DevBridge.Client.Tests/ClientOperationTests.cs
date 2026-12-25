using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>Each operation of the contract: what the client sends and what it makes of the reply.</summary>
public sealed class ClientOperationTests
{
    private static string Tail(byte[] request, int head) => Encoding.UTF8.GetString(request.AsSpanFrom(head));

    [Fact]
    public async Task Connecting_AsksWhoIsThere()
    {
        await using Attached a = await Attached.ConnectAsync();

        a.Client.Engine.Should().Be(new EngineHello(DevBridgeContract.PackedVersion, 0x00010000, 4242, true));
        a.Engine.Requests.Single().Op.Should().Be(DevBridgeOp.Hello);
        a.Engine.Requests.Single().Payload.Should().BeEmpty();
    }

    [Fact]
    public async Task Status_ReadsEveryKey_AndIgnoresOnesItDoesNotKnow()
    {
        await using Attached a = await Attached.ConnectAsync();
        a.Engine.On(DevBridgeOp.Status, (r, c) => c.Reply(r, Fakes.FakeEngine.Utf8(Fakes.FakeEngine.StatusJson(
            9, true, "degraded",
            "[{\"source\":\"mod\",\"mod\":\"mod.x\",\"fault\":\"bang\",\"tick\":4,\"advice\":\"unload it\",\"more\":1}]"))));

        EngineStatus status = (await a.Client.StatusAsync()).Value!;

        status.Tick.Should().Be(9);
        status.Paused.Should().BeTrue();
        status.Degraded.Should().BeTrue();
        status.Reasons.Single().Should().Be(new HealthReason("mod", "mod.x", "bang", 4, "unload it"));
        status.Mods.Single().Should().Be(new ModState("mod.core", "1.0.0", "active", null));
        status.Systems.Single().Should().Be(new SystemState("Needs", 0, "mod.core"));
        status.Scene.Should().Be(new SceneState(true, 1));
    }

    /// <summary>The two sides work together when only the smaller number of the contract differs.</summary>
    [Fact]
    public async Task Status_OfAnEngineThatDoesNotKnowScenes_IsThatOfItsOnlyOne()
    {
        await using Attached a = await Attached.ConnectAsync();
        a.Engine.On(DevBridgeOp.Status, (r, c) =>
            c.Reply(r, Fakes.FakeEngine.Utf8(Fakes.FakeEngine.StatusJson(9, true, scene: ""))));

        (await a.Client.StatusAsync()).Value!.Scene.Should().Be(new SceneState(true, 1));
    }

    [Theory]
    [InlineData(0u, "running")]
    [InlineData(1u, "paused by the bridge")]
    [InlineData(2u, "paused by the engine itself")]
    [InlineData(3u, "paused by the bridge and the engine itself")]
    [InlineData(8u, "paused by a screen over the scene")]
    [InlineData(9u, "paused by the bridge and a screen over the scene")]
    [InlineData(4u, "paused by an unknown owner (4)")]
    [InlineData(5u, "paused by the bridge and an unknown owner (4)")]
    public void ThePause_NamesEveryOwner(uint owners, string text)
        => new SimState(7, owners, 0).Pause.Should().Be(text);

    [Fact]
    public async Task LogTail_SendsTheLimitAndTheFilter_AndSplitsTheLines()
    {
        await using Attached a = await Attached.ConnectAsync();

        BridgeResult<System.Collections.Generic.IReadOnlyList<string>> lines = await a.Client.LogTailAsync(5, "Mod");

        lines.Value.Should().Equal("[Mod:a] loaded", "[Mod:b] loaded");
        byte[] request = a.Engine.Last(DevBridgeOp.LogTail).Payload;
        DevBridgeLogTailRequest head = MemoryMarshal.Read<DevBridgeLogTailRequest>(request);
        head.MaxLines.Should().Be(5u);
        head.FilterLength.Should().Be(3u);
        Tail(request, 8).Should().Be("Mod");
    }

    [Fact]
    public async Task TheFourOperationsOfTime_AnswerTheState()
    {
        await using Attached a = await Attached.ConnectAsync();

        (await a.Client.SimStateAsync()).Value.Should().Be(new SimState(7, 0, 0));
        (await a.Client.PauseAsync()).Value.Should().Be(new SimState(7, 1, 0));
        (await a.Client.StepAsync(30)).Value.Should().Be(new SimState(37, 1, 30));
        (await a.Client.ResumeAsync()).Value.Should().Be(new SimState(37, 0, 0));
        MemoryMarshal.Read<DevBridgeSimStepRequest>(a.Engine.Last(DevBridgeOp.SimStep).Payload).Ticks.Should().Be(30u);
    }

    [Fact]
    public async Task ComponentRead_SendsTheEntityAndTheName_AndKeepsTheFields()
    {
        await using Attached a = await Attached.ConnectAsync();

        ComponentValue value = (await a.Client.ComponentReadAsync(new EntityRef(3, 2), "Position")).Value!;

        value.Entity.Should().Be(new EntityRef(3, 2));
        value.Component.Should().Be("Game.PositionComponent");
        value.Owner.Should().Be("mod.core");
        value.Fields.GetProperty("X").GetInt32().Should().Be(4);
        value.Fields.GetProperty("Y").GetString().Should().Be("NaN");
        byte[] request = a.Engine.Last(DevBridgeOp.ComponentRead).Payload;
        DevBridgeComponentReadRequest head = MemoryMarshal.Read<DevBridgeComponentReadRequest>(request);
        head.Entity.Should().Be(Fakes.FakeEngine.Packed(3, 2));
        head.NameLength.Should().Be(8u);
        head.Reserved.Should().Be(0u);
        Tail(request, 16).Should().Be("Position");
    }

    [Fact]
    public async Task EntityQuery_SendsThePageAndTheName()
    {
        await using Attached a = await Attached.ConnectAsync();

        EntityPage page = (await a.Client.EntityQueryAsync("Position", 3, 2)).Value!;

        page.Total.Should().Be(12u);
        page.Entities.Should().Equal(new EntityRef(1, 1), new EntityRef(5, 3));
        byte[] request = a.Engine.Last(DevBridgeOp.EntityQuery).Payload;
        DevBridgeEntityQueryRequest head = MemoryMarshal.Read<DevBridgeEntityQueryRequest>(request);
        (head.Offset, head.Limit, head.NameLength, head.Reserved).Should().Be((3u, 2u, 8u, 0u));
        Tail(request, 16).Should().Be("Position");
    }

    [Fact]
    public async Task ComponentList_ReadsTheArray()
    {
        await using Attached a = await Attached.ConnectAsync();

        (await a.Client.ComponentListAsync()).Value.Should()
            .Equal(new ComponentInfo(1, "Game.PositionComponent", "mod.core", 8, 50));
    }

    [Fact]
    public async Task TheOperationsOfTheNativeProvider_ReadTheirReplies()
    {
        await using Attached a = await Attached.ConnectAsync();

        (await a.Client.EntityCountAsync()).Value.Should().Be(51u);
        (await a.Client.ComponentTypesAsync()).Value.Should()
            .Equal(new ComponentTypeRow(1, 8, 50), new ComponentTypeRow(2, 4, 3));
        EntityPage page = (await a.Client.EntitiesWithAsync(2, 1, 1)).Value!;
        page.Total.Should().Be(2u);
        page.Entities.Should().Equal(new EntityRef(9, 1));
        (await a.Client.ComponentBytesAsync(new EntityRef(9, 1), 2)).Value.Should().Equal((byte)1, (byte)2, (byte)3, (byte)4);
        (await a.Client.FieldsAsync()).Value.Should()
            .Equal(new GridField("heat", 4, 3, 4), new GridField("oxygen", 2, 2, 1));

        DevBridgeEntitiesWithRequest with =
            MemoryMarshal.Read<DevBridgeEntitiesWithRequest>(a.Engine.Last(DevBridgeOp.WorldEntitiesWith).Payload);
        (with.TypeId, with.Offset, with.Limit).Should().Be((2u, 1u, 1u));
        DevBridgeComponentBytesRequest bytes = MemoryMarshal.Read<DevBridgeComponentBytesRequest>(
            a.Engine.Last(DevBridgeOp.WorldComponentBytes).Payload);
        (bytes.Entity, bytes.TypeId, bytes.Reserved).Should().Be((Fakes.FakeEngine.Packed(9, 1), 2u, 0u));
    }

    [Theory]
    [InlineData(DevBridgeContract.FormatBgra8Srgb)]
    [InlineData(DevBridgeContract.FormatRgba8Srgb)]
    public async Task FrameCapture_TurnsBothFormatsIntoRedGreenBlue(uint format)
    {
        await using Attached a = await Attached.ConnectAsync();
        a.Engine.On(DevBridgeOp.FrameCapture, (r, c) => c.Reply(r, Fakes.FakeEngine.Frame(2, 2, 11, 40, format)));

        FrameImage frame = (await a.Client.CaptureFrameAsync()).Value!;

        (frame.Width, frame.Height, frame.Tick, frame.FrameIndex).Should().Be((2, 2, (long?)11, (long?)40));
        frame.Rgb.Should().Equal(
            0, 0, 200, 10, 0, 200,
            0, 20, 200, 10, 20, 200);
    }

    [Fact]
    public async Task Camera_IsReadAndSet()
    {
        await using Attached a = await Attached.ConnectAsync();

        (await a.Client.CameraAsync()).Value.Should().Be(new CameraView(10, 20, 2, 1280, 720));
        (await a.Client.SetCameraAsync(1.5f, -2, 4)).Value.Should().Be(new CameraView(1.5f, -2, 4, 1280, 720));
    }

    [Fact]
    public async Task AKeyAndTheMouse_AreSentAsTheyWereRead()
    {
        await using Attached a = await Attached.ConnectAsync();

        (await a.Client.SendKeyAsync(KeyInput.Read("Tab", "press", "ctrl+Shift", 4))).Value.Should().Be(new InputSent(2, 0));
        byte[] key = a.Engine.Last(DevBridgeOp.InputKey).Payload;
        MemoryMarshal.Read<DevBridgeInputKeyRequest>(key).Should().Be(new DevBridgeInputKeyRequest
        {
            Action = DevBridgeContract.KeyPress,
            Modifiers = DevBridgeContract.ModifierControl | DevBridgeContract.ModifierShift,
            Count = 4,
            NameLength = 3,
        });
        Tail(key, 16).Should().Be("Tab");

        foreach ((MouseInput input, DevBridgeInputMouseRequest sent) in new (MouseInput, DevBridgeInputMouseRequest)[]
                 {
                     (MouseInput.Move(5, 6), new() { X = 5, Y = 6, Action = DevBridgeContract.MouseMove }),
                     (MouseInput.Click(5, 6, "middle", 2), new()
                     {
                         X = 5, Y = 6, Action = DevBridgeContract.MouseClick, Button = DevBridgeContract.ButtonMiddle, Count = 2,
                     }),
                     (MouseInput.Wheel(5, 6, -3), new() { X = 5, Y = 6, Action = DevBridgeContract.MouseWheel, Count = -3 }),
                 })
        {
            (await a.Client.SendMouseAsync(input)).Value.Should().Be(new InputSent(3, 3));
            MemoryMarshal.Read<DevBridgeInputMouseRequest>(a.Engine.Last(DevBridgeOp.InputMouse).Payload).Should().Be(sent);
        }
    }

    [Fact]
    public async Task Quit_IsAnswered()
    {
        await using Attached a = await Attached.ConnectAsync();

        (await a.Client.QuitAsync()).IsOk.Should().BeTrue();
        a.Engine.Last(DevBridgeOp.Quit).Payload.Should().BeEmpty();
    }

    [Fact]
    public async Task AReplyOfTheWrongLength_IsNotAValue()
    {
        await using Attached a = await Attached.ConnectAsync();
        a.Engine.On(DevBridgeOp.SimState, (r, c) => c.Reply(r, new byte[15]));
        a.Engine.On(DevBridgeOp.WorldComponentTypes, (r, c) =>
            c.Reply(r, Fakes.FakeEngine.Bytes(new DevBridgeList { Count = 1000, Total = 1000 })));
        a.Engine.On(DevBridgeOp.ComponentList, (r, c) => c.Reply(r, Fakes.FakeEngine.Utf8("{\"not\":\"a list\"}")));
        a.Engine.On(DevBridgeOp.FrameCapture, (r, c) =>
            c.Reply(r, Fakes.FakeEngine.Frame(2, 2, 1, 1, DevBridgeContract.FormatBgra8Srgb)[..^1]));

        (await a.Client.SimStateAsync()).Outcome.Should().Be(BridgeOutcome.Broken);
        (await a.Client.ComponentTypesAsync()).Outcome.Should().Be(BridgeOutcome.Broken);
        (await a.Client.ComponentListAsync()).Outcome.Should().Be(BridgeOutcome.Broken);
        (await a.Client.CaptureFrameAsync()).Outcome.Should().Be(BridgeOutcome.Broken);
    }
}
