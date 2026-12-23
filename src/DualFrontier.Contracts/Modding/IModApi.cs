using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Core;

namespace DualFrontier.Contracts.Modding;

/// <summary>
/// Everything a mod may ask of the engine. A mod receives it in <see cref="IMod.Initialize"/>.
///
/// <para>
/// Components, systems and world seeders are registered while <see cref="IMod.Initialize"/> runs.
/// Events and contracts are open until the mod is released. A call outside its time throws
/// <see cref="InvalidOperationException"/> (MOD_OS_ARCHITECTURE section 4.1, registration
/// semantics).
/// </para>
/// </summary>
public interface IModApi
{
    /// <summary>
    /// Registers a component type kept in the native world, which is where a component belongs
    /// unless it cannot be <c>unmanaged</c> (K-L3). It crosses the native boundary by value, so it
    /// holds no references.
    /// </summary>
    void RegisterComponent<T>() where T : unmanaged, IComponent;

    /// <summary>
    /// Registers a component type that needs references, kept in a managed store of this mod
    /// (K-L3.1). The class must carry <c>[ManagedStorage]</c>, or the call throws. The store lives
    /// as long as the mod is loaded and is never saved.
    /// </summary>
    void RegisterManagedComponent<T>() where T : class, IComponent;

    /// <summary>
    /// Registers a system that needs nothing at construction: the type must have a public
    /// parameterless constructor. It declares what it reads and writes with <c>[SystemAccess]</c>
    /// and its cadence with <c>[TickRate]</c>.
    /// </summary>
    void RegisterSystem<T>() where T : class;

    /// <summary>
    /// Registers a system that needs a service at construction.
    ///
    /// <para>
    /// The factory runs during the call, on the thread that loads mods, with the simulation
    /// stopped. It must not touch the world: <see cref="Sdk.ISystemServices"/> carries services
    /// only, and the world arrives later through <c>ISystemContext</c>. A throw from it refuses
    /// the whole batch of mods being loaded.
    /// </para>
    /// </summary>
    void RegisterSystem<T>(Func<Sdk.ISystemServices, T> factory) where T : class;

    /// <summary>
    /// Registers an action that fills the starting world. It runs once for each registration,
    /// after the mod set is installed and before the first tick, outside the system graph.
    ///
    /// <para>
    /// Seeding is not a system, because a component type has one writer in the whole graph: a
    /// seeder that declared what it writes would collide with every system that owns one of those
    /// types.
    /// </para>
    ///
    /// <para>
    /// A reload registers and seeds again. A mod whose content must survive a reload looks at the
    /// world first and returns when the content is there.
    /// </para>
    /// </summary>
    void RegisterWorldSeeder(Action<Sdk.ISystemContext> seed);

    /// <summary>
    /// Publishes an event. Events are routed by type. The manifest must declare the capability to
    /// publish an event type that this mod does not own.
    /// </summary>
    void Publish<T>(T evt) where T : IEvent;

    /// <summary>
    /// Subscribes to an event type, under the same capability rule as <see cref="Publish{T}"/>.
    /// The engine removes the subscription when the mod is unloaded.
    /// </summary>
    void Subscribe<T>(Action<T> handler) where T : IEvent;

    /// <summary>
    /// Publishes a contract that other mods find with <see cref="TryGetContract{T}"/>. The engine
    /// withdraws it when the mod is unloaded.
    /// </summary>
    void PublishContract<T>(T contract) where T : IModContract;

    /// <summary>
    /// Finds a contract of another mod. False when no loaded mod publishes it, and the caller must
    /// be able to work without it.
    /// </summary>
    bool TryGetContract<T>(out T? contract) where T : class, IModContract;

    /// <summary>
    /// The capabilities the engine provides, in the form in which a manifest declares them.
    /// </summary>
    IReadOnlySet<string> GetKernelCapabilities();

    /// <summary>
    /// The manifest of the calling mod.
    /// </summary>
    ModManifest GetOwnManifest();

    /// <summary>
    /// The starting state the distribution declares, or null when the host has no distribution, as
    /// in a test or a tool. A mod whose purpose is to seed a scenario must refuse loudly on null:
    /// numbers of its own would look like a working colony and hide what was asked for.
    /// </summary>
    Distribution.ScenarioConfig? Scenario { get; }

    /// <summary>
    /// Writes a line to the log with the id of the mod.
    /// </summary>
    void Log(ModLogLevel level, string message);

    /// <summary>
    /// Field storage, or null when the host gives none. A mod must check
    /// (MOD_OS_ARCHITECTURE section 4.3, nullability).
    /// </summary>
    IModFieldApi? Fields { get; }

    /// <summary>
    /// Compute pipelines. Always null: no implementation exists
    /// (MOD_OS_ARCHITECTURE section 4.3, nullability).
    /// </summary>
    IModComputePipelineApi? ComputePipelines { get; }
}
