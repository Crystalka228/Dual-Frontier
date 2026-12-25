using System;
using System.Threading;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.Interop;

namespace DualFrontier.Core.ECS;

/// <summary>
/// What a system may reach while it runs, and who answers for it: the world, the buses, the managed
/// stores of its mod, and its origin. <see cref="DualFrontier.Core.Scheduling.ParallelSystemScheduler"/>
/// pushes the context before each <c>SystemBase.Update</c> and pops it afterwards; the event bus
/// does the same around a handler that subscribed under it.
///
/// <para>
/// The context carries and does not guard: which components a system touches is declared by
/// <c>[SystemAccess]</c> and not checked here (MOD_OS_ARCHITECTURE section 10.2,
/// SystemExecutionContext). The slot belongs to one thread, which is why a system must not use
/// <c>async</c> (THREADING section 8, the async ban).
/// </para>
/// </summary>
public sealed class SystemExecutionContext
{
    private static readonly ThreadLocal<SystemExecutionContext?> _current = new();

    private readonly string _systemName;
    private readonly SystemOrigin _origin;
    private readonly string? _modId;
    private readonly IModFaultSink _faultSink;
    private readonly IGameServices? _services;
    private readonly NativeWorld _nativeWorld;
    private readonly IManagedStorageResolver? _managedStorageResolver;
    private readonly int _modLoad;

    private int _coreFaultWritten;

    /// <param name="systemName">Names the system in a fault report.</param>
    /// <param name="origin">Decides what a fault of the system does (<see cref="RouteFault"/>).</param>
    /// <param name="modId">The owning mod; null for a core system.</param>
    /// <param name="faultSink">Receives the faults of a mod system.</param>
    /// <param name="nativeWorld">World behind <c>SystemBase.NativeWorld</c>.</param>
    /// <param name="services">Buses behind <c>SystemBase.Services</c>; null when no system uses them.</param>
    /// <param name="managedStorageResolver">Finds the managed stores of the mod; null when no system uses them.</param>
    /// <param name="modLoad">Which load of the mod this is; 0 for the core and for a mod without a number.</param>
    internal SystemExecutionContext(
        string systemName,
        SystemOrigin origin,
        string? modId,
        IModFaultSink faultSink,
        NativeWorld nativeWorld,
        IGameServices? services = null,
        IManagedStorageResolver? managedStorageResolver = null,
        int modLoad = 0)
    {
        _systemName = systemName ?? throw new ArgumentNullException(nameof(systemName));
        _faultSink = faultSink ?? throw new ArgumentNullException(nameof(faultSink));
        _nativeWorld = nativeWorld ?? throw new ArgumentNullException(nameof(nativeWorld));

        _origin = origin;
        _modId = modId;
        _services = services;
        _managedStorageResolver = managedStorageResolver;
        _modLoad = modLoad;
    }

    /// <summary>The owning mod; null for the core.</summary>
    internal string? ModId => _modId;

    /// <summary>
    /// Which load of <see cref="ModId"/> the code belongs to: the id alone is shared by two of them while a mod is
    /// exchanged. 0 for the core and for a mod without a number.
    /// </summary>
    internal int ModLoad => _modLoad;

    /// <summary>The buses, or null when the scheduler was built without them.</summary>
    internal IGameServices? Services => _services;

    /// <summary>The native world.</summary>
    internal NativeWorld NativeWorld => _nativeWorld;

    /// <summary>
    /// The managed store of the owning mod for <typeparamref name="T"/>. Null for a core system,
    /// for a mod that did not register the type, and when there is no resolver.
    /// </summary>
    internal ManagedStore<T>? ResolveManagedStore<T>() where T : class, IComponent
    {
        if (_managedStorageResolver is null) return null;
        if (_modId is null) return null;
        return _managedStorageResolver.Resolve<T>(_modId);
    }

    /// <summary>
    /// Decides what happens to an exception that left the code of this context
    /// (CONCURRENCY_AND_MEMORY_MODEL section 7, fault policy). The fault of a mod goes to the sink
    /// and the caller goes on. The fault of the core is a bug of the engine: it is written to
    /// standard error, in every build, and the caller must rethrow it.
    /// </summary>
    /// <param name="ex">The exception.</param>
    /// <param name="modId">The mod at fault, or null when the caller must rethrow.</param>
    /// <param name="activity">What the system was doing.</param>
    /// <param name="eventType">The full name of the event a handler got; null otherwise.</param>
    internal FaultDisposition RouteFault(
        Exception ex, out string? modId, ModActivity activity = ModActivity.EventHandler, string? eventType = null)
    {
        if (_origin == SystemOrigin.Mod && _modId is not null)
        {
            _faultSink.ReportFault(ModFaultReport.Of(_modId, _systemName, activity, eventType, ex, _modLoad));
            modId = _modId;
            return FaultDisposition.ContainedMod;
        }

        modId = null;
        WriteCoreFault(ex, ModFaultReport.During(activity, eventType));
        return FaultDisposition.RethrowCore;
    }

    /// <summary>
    /// Writes the first core fault of this context. The rethrow does not always end the process: it
    /// can surface in a mod that published the event, which contains it, and then the same handler
    /// can fault on every tick.
    /// </summary>
    private void WriteCoreFault(Exception ex, string during)
    {
        if (Interlocked.Exchange(ref _coreFaultWritten, 1) != 0)
            return;

        EngineLog.Shared.WriteWithStack(
            EngineLogLevel.Error, "core", $"system '{_systemName}' in {during}", ex, "[FAULT][core]");

        // The rethrow can end the process.
        EngineLog.Shared.Flush();
    }

    /// <summary>
    /// The context of the system that runs on this thread. Null on a thread that runs none, such as
    /// the render thread.
    /// </summary>
    public static SystemExecutionContext? Current => _current.Value;

    /// <summary>
    /// Makes <paramref name="context"/> current on this thread. It does not nest: a second push
    /// without a pop is a bug of the caller and throws.
    /// </summary>
    internal static void PushContext(SystemExecutionContext context)
    {
        if (context is null)
            throw new ArgumentNullException(nameof(context));
        if (_current.Value is not null)
            throw new InvalidOperationException(
                "SystemExecutionContext is already set on this thread — nested push detected. " +
                "This indicates a scheduler bug: PushContext was called without a matching PopContext.");
        _current.Value = context;
    }

    /// <summary>Clears the slot of this thread. A push owes it in a <c>finally</c> block.</summary>
    internal static void PopContext()
    {
        _current.Value = null;
    }
}

/// <summary>What the caller of <see cref="SystemExecutionContext.RouteFault"/> must do next.</summary>
internal enum FaultDisposition
{
    /// <summary>The fault of a mod was reported; go on.</summary>
    ContainedMod,

    /// <summary>The fault of the core was written; rethrow it.</summary>
    RethrowCore,
}
