using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// A mod menu over a real pipeline and real folders. Each mod is an assembly of its own that does nothing, so
/// only the manifests decide what can be loaded, and a mod can be loaded as often as a test likes. The code of a mod
/// can be broken: then its manifest is as good as before, and its start throws. The clock of the menu stands still but
/// for <see cref="Rounds"/>, and each file that is written has a later time than the one before.
/// </summary>
internal sealed class DiskMenu : IDisposable
{
    private readonly TemporaryMods _mods = new();
    private readonly DiskVersionsTests.ManualClock _clock = new();
    private readonly CountingDiscoverer _discoverer;
    private DateTime _written = DateTime.UtcNow;

    internal DiskMenu(params string[] rootMods)
    {
        _discoverer = new CountingDiscoverer(new DefaultModDiscoverer(_mods.Root));
        Controller = new ModMenuController(Engine.Pipeline, _discoverer, hold: null, rootMods, _clock);
    }

    internal ApplyHarness Engine { get; } = new();
    internal ModMenuController Controller { get; }

    /// <summary>How often the menu has read the mods folder.</summary>
    internal int Reads => _discoverer.Reads;

    internal string PathOf(string modId) => Path.Combine(_mods.Root, modId);

    /// <summary>Writes the folder of a mod, or only its manifest when the assembly is there.</summary>
    internal void Put(ModManifest manifest)
    {
        string path = Directory.CreateDirectory(PathOf(manifest.Id)).FullName;
        if (!File.Exists(Path.Combine(path, manifest.Id + ".dll")))
            PutCode(manifest.Id, manifest.Kind, isBroken: false);

        string file = Path.Combine(path, TestManifest.FileName);
        File.WriteAllText(file, JsonSerializer.Serialize(new
        {
            manifestVersion = "3",
            id = manifest.Id,
            name = manifest.Name,
            version = manifest.Version,
            kind = manifest.Kind == ModKind.Shared ? "shared" : "regular",
            hotReload = manifest.HotReload,
            apiVersion = manifest.ApiVersion?.ToString(),
            replaces = manifest.Replaces,
            capabilities = new { required = manifest.Capabilities.Required, provided = manifest.Capabilities.Provided },
            dependencies = manifest.Dependencies.Select(needed => new
            {
                id = needed.ModId, version = needed.Version?.ToString(), optional = needed.IsOptional,
            }),
        }));
        Date(file);
    }

    /// <summary>Writes the assembly of a mod whose folder is there, over the one that lies in it.</summary>
    internal void PutCode(string modId, ModKind kind, bool isBroken)
    {
        var assembly = new WrittenAssembly(modId);
        if (kind == ModKind.Regular)
            assembly.WithEntryPoint(modId + ".Entry", throwsInInitialize: isBroken);
        assembly.SaveTo(PathOf(modId));
        Date(Path.Combine(PathOf(modId), modId + ".dll"));
    }

    /// <summary>Lets the open menu look at the files of every loaded mod this many times, a second apart.</summary>
    internal void Rounds(int rounds)
    {
        for (int round = 0; round < rounds; round++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            int loaded = Engine.Pipeline.GetActiveMods().Count + Engine.Pipeline.GetSharedMods().Count;
            for (int frame = 0; frame <= loaded; frame++)
                Controller.Update();
        }
    }

    internal void Delete(string modId) => Directory.Delete(PathOf(modId), recursive: true);

    /// <summary>Puts mods on the disk and makes them active, as the start of the game does.</summary>
    internal void Start(params ModManifest[] manifests)
    {
        foreach (ModManifest manifest in manifests)
            Put(manifest);
        PipelineResult result = Engine.Apply(manifests.Select(manifest => PathOf(manifest.Id)).ToArray());
        if (!result.Success)
            throw new InvalidOperationException(ApplyHarness.Describe(result));
    }

    internal EditableModInfo Row(string modId) => Controller.GetEditableState().Single(row => row.ModId == modId);

    internal IReadOnlyList<string> Pending()
        => Controller.GetEditableState().Where(row => row.IsPendingActive).Select(row => row.ModId).ToList();

    internal void Fault(string modId) => Engine.Faults.ReportFault(Faults.Report(modId, "deliberate fault"));

    public void Dispose()
    {
        Engine.Dispose();
        _mods.Dispose();
    }

    private void Date(string file) => File.SetLastWriteTimeUtc(file, _written = _written.AddSeconds(1));

    private sealed class CountingDiscoverer(IModDiscoverer inner) : IModDiscoverer
    {
        public int Reads { get; private set; }

        public ModDiscovery Discover()
        {
            Reads++;
            return inner.Discover();
        }
    }
}
