using System;
using System.Numerics;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Bridge.Commands;
using DualFrontier.Contracts.Analyzer;
using DualFrontier.Runtime.Sprite;

namespace DualFrontier.Launcher;

/// <summary>
/// Turns a drained <see cref="IRenderCommand"/> into a change of the scene state
/// or of the ambient tint, which <see cref="LauncherRenderer"/> reads when it
/// records the frame. It runs on the render thread only, and a command type
/// without an arm throws.
///
/// A sprite takes its atlas region among the procedural tiles of
/// <see cref="LauncherProceduralAtlas"/> from a hash of the entity id, so one
/// entity keeps its look. Its world position is the tile coordinate times
/// <see cref="WorldUnitsPerTile"/>.
/// </summary>
internal sealed class RenderCommandDispatcher
{
    /// <summary>World units per tile, the size of one tile of the procedural atlas.</summary>
    public const float WorldUnitsPerTile = 16f;

    private readonly SceneState _sceneState;

    /// <summary>
    /// The whole-scene tint: colour in XYZ, strength in W. It starts at strength 0,
    /// which leaves the scene untinted.
    /// </summary>
    public Vector4 AmbientTint { get; private set; } = new Vector4(1f, 1f, 1f, 0f);

    /// <summary>
    /// The per-channel factor of the tint: white blended toward the colour by the
    /// strength. At strength 0 it is exactly (1,1,1), so sprites and the clear
    /// colour stay as they are.
    /// </summary>
    public Vector3 AmbientModulation
    {
        get
        {
            float s = Math.Clamp(AmbientTint.W, 0f, 1f);
            return new Vector3(
                1f + ((AmbientTint.X - 1f) * s),
                1f + ((AmbientTint.Y - 1f) * s),
                1f + ((AmbientTint.Z - 1f) * s));
        }
    }

    public RenderCommandDispatcher(SceneState sceneState)
    {
        _sceneState = sceneState ?? throw new ArgumentNullException(nameof(sceneState));
    }

    public void Dispatch(IRenderCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        switch (command)
        {
            case EntityAppearedCommand cmd: HandlePawnSpawned(cmd); break;
            case EntityMovedCommand cmd: HandlePawnMoved(cmd); break;
            case EntityVanishedCommand cmd: HandlePawnDied(cmd); break;
            case TickAdvancedCommand cmd: HandleTickAdvanced(cmd); break;
            case AmbientTintCommand cmd: HandleAmbientTint(cmd); break;
            default:
                throw new NotSupportedException(
                    $"Unknown IRenderCommand type '{command.GetType().FullName}'. " +
                    "Add dispatch arm в RenderCommandDispatcher.Dispatch и accompanying handler.");
        }
    }

    private void HandlePawnSpawned(EntityAppearedCommand cmd)
    {
        int tileIndex = Math.Abs(cmd.Entity.GetHashCode()) % LauncherProceduralAtlas.TotalTiles;
        AtlasRegion region = LauncherProceduralAtlas.GetTileRegion(tileIndex);
        _sceneState.RegisterPawn(
            pawnId: cmd.Entity,
            region: region,
            position: new Vector2(cmd.X, cmd.Y) * WorldUnitsPerTile,
            scale: new Vector2(WorldUnitsPerTile, WorldUnitsPerTile));
    }

    private void HandlePawnMoved(EntityMovedCommand cmd)
    {
        // A move of an entity that was never shown is ignored.
        _sceneState.MovePawn(cmd.Entity, new Vector2(cmd.X, cmd.Y) * WorldUnitsPerTile);
    }

    private void HandlePawnDied(EntityVanishedCommand cmd)
    {
        // Hiding an entity that has no sprite is ignored too.
        _sceneState.DespawnPawn(cmd.Entity);
    }

    /// <summary>
    /// Stores the tint the renderer applies from the next frame. The values are
    /// clamped here, so a mod cannot drive the renderer out of range.
    /// </summary>
    private void HandleAmbientTint(AmbientTintCommand cmd)
    {
        AmbientTint = new Vector4(
            Math.Clamp(cmd.R, 0f, 1f),
            Math.Clamp(cmd.G, 0f, 1f),
            Math.Clamp(cmd.B, 0f, 1f),
            Math.Clamp(cmd.Strength, 0f, 1f));
    }

    [ReservedStub(
        ReservedStubPurpose.BuildComposition,
        "The HUD tick label has no renderer: the font and UI design is open (VULKAN_SUBSTRATE " +
        "section 8, open questions). The loop enqueues this command every tick, so the arm " +
        "accepts it; without one the default arm would throw.")]
    private void HandleTickAdvanced(TickAdvancedCommand cmd)
    {
    }
}
