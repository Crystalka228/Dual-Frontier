using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Tests.Fakes;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>
/// What goes wrong between a tool and an engine: refusals, a slow thread, a cut message, a death in
/// the middle of a call. Every one is an answer. The waits here are short only where nothing can ever
/// answer, so load cannot turn a pass into a failure.
/// </summary>
public sealed class ClientFailureTests
{
    private static readonly DevBridgeClientOptions Patient = new() { PendingDeadline = TimeSpan.FromMinutes(5) };

    [Theory]
    [InlineData(DevBridgeStatus.ErrInvalidHandle)]
    [InlineData(DevBridgeStatus.ErrSizeMismatch)]
    [InlineData(DevBridgeStatus.ErrUnsupported)]
    [InlineData(DevBridgeStatus.ErrInvalidArgument)]
    [InlineData(DevBridgeStatus.ErrInvalidState)]
    [InlineData(DevBridgeStatus.CondNotFound)]
    [InlineData(DevBridgeStatus.CondBufferTooSmall)]
    [InlineData(DevBridgeStatus.CondBusy)]
    [InlineData(DevBridgeStatus.FailProvider)]
    public async Task EveryStatus_IsToldToTheCaller_WithItsExplanation_AndIsNotRepeated(DevBridgeStatus status)
    {
        await using Attached a = await Attached.ConnectAsync();
        a.Engine.On(DevBridgeOp.SimPause, (r, c) => c.Refuse(r, status, "because of the weather"));

        BridgeResult<SimState> result = await a.Client.PauseAsync();

        result.Outcome.Should().Be(BridgeOutcome.Refused);
        result.Status.Should().Be(status);
        result.Message.Should().Be("because of the weather");
        result.Value.Should().BeNull();
        a.Engine.Requests.Count(r => r.Op == DevBridgeOp.SimPause).Should().Be(1);
    }

    [Fact]
    public async Task Pending_IsSentAgainUntilItIsTaken()
    {
        await using Attached a = await Attached.ConnectAsync(Patient);
        int asked = 0;
        a.Engine.On(DevBridgeOp.SimPause, (r, c) =>
        {
            if (Interlocked.Increment(ref asked) <= 3)
            {
                c.Refuse(r, DevBridgeStatus.CondPending, "the thread is busy");
            }
            else
            {
                a.Engine.Healthy(r, c);
            }
        });

        (await a.Client.PauseAsync()).IsOk.Should().BeTrue();
        asked.Should().Be(4);
    }

    [Fact]
    public async Task PendingPastTheDeadline_SaysThatNothingWasDone()
    {
        await using Attached a = await Attached.ConnectAsync(
            new DevBridgeClientOptions { PendingDeadline = TimeSpan.FromSeconds(5) });
        a.Engine.On(DevBridgeOp.SimPause, (r, c) => c.Refuse(r, DevBridgeStatus.CondPending));

        BridgeResult<SimState> result = await a.Client.PauseAsync();

        result.Outcome.Should().Be(BridgeOutcome.NotTaken);
        result.Status.Should().Be(DevBridgeStatus.CondPending);
        a.Engine.Requests.Count(r => r.Op == DevBridgeOp.SimPause).Should().BeGreaterThan(1);
    }

    [Fact]
    public async Task ARequestNobodyAnswers_IsUnresponsive_AndTheConnectionStillServes()
    {
        await using Attached a = await Attached.ConnectAsync(
            new DevBridgeClientOptions { ReplyTimeout = TimeSpan.FromSeconds(15) });
        FakeRequest? held = null;
        FakeConnection? connection = null;
        a.Engine.On(DevBridgeOp.SimPause, (r, c) => (held, connection) = (r, c));

        (await a.Client.PauseAsync()).Outcome.Should().Be(BridgeOutcome.Unresponsive);

        // The late reply is dropped, and the next call gets its own.
        a.Engine.On(DevBridgeOp.SimState, (r, c) =>
        {
            connection!.Reply(held!, FakeEngine.Sim(1, 1, 0));
            c.Reply(r, FakeEngine.Sim(2, 0, 0));
        });
        (await a.Client.SimStateAsync()).Value.Should().Be(new SimState(2, 0, 0));
    }

    [Fact]
    public async Task RepliesThatOvertakeEachOther_ReachTheirOwnRequests()
    {
        await using Attached a = await Attached.ConnectAsync();
        TaskCompletionSource<(FakeRequest, FakeConnection)> stepSeen = new();
        a.Engine.On(DevBridgeOp.SimStep, (r, c) => stepSeen.SetResult((r, c)));

        Task<BridgeResult<SimState>> step = a.Client.StepAsync(5);
        (FakeRequest request, FakeConnection connection) = await stepSeen.Task;
        BridgeResult<EngineStatus> status = await a.Client.StatusAsync();
        status.Value!.Tick.Should().Be(7);
        step.IsCompleted.Should().BeFalse();
        connection.Reply(request, FakeEngine.Sim(12, 1, 5));

        (await step).Value.Should().Be(new SimState(12, 1, 5));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(16 + 3)]
    public async Task AMessageCutInTheMiddle_IsALostEngine(int sent)
    {
        await using Attached a = await Attached.ConnectAsync();
        a.Engine.On(DevBridgeOp.SimState, (r, c) =>
        {
            byte[] message = FakeConnection.Message(r.Op, r.Id, DevBridgeStatus.Ok, FakeEngine.Sim(1, 0, 0));
            c.Send(message[..sent]);
            c.Close();
        });

        BridgeResult<SimState> result = await a.Client.SimStateAsync();

        result.Outcome.Should().Be(BridgeOutcome.Lost);
        result.Message.Should().Contain("middle");
    }

    [Fact]
    public async Task AMessageLongerThanTheContractAllows_IsNotRead()
    {
        await using Attached a = await Attached.ConnectAsync();
        a.Engine.On(DevBridgeOp.SimState, (r, c) =>
        {
            byte[] header = FakeConnection.Message(r.Op, r.Id, DevBridgeStatus.Ok, Array.Empty<byte>());
            BitConverter.GetBytes(DevBridgeContract.MaxPayloadBytes + 1).CopyTo(header, 0);
            c.Send(header);
        });

        BridgeResult<SimState> result = await a.Client.SimStateAsync();

        result.Outcome.Should().Be(BridgeOutcome.Broken);
    }

    [Fact]
    public async Task AReplyThatNamesAnotherOperation_IsNotTaken()
    {
        await using Attached a = await Attached.ConnectAsync();
        a.Engine.On(DevBridgeOp.SimState, (r, c) =>
            c.Send(FakeConnection.Message(DevBridgeOp.CameraGet, r.Id, DevBridgeStatus.Ok, FakeEngine.Camera(0, 0, 1))));

        (await a.Client.SimStateAsync()).Outcome.Should().Be(BridgeOutcome.Broken);
    }

    [Fact]
    public async Task AnEngineThatDiesDuringACall_IsAResultWithItsExitCodeAndItsLog()
    {
        await using Attached a = await Attached.ConnectAsync();
        a.Engine.On(DevBridgeOp.SimStep, (r, c) => c.Close());

        BridgeResult<SimState> result = await a.Client.StepAsync(1);

        result.Outcome.Should().Be(BridgeOutcome.Lost);
        result.Loss!.ExitCode.Should().Be(134);
        result.Loss.LogTail.Should().Contain("[FATAL] the main loop failed: boom");
        // Later calls get the same answer without a socket.
        (await a.Client.StatusAsync()).Outcome.Should().Be(BridgeOutcome.Lost);
    }

    [Fact]
    public async Task AToolThatFollowsAnother_WaitsForTheEngineToNoticeThatItLeft()
    {
        using TempDirectory directory = new();
        using FakeEngine engine = new(directory.File("s")) { TurnAway = 3 };

        BridgeResult<DevBridgeClient> connected = await DevBridgeClient.ConnectAsync(
            engine.SocketPath,
            new DevBridgeClientOptions { BusyDeadline = TimeSpan.FromMinutes(2) },
            new StubObserver { Alive = true, ExitCode = null });

        connected.IsOk.Should().BeTrue(connected.Message);
        await connected.Value!.DisposeAsync();
    }

    [Fact]
    public async Task ASecondClient_IsToldThatTheBridgeIsTaken()
    {
        await using Attached a = await Attached.ConnectAsync();
        a.Observer.Alive = true;
        a.Observer.ExitCode = null;

        BridgeResult<DevBridgeClient> second = await DevBridgeClient.ConnectAsync(
            a.Engine.SocketPath, new DevBridgeClientOptions { BusyDeadline = TimeSpan.FromSeconds(1) }, a.Observer);

        second.Outcome.Should().Be(BridgeOutcome.Refused);
        second.Status.Should().Be(DevBridgeStatus.CondBusy);
        (await a.Client.SimStateAsync()).IsOk.Should().BeTrue();
    }

    [Fact]
    public async Task ConnectingToADyingEngine_IsALostEngine()
    {
        using TempDirectory directory = new();
        using FakeEngine engine = new(directory.File("s"));
        engine.On(DevBridgeOp.Hello, (r, c) => c.Close());

        BridgeResult<DevBridgeClient> connected = await DevBridgeClient.ConnectAsync(
            engine.SocketPath, observer: new StubObserver { Alive = false, ExitCode = 139 });

        connected.Outcome.Should().Be(BridgeOutcome.Lost);
        connected.Loss!.ExitCode.Should().Be(139);
    }

    [Fact]
    public async Task AnEngineOfAnotherMajorVersion_IsNotDrivenFurther()
    {
        using TempDirectory directory = new();
        using FakeEngine engine = new(directory.File("s"));
        engine.On(DevBridgeOp.Hello, (r, c) => c.Reply(r, FakeEngine.Bytes(new DevBridgeHello
        {
            ContractVersion = (DevBridgeContract.VersionMajor + 1) << 16,
        })));

        BridgeResult<DevBridgeClient> connected = await DevBridgeClient.ConnectAsync(engine.SocketPath);

        connected.Outcome.Should().Be(BridgeOutcome.Broken);
        connected.Message.Should().Contain("2.0").And.Contain("1.x");
    }

    [Fact]
    public async Task AnAttachmentThatIsCancelledBeforeHello_LeavesThePlaceFree()
    {
        using TempDirectory directory = new();
        using FakeEngine engine = new(directory.File("s"));
        using CancellationTokenSource giveUp = new();
        engine.On(DevBridgeOp.Hello, (r, c) => giveUp.Cancel());

        Func<Task> attach = () => DevBridgeClient.ConnectAsync(engine.SocketPath, cancellation: giveUp.Token);
        await attach.Should().ThrowAsync<OperationCanceledException>();

        engine.On(DevBridgeOp.Hello, engine.Healthy);
        BridgeResult<DevBridgeClient> next = await DevBridgeClient.ConnectAsync(
            engine.SocketPath, new DevBridgeClientOptions { BusyDeadline = TimeSpan.FromSeconds(20) },
            new StubObserver { Alive = true, ExitCode = null });
        next.IsOk.Should().BeTrue(next.Message);
        await next.Value!.DisposeAsync();
    }

    [Fact]
    public async Task AnEngineThatStopsReading_IsUnresponsive_AlsoForARequestThatDoesNotFitThePipe()
    {
        using ManualResetEventSlim goOn = new();
        await using Attached a = await Attached.ConnectAsync(
            new DevBridgeClientOptions { ReplyTimeout = TimeSpan.FromSeconds(5) });
        a.Engine.On(DevBridgeOp.SimPause, (r, c) => goOn.Wait());
        Task<BridgeResult<SimState>> unread = a.Client.PauseAsync();

        BridgeResult<System.Collections.Generic.IReadOnlyList<string>> large =
            await a.Client.LogTailAsync(1, new string('x', 8 << 20)).WaitAsync(TimeSpan.FromMinutes(1));

        large.Outcome.Should().Be(BridgeOutcome.Unresponsive);
        (await unread).Outcome.Should().Be(BridgeOutcome.Unresponsive);
        (await a.Client.StatusAsync()).Outcome.Should().Be(
            BridgeOutcome.Unresponsive, "the engine hangs, and it is this side that gave the connection up");
        goOn.Set();
    }
}
