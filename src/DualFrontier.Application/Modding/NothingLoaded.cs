using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The answer where no scene runs: nothing is loaded, every mod would run with the manifest on the disk, and the
/// manifests are judged as a start judges them. The ledger is empty, because at a start it holds no token of the kernel
/// either, and a token of a mod counts by its manifest.
/// </summary>
internal sealed class NothingLoaded : ILoadedMods
{
    private readonly KernelCapabilityRegistry _emptyLedger = new();

    public IReadOnlyList<ActiveModInfo> GetActiveMods() => Array.Empty<ActiveModInfo>();

    public IReadOnlyList<ActiveModInfo> GetSharedMods() => Array.Empty<ActiveModInfo>();

    public IReadOnlyList<string> GetModsAtFault() => Array.Empty<string>();

    public ModFault? GetLastFault(string modId) => null;

    public ModManifest? ManifestAtLoad(DiscoveredModInfo mod) => mod.Manifest;

    public IReadOnlyList<ValidationError> JudgeManifests(
        IReadOnlyDictionary<string, ModManifest> arriving, IReadOnlyDictionary<string, ModManifest> staying)
        => ManifestRules.Judge(arriving, staying, _emptyLedger);

    public IReadOnlyList<string> InOrderOfLeaving(IReadOnlyCollection<string> modIds) => Array.Empty<string>();
}
