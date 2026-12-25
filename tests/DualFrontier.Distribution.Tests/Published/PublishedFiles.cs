using System;
using System.Collections.Generic;
using System.Linq;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>
/// The files of a published folder, all of them. Whoever adds a file to the game adds it here, and one that
/// comes or goes by accident is seen.
/// </summary>
internal static class PublishedFiles
{
    /// <summary>What a player gets.</summary>
    public static IReadOnlyList<string> OfThePlayer { get; } = Lines(
        """
        DualFrontier.Launcher
        DualFrontier.Launcher.deps.json
        DualFrontier.Launcher.dll
        DualFrontier.Launcher.runtimeconfig.json
        game.manifest.json

        DualFrontier.Application.dll
        DualFrontier.Contracts.dll
        DualFrontier.Core.dll
        DualFrontier.Core.Interop.dll
        DualFrontier.Core.Native.so
        DualFrontier.Runtime.dll

        DualFrontier.AI.dll
        DualFrontier.Components.dll
        DualFrontier.Events.dll
        DualFrontier.Systems.dll

        mods/dualfrontier.vanilla.core/dualfrontier.vanilla.core.dll
        mods/dualfrontier.vanilla.core/mod.manifest.json
        mods/DualFrontier.Mod.Vanilla.Combat/DualFrontier.Mod.Vanilla.Combat.dll
        mods/DualFrontier.Mod.Vanilla.Combat/mod.manifest.json
        mods/DualFrontier.Mod.Vanilla.Inventory/DualFrontier.Mod.Vanilla.Inventory.dll
        mods/DualFrontier.Mod.Vanilla.Inventory/mod.manifest.json
        mods/DualFrontier.Mod.Vanilla.Magic/DualFrontier.Mod.Vanilla.Magic.dll
        mods/DualFrontier.Mod.Vanilla.Magic/mod.manifest.json
        mods/DualFrontier.Mod.Vanilla.Pawn/DualFrontier.Mod.Vanilla.Pawn.dll
        mods/DualFrontier.Mod.Vanilla.Pawn/mod.manifest.json
        mods/DualFrontier.Mod.Vanilla.Scenario/DualFrontier.Mod.Vanilla.Scenario.dll
        mods/DualFrontier.Mod.Vanilla.Scenario/mod.manifest.json
        mods/DualFrontier.Mod.Vanilla.World/DualFrontier.Mod.Vanilla.World.dll
        mods/DualFrontier.Mod.Vanilla.World/mod.manifest.json

        mods/dualfrontier.weather.contracts/dualfrontier.weather.contracts.dll
        mods/dualfrontier.weather.contracts/mod.manifest.json
        mods/DualFrontier.Mod.Weather/DualFrontier.Mod.Weather.dll
        mods/DualFrontier.Mod.Weather/mod.manifest.json

        assets/fonts/Exo2-OFL.txt
        assets/fonts/PlexMono-OFL.txt
        assets/fonts/Tektur-OFL.txt
        assets/fonts/ui.dfatlas
        assets/shaders/clearcolor.frag.spv
        assets/shaders/clearcolor.vert.spv
        assets/shaders/diffusion.comp.spv
        assets/shaders/noop.comp.spv
        assets/shaders/planet.frag.spv
        assets/shaders/sky.frag.spv
        assets/shaders/sprite.frag.spv
        assets/shaders/sprite.vert.spv
        assets/shaders/ui.frag.spv
        assets/shaders/ui.vert.spv
        """);

    /// <summary>The same with the development bridge.</summary>
    public static IReadOnlyList<string> WithTheBridge { get; } = [.. OfThePlayer, "DualFrontier.DevBridge.dll"];

    private static List<string> Lines(string text)
        => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
