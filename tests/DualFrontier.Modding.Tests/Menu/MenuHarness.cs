using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// A mod menu over a real pipeline, and a disk that the test fills. A mod on the disk is one of memory: it loads
/// once for each time the test puts its code there.
/// </summary>
internal sealed class MenuHarness : IDisposable
{
    private readonly Dictionary<string, ModManifest> _disk = new(StringComparer.Ordinal);
    private readonly List<ModDiscoveryProblem> _unreadable = new();

    internal MenuHarness(params string[] rootMods)
        : this(hold: null, rootMods)
    {
    }

    /// <param name="hold">Stands for the simulation; null when there is none to wait for.</param>
    /// <param name="rootMods">The mods the distribution names.</param>
    internal MenuHarness(ISimulationHold? hold, params string[] rootMods)
        => Controller = new ModMenuController(Engine.Pipeline, new Disk(this), hold, rootMods);

    internal ApplyHarness Engine { get; } = new();
    internal ModMenuController Controller { get; }

    /// <summary>What the disk answers with instead of its mods; null while it can be read.</summary>
    internal Exception? DiskFailure { get; set; }

    /// <summary>A real folder of mods to look into, in place of the disk of the test; null for none.</summary>
    internal string? Folder { get; set; }

    internal static ModManifest Manifest(
        string id, bool hotReload = true, string version = "1.0.0", ModKind kind = ModKind.Regular, params ModDependency[] needs)
        => new() { Id = id, Name = id, Version = version, HotReload = hotReload, Kind = kind, Dependencies = needs };

    /// <summary>Puts a mod on the disk, with code that can be loaded once.</summary>
    internal void Put(ModManifest manifest, Action<IModApi>? initialize = null)
    {
        PutManifest(manifest);
        PutCode(manifest, initialize);
    }

    internal void PutManifest(ModManifest manifest) => _disk[manifest.Id] = manifest;

    /// <summary>Puts a folder on the disk whose manifest cannot be read.</summary>
    internal void PutUnreadable(string path, string reason)
        => _unreadable.Add(ModDiscoveryProblem.OfUnreadableManifest(path, reason));

    /// <summary>The same for an id that several folders have.</summary>
    internal void PutRepeated(string id, params string[] paths)
        => _unreadable.Add(ModDiscoveryProblem.OfRepeatedId(id, paths));

    internal void PutCode(ModManifest manifest, Action<IModApi>? initialize = null)
        => Engine.Add(manifest.Id, initialize ?? (_ => { }), manifest: manifest);

    /// <summary>
    /// Puts another version of a running mod on the disk, with code that can be loaded once. The manifest is the one
    /// the next session finds.
    /// </summary>
    internal void PutVersion(ModManifest manifest, Action<IModApi>? initialize = null)
    {
        PutManifest(manifest);
        Engine.AddVersion(manifest.Id, initialize ?? (_ => { }), manifest: manifest);
    }

    /// <summary>Puts mods on the disk and makes them active, as the start of the game does.</summary>
    internal void Start(params ModManifest[] manifests)
    {
        foreach (ModManifest manifest in manifests)
            Put(manifest);
        PipelineResult result = Engine.Apply(manifests.Select(manifest => manifest.Id).ToArray());
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    internal EditableModInfo Row(string modId)
        => Controller.GetEditableState().Should().ContainSingle(row => row.ModId == modId).Subject;

    internal void Fault(string modId)
        => Engine.Faults.ReportFault(Pipeline.Faults.Report(modId, "deliberate fault"));

    public void Dispose() => Engine.Dispose();

    private sealed class Disk(MenuHarness menu) : IModDiscoverer
    {
        public ModDiscovery Discover()
        {
            if (menu.DiskFailure is { } failure)
                throw failure;
            return menu.Folder is { } folder
                ? new DefaultModDiscoverer(folder).Discover()
                : ModDiscovery.Of(
                    menu._disk.Select(mod => new DiscoveredModInfo(mod.Key, mod.Value)).ToList(), menu._unreadable);
        }
    }
}
