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
/// Only the first fault of each load of a mod is written. An event handler of a faulted mod stays subscribed until the
/// unload and can throw on every delivery, so the rest is counted. The fault of a mod that was unloaded stays
/// readable until the mod is active again, because the unload is what a player sees of it.
/// </para>
///
/// <para>
/// A fault belongs to one load of the mod. While a mod is exchanged, two loads of it are there, and the fault of
/// the one must neither stop the other nor be forgotten with it. A question by id gets the fault of the newest
/// load that has one.
/// </para>
///
/// <para>
/// Code of a mod can still run after its unload, on a thread of its own for example. A fault of it is one of a
/// mod that has left: written once, readable like the fault with which a mod left when there is none, and no
/// reason to unload anything. When another load of the mod runs, it is only written: nothing is wrong with that one.
/// </para>
/// </summary>
internal sealed class ModFaultHandler : IModFaultSink
{
    /// <summary>The part of a message that is kept. The text comes from a mod and has no bound of its own.</summary>
    internal const int MaxMessageLength = 1000;

    private readonly object _lock = new();
    private readonly Dictionary<(string ModId, int Load), ModFault> _faults = new();
    private readonly Dictionary<string, ModFault> _ended = new(StringComparer.Ordinal);

    // The mods that have left, and whether a fault since then has been written.
    private readonly Dictionary<string, bool> _left = new(StringComparer.Ordinal);

    // The same for single loads, whether their mod has left with them or not.
    private readonly Dictionary<(string ModId, int Load), bool> _loadsThatLeft = new();
    private readonly EngineLog _log;
    private readonly Func<long> _tick;
    private long _revision;

    /// <param name="log">Receives the first fault of each load of a mod; null means the log of the process.</param>
    /// <param name="tick">The tick that runs now; null means 0, for a host without one.</param>
    public ModFaultHandler(EngineLog? log = null, Func<long>? tick = null)
    {
        _log = log ?? EngineLog.Shared;
        _tick = tick ?? (static () => 0);
    }

    /// <summary>
    /// Grows when a load of a mod faults for the first time, when its fault ends, and when an ended one is
    /// forgotten. The count of a known fault does not move it. It is one read, for a screen that asks in every frame.
    /// </summary>
    public long Revision => Interlocked.Read(ref _revision);

    /// <summary>
    /// Records a fault, and writes it when it is the first one of its load. False for a mod or a load that has left.
    /// One that nobody has heard of counts as loaded, so that a fault in doubt is not passed over.
    /// </summary>
    public bool ReportFault(ModFaultReport report)
    {
        if (report?.ModId is null) return false;

        long tick = _tick();
        (string ModId, int Load) load = (report.ModId, report.ModLoad);
        ModFault first;
        bool hasLeft, isLate;
        lock (_lock)
        {
            if (_faults.TryGetValue(load, out ModFault? known))
            {
                _faults[load] = known with { Count = known.Count + 1, LastTick = tick };
                return true;
            }

            hasLeft = _left.TryGetValue(report.ModId, out bool isWritten);
            isLate = hasLeft || _loadsThatLeft.TryGetValue(load, out isWritten);
            if (isLate && isWritten)
                return false;

            first = new ModFault(Bounded(report), tick, tick, Count: 1, IsCounted: !isLate) { ModLoad = report.ModLoad };
            if (hasLeft)
            {
                _left[report.ModId] = true;
                if (_ended.TryAdd(report.ModId, first))
                    Interlocked.Increment(ref _revision);
            }
            else if (isLate)
            {
                _loadsThatLeft[load] = true;
            }
            else
            {
                _faults.Add(load, first);
                _ended.Remove(report.ModId);
                Interlocked.Increment(ref _revision);
            }
        }

        // Outside the lock, so that the fault of another mod does not wait for this write.
        _log.Write(
            EngineLogLevel.Error, report.ModId,
            first.FirstMessage + (isLate
                ? $" -- {(hasLeft ? "the mod" : "this version of the mod")} has been unloaded already, and code of it " +
                  "still ran. Later faults of it are not written."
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
            return NewestFaultOf(modId);
    }

    /// <summary>Whether a load of the mod that is still there has a fault.</summary>
    public bool HasFault(string modId) => GetFault(modId) is not null;

    /// <summary>The same as <see cref="GetFault"/>, or else the fault with which the mod was unloaded.</summary>
    public ModFault? GetLastFault(string modId)
    {
        if (modId is null) return null;
        lock (_lock)
            return NewestFaultOf(modId) ?? _ended.GetValueOrDefault(modId);
    }

    /// <summary>
    /// The faults of the loaded mods, then those with which mods were unloaded: at most one of each kind for a mod.
    /// </summary>
    public IReadOnlyList<ModFault> ReadFaults()
    {
        lock (_lock)
        {
            if (_faults.Count + _ended.Count == 0)
                return Array.Empty<ModFault>();
            var all = new List<ModFault>(_faults.Count + _ended.Count);
            foreach (string modId in FaultedMods())
                all.Add(NewestFaultOf(modId)!);
            all.AddRange(_ended.Values);
            return all;
        }
    }

    /// <summary>A snapshot of the ids of the faulted mods.</summary>
    public IReadOnlyList<string> GetFaultedMods()
    {
        lock (_lock)
            return _faults.Count == 0 ? Array.Empty<string>() : FaultedMods();
    }

    // The caller holds the lock.
    private List<string> FaultedMods()
    {
        var ids = new List<string>(_faults.Count);
        foreach ((string modId, int _) in _faults.Keys)
        {
            if (!ids.Contains(modId))
                ids.Add(modId);
        }
        return ids;
    }

    // The caller holds the lock.
    private ModFault? NewestFaultOf(string modId)
    {
        ModFault? newest = null;
        foreach (KeyValuePair<(string ModId, int Load), ModFault> fault in _faults)
        {
            if (fault.Key.ModId == modId && (newest is null || fault.Key.Load > newest.ModLoad))
                newest = fault.Value;
        }
        return newest;
    }

    /// <summary>
    /// Notes that a mod has left and ends the faults of all its loads, so that the next one after a load is a first
    /// fault again. An id without a fault is not an error.
    /// </summary>
    public void ClearFault(string modId)
    {
        if (modId is null) return;
        lock (_lock)
        {
            _left[modId] = false;
            if (NewestFaultOf(modId) is not { } last)
                return;
            while (NewestFaultOf(modId) is { } fault)
                _faults.Remove((modId, fault.ModLoad));
            _ended[modId] = last with { IsCounted = false };
            Interlocked.Increment(ref _revision);
        }
    }

    /// <summary>
    /// Notes that one load of a mod has left and ends its fault. Other loads of the mod, and the mod as a whole, count
    /// as loaded as before.
    /// </summary>
    /// <param name="modId">The mod.</param>
    /// <param name="load">Its load. A fault that came without a number is not taken for one of a load that left.</param>
    /// <param name="keepRecord">
    /// Whether the fault stays readable as the one with which the mod was unloaded. Not while another load runs: a
    /// player would read of a healthy mod that it was stopped.
    /// </param>
    public void EndFaultsOf(string modId, int load, bool keepRecord)
    {
        if (modId is null) return;
        lock (_lock)
        {
            if (load != 0)
                _loadsThatLeft.TryAdd((modId, load), false);
            if (!_faults.Remove((modId, load), out ModFault? fault))
                return;
            if (keepRecord)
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
