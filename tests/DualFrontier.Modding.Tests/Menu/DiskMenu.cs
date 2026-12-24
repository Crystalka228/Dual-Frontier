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
/// can be broken: then its manifest is as good as before, and its start throws.
/// </summary>
internal sealed class DiskMenu : IDisposable
{
    private readonly TemporaryMods _mods = new();

    internal DiskMenu(params string[] rootMods)
        => Controller = new ModMenuController(Engine.Pipeline, new DefaultModDiscoverer(_mods.Root), hold: null, rootMods);

    internal ApplyHarness Engine { get; } = new();
    internal ModMenuController Controller { get; }

    internal string PathOf(string modId) => Path.Combine(_mods.Root, modId);

    /// <summary>Writes the folder of a mod, or only its manifest when the assembly is there.</summary>
    internal void Put(ModManifest manifest)
    {
        string path = Directory.CreateDirectory(PathOf(manifest.Id)).FullName;
        if (!File.Exists(Path.Combine(path, manifest.Id + ".dll")))
            PutCode(manifest.Id, manifest.Kind, isBroken: false);

        File.WriteAllText(Path.Combine(path, TestManifest.FileName), JsonSerializer.Serialize(new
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
    }

    /// <summary>Writes the assembly of a mod whose folder is there, over the one that lies in it.</summary>
    internal void PutCode(string modId, ModKind kind, bool isBroken)
    {
        var assembly = new WrittenAssembly(modId);
        if (kind == ModKind.Regular)
            assembly.WithEntryPoint(modId + ".Entry", throwsInInitialize: isBroken);
        assembly.SaveTo(PathOf(modId));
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
}
