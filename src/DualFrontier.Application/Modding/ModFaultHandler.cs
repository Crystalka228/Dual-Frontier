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
/// Only the first fault of a mod is written. An event handler of a faulted mod stays subscribed and
/// can throw on every delivery, so the rest is counted. The fault of a mod that was unloaded stays readable
/// until the mod is active again, because the unload is what a player sees of it.
/// </para>
/// </summary>
internal sealed class ModFaultHandler : IModFaultSink
{
    /// <summary>The part of a message that is kept. The text comes from a mod and has no bound of its own.</summary>
    internal const int MaxMessageLength = 1000;

    private readonly object _lock = new();
    private readonly Dictionary<string, ModFault> _faults = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModFault> _ended = new(StringComparer.Ordinal);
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

    /// <summary>Records a fault, and writes it when it is the first one of the mod.</summary>
    public void ReportFault(ModFaultReport report)
    {
        if (report?.ModId is null) return;

        long tick = _tick();
        ModFault first;
        lock (_lock)
        {
            if (_faults.TryGetValue(report.ModId, out ModFault? known))
            {
                _faults[report.ModId] = known with { Count = known.Count + 1, LastTick = tick };
                return;
            }

            first = new ModFault(Bounded(report), tick, tick, Count: 1);
            _faults.Add(report.ModId, first);
            _ended.Remove(report.ModId);
            Interlocked.Increment(ref _revision);
        }

        // Outside the lock, so that the fault of another mod does not wait for this write.
        _log.Write(
            EngineLogLevel.Error, report.ModId,
            $"{first.FirstMessage} -- contained: the game goes on without the systems " +
            "of this mod, and its later faults are only counted.",
            mark: $"[FAULT][{report.ModId}]");

        // What broke the mod can end the process next, in native code too.
        _log.Flush();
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
    /// Ends the fault of a mod that leaves, so that the next one is a first fault again. An id without a
    /// fault is not an error.
    /// </summary>
    public void ClearFault(string modId)
    {
        if (modId is null) return;
        lock (_lock)
        {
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
