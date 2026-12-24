using System;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Mod.Weather.Contracts;

namespace DualFrontier.Mod.Weather;

/// <summary>
/// Turns a weather transition into a colour over the whole scene. It reads and writes no component: it listens and
/// paints.
///
/// <para>
/// <c>WeatherChangedEvent</c> belongs to the shared contracts mod, so the manifest of this mod declares
/// <c>mod.dualfrontier.weather.contracts.subscribe:&lt;full name of the event&gt;</c>, and the capability gate asks
/// for it.
/// </para>
///
/// <para>
/// The context is kept for the presentation alone. A system must not keep it for the world, whose views end with the
/// tick; <c>SetAmbientTint</c> hands a colour to the engine and touches no world state. Do not copy this for the
/// access to components.
/// </para>
/// </summary>
[SystemAccess(
    reads:  new Type[0],
    writes: new Type[0])]
[TickRate(TickRates.NORMAL)]
public sealed class WeatherPresentationSystem : ISimulationSystem
{
    /// <summary>
    /// The tint of each kind: the colour and the strength it has at full intensity. The engine has no opinion about
    /// what a storm looks like.
    /// </summary>
    internal static readonly (float R, float G, float B, float Strength)[] TintTable =
    {
        /* Clear      */ (1.00f, 1.00f, 1.00f, 0.00f),
        /* Rain       */ (0.55f, 0.70f, 0.95f, 0.55f),
        /* Storm      */ (0.30f, 0.34f, 0.45f, 0.80f),
        /* Fog        */ (0.80f, 0.82f, 0.85f, 0.60f),
        /* Snow       */ (0.88f, 0.94f, 1.00f, 0.50f),
        /* EtherStorm */ (0.72f, 0.35f, 0.95f, 0.85f),
    };

    // Null until this instance has painted: OnDispose gets no context, and it takes back only what this instance has
    // given.
    private ISystemContext? _painted;

    /// <inheritdoc />
    public void Initialize(ISystemContext context)
    {
        context.Subscribe<WeatherChangedEvent>(evt =>
        {
            (float r, float g, float b, float strength) = TintFor(evt.Kind);
            _painted = context;

            // A mild rain tints less than a downpour. The strength of Clear is 0, so it restores the scene exactly.
            context.SetAmbientTint(r, g, b, strength * evt.Intensity);
        });
    }

    /// <summary>Does nothing: all of this system's work is in its event handler.</summary>
    public void Tick(ISystemContext context)
    {
    }

    /// <summary>
    /// Takes the tint of this instance off the scene. The end of the subscription only stops later ones, and a mod
    /// that left during a storm would leave the scene dark. An instance that has painted nothing leaves the tint
    /// alone: it can be that of the version that runs on, when this one was refused.
    /// </summary>
    public void OnDispose()
    {
        // Strength 0 changes no pixel.
        _painted?.SetAmbientTint(1f, 1f, 1f, 0f);
        _painted = null;
    }

    /// <summary>The tint of a kind, and none for a value that is not in the table.</summary>
    internal static (float R, float G, float B, float Strength) TintFor(WeatherKind kind)
    {
        int index = (int)kind;
        return index >= 0 && index < TintTable.Length
            ? TintTable[index]
            : TintTable[(int)WeatherKind.Clear];
    }
}
