using System.Collections.Generic;
using DualFrontier.Application.Bridge;
using DualFrontier.Contracts.Core;

namespace DualFrontier.Modding.Tests.Fixtures;

/// <summary>
/// Records what a mod asked the engine to paint, in place of the bridge to a renderer, so that a test
/// sees the presentation without a Vulkan device.
/// </summary>
internal sealed class RecordingPresentationSink : IPresentationSink
{
    public List<(float R, float G, float B, float Strength)> Calls { get; } = new();

    /// <summary>The sprites shown, in order: entity, x, y.</summary>
    public List<(EntityId Entity, float X, float Y)> Shown { get; } = new();

    /// <summary>The sprites moved, in order: entity, x, y.</summary>
    public List<(EntityId Entity, float X, float Y)> Moved { get; } = new();

    public List<EntityId> Hidden { get; } = new();

    public void SetAmbientTint(float r, float g, float b, float strength)
        => Calls.Add((r, g, b, strength));

    public void ShowEntitySprite(EntityId entity, float x, float y) => Shown.Add((entity, x, y));

    public void MoveEntitySprite(EntityId entity, float x, float y) => Moved.Add((entity, x, y));

    public void HideEntitySprite(EntityId entity) => Hidden.Add(entity);
}
