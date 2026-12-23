using System;
namespace DualFrontier.DevBridge.Client;

/// <summary>How long a client waits. The defaults leave room for a machine under heavy load.</summary>
public sealed record DevBridgeClientOptions
{
    /// <summary>For the socket to accept and HELLO to be answered.</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>For one reply. A full step of the contract fits well inside.</summary>
    public TimeSpan ReplyTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>For how long a request answered with DF_COND_PENDING is sent again.</summary>
    public TimeSpan PendingDeadline { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// For how long a connection that the engine closes before HELLO is tried again. The engine serves
    /// one tool at a time and may not yet have noticed that the last one left.
    /// </summary>
    public TimeSpan BusyDeadline { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The options of a caller who gives one time for the engine to take and answer a request.</summary>
    public static DevBridgeClientOptions Waiting(TimeSpan wait)
        => new() { ConnectTimeout = wait, ReplyTimeout = wait, PendingDeadline = wait, BusyDeadline = wait };

    /// <summary>For an engine whose connection ended to have left an exit code.</summary>
    public TimeSpan LossSettle { get; init; } = TimeSpan.FromSeconds(20);
}
