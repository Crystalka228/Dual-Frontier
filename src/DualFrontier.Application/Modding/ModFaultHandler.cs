using System;
using System.Collections.Generic;
using System.Threading;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.ECS;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Remembers which mods faulted, for the next <see cref="ModIntegrationPipeline.Apply"/> to unload
/// them (MOD_OS_ARCHITECTURE section 9.5, the fault path), and says so in the log. It does
/// not unload anything itself: a fault arrives inside a tick, and the graph cannot change there.
///
/// <para>
/// Faults arrive on the worker threads of a phase and on the threads that deliver events; the
/// pipeline reads and clears them on its own thread. Every member may be called from any thread.
/// </para>
///
/// <para>
/// Only the first fault of a mod is written. An event handler of a faulted mod stays subscribed until the
/// unload and can throw on every delivery, so the rest is counted. The fault of a mod that was unloaded stays
/// readable until the mod is active again, because the unload is what a player sees of it.
/// </para>
///
/// <para>
/// Code of a mod can still run after its unload, on a thread of its own for example. A fault of it is one of a
/// mod that has left: written once, readable like the fault with which a mod left when there is none, and no
/// reason to unload anything.
/// </para>
/// </summary>
internal sealed class ModFaultHandler : IModFaultSink
{
    /// <summary>The part of a message that is kept. The text comes from a mod and has no bound of its own.</summary>
    internal const int MaxMessageLength = 1000;

    private readonly object _lock = new();
    private readonly Dictionary<string, ModFault> _faults = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModFault> _ended = new(StringComparer.Ordinal);

    // The mods that have left, and whether a fault since then has been written.
    private readonly Dictionary<string, bool> _left = new(StringComparer.Ordinal);
    private readonly EngineLog _log;
    private readonly Func<long> _tick;
    private long _revision;

    /// <param name="log">Receives the first fault of each mod; null means the log of the process.</param>
    /// <param name="tick">The tick that runs now; null means 0, for a host without one.</param>
    public ModFaultHandler(EngineLog? log = null, Func<long>? tick = null)
    {
        _log = log ?? EngineLog.Shared;
        _tick = tick ?? (static () => 0);
    }

    /// <summary>
    /// Grows when a mod faults for the first time, when its fault ends, and when an ended one is forgotten. The
    /// count of a known fault does not move it. It is one read, for a screen that asks in every frame.
    /// </summary>
    public long Revision => Interlocked.Read(ref _revision);

    /// <summary>
    /// Records a fault, and writes it when it is the first one of the mod. False for a mod that has left. One that
    /// nobody has heard of counts as loaded, so that a fault in doubt is not passed over.
    /// </summary>
    public bool ReportFault(ModFaultReport report)
    {
        if (report?.ModId is null) return false;

        long tick = _tick();
        ModFault first;
        bool isLate;
        lock (_lock)
        {
            if (_faults.TryGetValue(report.ModId, out ModFault? known))
            {
                _faults[report.ModId] = known with { Count = known.Count + 1, LastTick = tick };
                return true;
            }

            isLate = _left.TryGetValue(report.ModId, out bool isWritten);
            if (isWritten)
                return false;

            first = new ModFault(Bounded(report), tick, tick, Count: 1, IsCounted: !isLate);
            if (isLate)
            {
                _left[report.ModId] = true;
                if (_ended.TryAdd(report.ModId, first))
                    Interlocked.Increment(ref _revision);
            }
            else
            {
                _faults.Add(report.ModId, first);
                _ended.Remove(report.ModId);
                Interlocked.Increment(ref _revision);
            }
        }

        // Outside the lock, so that the fault of another mod does not wait for this write.
        _log.Write(
            EngineLogLevel.Error, report.ModId,
            first.FirstMessage + (isLate
                ? " -- the mod has been unloaded already, and code of it still ran. Later faults of it are not written."
                : " -- contained: the game goes on without the systems " +
                  "of this mod, and its later faults are only counted."),
            mark: $"[FAULT][{report.ModId}]");

        // What broke the mod can end the process next, in native code too.
        _log.Flush();
        return !isLate;
    }

    /// <summary>
    /// The code of the mod is about to run, so its faults are those of a loaded mod until <see cref="ClearFault"/>.
    /// </summary>
    public void NoteLoaded(string modId)
    {
        if (modId is null) return;
        lock (_lock)
            _left.Remove(modId);
    }

    /// <summary>The fault of a loaded mod, or null when it has none since it was loaded.</summary>
    public ModFault? GetFault(string modId)
    {
        if (modId is null) return null;
        lock (_lock)
        {
            return _faults.TryGetValue(modId, out ModFault? fault) ? fault : null;
        }
    }

    /// <summary>The same, or else the fault with which the mod was unloaded.</summary>
    public ModFault? GetLastFault(string modId)
    {
        if (modId is null) return null;
        lock (_lock)
        {
            return _faults.TryGetValue(modId, out ModFault? fault) || _ended.TryGetValue(modId, out fault)
                ? fault
                : null;
        }
    }

    /// <summary>The faults of the loaded mods, then those with which mods were unloaded.</summary>
    public IReadOnlyList<ModFault> ReadFaults()
    {
        lock (_lock)
        {
            if (_faults.Count + _ended.Count == 0)
                return Array.Empty<ModFault>();
            var all = new List<ModFault>(_faults.Count + _ended.Count);
            all.AddRange(_faults.Values);
            all.AddRange(_ended.Values);
            return all;
        }
    }

    /// <summary>A snapshot of the ids of the faulted mods.</summary>
    public IReadOnlyList<string> GetFaultedMods()
    {
        lock (_lock)
        {
            if (_faults.Count == 0)
                return Array.Empty<string>();
            return new List<string>(_faults.Keys);
        }
    }

    /// <summary>
    /// Notes that a mod has left and ends its fault, so that the next one after a load is a first fault again. An
    /// id without a fault is not an error.
    /// </summary>
    public void ClearFault(string modId)
    {
        if (modId is null) return;
        lock (_lock)
        {
            _left[modId] = false;
            if (!_faults.Remove(modId, out ModFault? fault))
                return;
            _ended[modId] = fault with { IsCounted = false };
            Interlocked.Increment(ref _revision);
        }
    }

    /// <summary>Forgets the fault of an earlier load, now that the mod is active again.</summary>
    public void ForgetEndedFault(string modId)
    {
        if (modId is null) return;
        lock (_lock)
        {
            if (_ended.Remove(modId))
                Interlocked.Increment(ref _revision);
        }
    }

    private static ModFaultReport Bounded(ModFaultReport report) => report with
    {
        System = report.System is null ? null : EngineLog.OneLine(report.System, MaxMessageLength),
        EventType = report.EventType is null ? null : EngineLog.OneLine(report.EventType, MaxMessageLength),
        ExceptionKind = EngineLog.OneLine(report.ExceptionKind, MaxMessageLength),
        Text = EngineLog.OneLine(report.Text, MaxMessageLength),
    };
}
