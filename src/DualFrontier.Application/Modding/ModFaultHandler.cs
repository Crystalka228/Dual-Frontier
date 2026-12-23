using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using DualFrontier.Core.ECS;

namespace DualFrontier.Application.Modding;

/// <summary>What is known about the faults of one mod since it was loaded.</summary>
/// <param name="FirstMessage">The system, the exception type and the message of the first fault, on one line.</param>
/// <param name="Count">All faults so far, the first one included.</param>
internal sealed record ModFault(string FirstMessage, long Count);

/// <summary>
/// Remembers which mods faulted, for the next <see cref="ModIntegrationPipeline.Apply"/> to unload
/// them (MOD_OS_ARCHITECTURE section 9.5, the fault path), and says so on standard error. It does
/// not unload anything itself: a fault arrives inside a tick, and the graph cannot change there.
///
/// <para>
/// Faults arrive on the worker threads of a phase and on the threads that deliver events; the
/// pipeline reads and clears them on its own thread. Every member may be called from any thread.
/// </para>
///
/// <para>
/// Only the first fault of a mod is written. An event handler of a faulted mod stays subscribed and
/// can throw on every delivery, so the rest is counted. Only text is kept: the exception object
/// would hold the load context of the mod.
/// </para>
/// </summary>
internal sealed class ModFaultHandler : IModFaultSink
{
    /// <summary>The part of a message that is kept. The text comes from a mod and has no bound of its own.</summary>
    internal const int MaxMessageLength = 1000;

    private static readonly TimeSpan WriteWait = TimeSpan.FromMilliseconds(100);

    private readonly object _lock = new();
    private readonly Dictionary<string, ModFault> _faults = new(StringComparer.Ordinal);
    private readonly TextWriter? _log;

    /// <param name="log">Receives the first fault of each mod; null means standard error.</param>
    public ModFaultHandler(TextWriter? log = null) => _log = log;

    /// <summary>Records a fault, and writes it when it is the first one of the mod.</summary>
    public void ReportFault(string modId, string message)
    {
        if (modId is null) return;

        string firstMessage;
        lock (_lock)
        {
            if (_faults.TryGetValue(modId, out ModFault? known))
            {
                _faults[modId] = known with { Count = known.Count + 1 };
                return;
            }

            firstMessage = ToOneLine(message);
            _faults.Add(modId, new ModFault(firstMessage, Count: 1));
        }

        // Outside the lock, so that the fault of another mod does not wait for this write.
        Write($"[FAULT][{modId}] {firstMessage} -- contained: the game goes on without the systems " +
              "of this mod, and its later faults are only counted.");
    }

    /// <summary>The fault of a mod, or null when it has none since it was loaded.</summary>
    public ModFault? GetFault(string modId)
    {
        if (modId is null) return null;
        lock (_lock)
        {
            return _faults.TryGetValue(modId, out ModFault? fault) ? fault : null;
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
    /// Forgets the faults of a mod, so that the next one is a first fault again. An id without a
    /// fault is not an error.
    /// </summary>
    public void ClearFault(string modId)
    {
        if (modId is null) return;
        lock (_lock)
        {
            _faults.Remove(modId);
        }
    }

    private static string ToOneLine(string? message)
    {
        string text = message ?? string.Empty;
        if (text.Length > MaxMessageLength)
            text = text.Substring(0, MaxMessageLength) + "...";
        return text.ReplaceLineEndings(" ");
    }

    /// <summary>
    /// Writes on a thread of its own and waits for it only briefly. Standard error can be a pipe
    /// that nobody reads, and a write to it would then hold the tick for as long as that lasts.
    /// </summary>
    private void Write(string line)
    {
        var writer = new Thread(() =>
        {
            try
            {
                (_log ?? Console.Error).WriteLine(line);
            }
            catch (Exception)
            {
                // An exception that leaves a thread ends the process, and this one only reports.
            }
        })
        {
            IsBackground = true,
            Name = "ModFaultLog",
        };
        writer.Start();
        writer.Join(WriteWait);
    }
}
