using System;
using System.Collections.Generic;
using DualFrontier.Core.ECS;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The systems of one mod, so that they can be disposed together when it leaves (K-L12). It
/// schedules nothing: the systems run in the graph all mods share. The shipped mods have one like
/// any other (K-L9).
/// </summary>
public sealed class ModSubScheduler
{
    private readonly string _modId;
    private readonly List<SystemBase> _systems = new();

    public ModSubScheduler(string modId)
    {
        _modId = modId ?? throw new ArgumentNullException(nameof(modId));
    }

    public string ModId => _modId;

    public IReadOnlyList<SystemBase> Systems => _systems;

    public int SystemCount => _systems.Count;

    public void AddSystem(SystemBase system)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        _systems.Add(system);
    }

    /// <summary>
    /// Disposes every system and forgets it. A throw from one system does not keep the others from
    /// being disposed.
    /// </summary>
    public void Teardown()
    {
        foreach (var system in _systems)
        {
            try { system.Dispose(); }
            catch { /* the unload goes on (MOD_OS_ARCHITECTURE section 9.4) */ }
        }
        _systems.Clear();
    }
}
