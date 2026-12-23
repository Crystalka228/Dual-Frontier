using System;
using DualFrontier.Core.Interop.DevBridge;
namespace DualFrontier.DevBridge.Client;

/// <summary>
/// The answer to one call. A lost or confused engine is an answer too, not an exception, because a
/// tool has to report it with the exit code and the log rather than end on a socket error.
/// </summary>
public sealed record BridgeResult<T>
{
    private BridgeResult(BridgeOutcome outcome, T? value, DevBridgeStatus status, string message, EngineLoss? loss)
    {
        Outcome = outcome;
        Value = value;
        Status = status;
        Message = message;
        Loss = loss;
    }

    public BridgeOutcome Outcome { get; }

    /// <summary>Set only when <see cref="IsOk"/>.</summary>
    public T? Value { get; }

    /// <summary>The status the engine answered with; DF_OK when no status came.</summary>
    public DevBridgeStatus Status { get; }

    /// <summary>A sentence for a person; empty when all went well.</summary>
    public string Message { get; }

    /// <summary>The thread that was asked, for an answer that did not come.</summary>
    public EngineThread? Thread { get; private init; }

    /// <summary>The operation of the contract behind a refusal or a broken reply, when it is known.</summary>
    public DevBridgeOp? Op { get; private init; }

    /// <summary>What is known about the engine when <see cref="Outcome"/> is Lost.</summary>
    public EngineLoss? Loss { get; }

    public bool IsOk => Outcome == BridgeOutcome.Ok;

    public static BridgeResult<T> Ok(T value)
        => new(BridgeOutcome.Ok, value, DevBridgeStatus.Ok, string.Empty, null);

    public static BridgeResult<T> Refused(DevBridgeStatus status, string message, DevBridgeOp? asked = null)
        => new(BridgeOutcome.Refused, default, status, message, null) { Op = asked };

    public static BridgeResult<T> NotTaken(string message, EngineThread asked = EngineThread.Any)
        => new(BridgeOutcome.NotTaken, default, DevBridgeStatus.CondPending, message, null) { Thread = asked };

    public static BridgeResult<T> Unresponsive(string message, EngineThread asked = EngineThread.Any)
        => new(BridgeOutcome.Unresponsive, default, DevBridgeStatus.Ok, message, null) { Thread = asked };

    public static BridgeResult<T> Lost(EngineLoss loss)
        => new(BridgeOutcome.Lost, default, DevBridgeStatus.Ok, loss.Detail, loss);

    public static BridgeResult<T> Broken(string message, DevBridgeOp? asked = null)
        => new(BridgeOutcome.Broken, default, DevBridgeStatus.Ok, message, null) { Op = asked };

    /// <summary>The same failure as an answer of another type. Not for a successful one.</summary>
    public BridgeResult<TOther> As<TOther>()
    {
        if (IsOk)
        {
            throw new InvalidOperationException("A successful answer has a value and cannot change its type.");
        }

        return new BridgeResult<TOther>(Outcome, default, Status, Message, Loss) { Thread = Thread, Op = Op };
    }
}
