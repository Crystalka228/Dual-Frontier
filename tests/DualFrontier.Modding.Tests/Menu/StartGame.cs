using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Application.Settings;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>The menu over a disk of manifests, with what the game keeps between two starts.</summary>
internal sealed class StartGame : IModDiscoverer
{
    internal const string Root = "tests.start.root";

    /// <summary>No mod is named in it, so whoever declares it can give it.</summary>
    internal const string Capability = "kernel.publish:Some.Event";

    internal static readonly ModOffRecord Broke = new("fault", "It broke.", "0.9.0", 2000, "2026-12-24T10:15:00Z");

    private static readonly string Replaced = typeof(ApplyAgainstActiveModsTests.Bridge).FullName!;

    private readonly Dictionary<string, ModManifest> _disk = new();

    internal StartGame(params string[] switchedOn)
    {
        SwitchedOn = switchedOn;
        Menu = new StartChoiceController(
            this, [Root], () => SwitchedOn, Off.GetValueOrDefault, keep: modIds => SwitchedOn = modIds, forgetOff: modId => Off.Remove(modId));
    }

    internal IModMenu Menu { get; }
    internal IReadOnlyList<string> SwitchedOn { get; private set; }
    internal Dictionary<string, ModOffRecord> Off { get; } = new();
    internal Exception? DiskFailure { get; set; }

    /// <summary>The id that two folders hold; null for none.</summary>
    internal string? ThereTwice { get; init; }

    /// <param name="replacesTwice">Whether the manifest names the system twice, which the parser lets pass.</param>
    internal static ModManifest Manifest(
        string id, bool replaces = false, bool replacesTwice = false, string version = "1.0.0",
        ModKind kind = ModKind.Regular, string? engine = null, string? gives = null, string? asks = null, params ModDependency[] needs)
        => new()
        {
            ApiVersion = engine is null ? null : VersionConstraint.Parse(engine),
            Id = id,
            Name = id,
            Version = version,
            Kind = kind,
            Dependencies = needs,
            Capabilities = ManifestCapabilities.Parse(asks is null ? [] : [asks], gives is null ? [] : [gives]),
            Replaces = replacesTwice ? [Replaced, Replaced] : replaces ? [Replaced] : [],
        };

    internal void Put(params ModManifest[] manifests)
    {
        foreach (ModManifest manifest in manifests)
            _disk[manifest.Id] = manifest;
    }

    internal void Delete(string modId) => _disk.Remove(modId).Should().BeTrue();

    /// <summary>The choice itself, which can look at the disk again while it is made.</summary>
    internal ModChoice Open() => new(
        new NothingLoaded(), Discover(), new HashSet<string> { Root }, new HashSet<string>(), SwitchedOn, Off.GetValueOrDefault);

    internal void Apply() => Menu.BeginCommit().Should().BeTrue();

    internal EditableModInfo Row(string modId) => Menu.GetEditableState().Single(row => row.ModId == modId);

    internal IEnumerable<(string ModId, ModChange Change)> Changes()
        => Menu.GetEditableState().Where(row => row.Change != ModChange.None).Select(row => (row.ModId, row.Change));

    internal StartChoice Resolve() => StartChoice.Resolve(Discover(), [Root], SwitchedOn, Off.GetValueOrDefault);

    public ModDiscovery Discover() => DiskFailure is { } failure
        ? throw failure
        : ModDiscovery.Of(_disk.Values.Concat(_disk.Values.Where(manifest => manifest.Id == ThereTwice))
            .Select((manifest, folder) => new DiscoveredModInfo($"{folder}", manifest)).ToList());
}
