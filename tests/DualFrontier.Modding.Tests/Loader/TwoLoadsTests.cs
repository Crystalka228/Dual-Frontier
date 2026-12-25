using System;
using System.IO;
using System.Security.Cryptography;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Loader;

/// <summary>
/// The loader holds a new version of a mod beside the loaded one until it is put in its place, and tells the two
/// apart by a number.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class TwoLoadsTests : IDisposable
{
    private const string Mod = "tests.loads.mod";
    private const string Shared = "tests.loads.shared";

    private readonly DiskMenu _mods = new();
    private readonly ModLoader _loader = new();

    public void Dispose() => _mods.Dispose();

    [Fact]
    public void ASecondLoadBeside_IsHeldApart_AndPromoted()
    {
        LoadedMod earlier = LoadFromDisk(Mod);

        LoadedMod later = LoadFromDisk(Mod, besideTheLoaded: true);

        _loader.TryGetLoaded(Mod).Should().BeSameAs(earlier);
        _loader.TryGetCandidate(Mod).Should().BeSameAs(later);
        later.Context.Should().NotBeSameAs(earlier.Context);
        later.Instance.GetType().Should().NotBe(earlier.Instance.GetType(), "each load has the types of its own context");

        _loader.Promote(Mod);

        _loader.TryGetLoaded(Mod).Should().BeSameAs(later);
        _loader.TryGetCandidate(Mod).Should().BeNull();
        _loader.GetLoaded().Should().Equal(Mod);
    }

    [Fact]
    public void WithoutTheWord_ALoadedIdIsRefused_AndWithIt_AFreeOneIsLoadedAsEver()
    {
        LoadedMod first = LoadFromDisk(Mod, besideTheLoaded: true);

        _loader.TryGetLoaded(Mod).Should().BeSameAs(first);
        _loader.TryGetCandidate(Mod).Should().BeNull();
        Action again = () => LoadFromDisk(Mod);
        again.Should().Throw<InvalidOperationException>().WithMessage($"*'{Mod}' is already loaded*");
    }

    [Fact]
    public void ASecondCandidate_IsRefused()
    {
        LoadFromDisk(Mod);
        LoadedMod candidate = LoadFromDisk(Mod, besideTheLoaded: true);

        Action another = () => LoadFromDisk(Mod, besideTheLoaded: true);
        Action inMemory = () => _loader.RegisterCandidate(InMemory(Mod));

        another.Should().Throw<InvalidOperationException>().WithMessage($"*'{Mod}' has a candidate already*");
        inMemory.Should().Throw<InvalidOperationException>().WithMessage($"*'{Mod}' has a candidate already*");
        _loader.TryGetCandidate(Mod).Should().BeSameAs(candidate);
    }

    [Fact]
    public void PromotingWithNoCandidate_IsAnError_AndTheLoadedOneStays()
    {
        LoadedMod loaded = LoadFromDisk(Mod);

        Action promote = () => _loader.Promote(Mod);

        promote.Should().Throw<InvalidOperationException>().WithMessage($"*'{Mod}' has no candidate*");
        _loader.TryGetLoaded(Mod).Should().BeSameAs(loaded);
    }

    [Fact]
    public void EachLoadHasItsNumber_AndItsStamp()
    {
        LoadedMod first = LoadFromDisk(Mod);
        LoadedMod second = LoadFromDisk(Mod, besideTheLoaded: true);
        LoadedMod inMemory = InMemory("tests.loads.memory");
        _loader.RegisterLoaded(inMemory);
        _loader.UnloadMod(Mod);
        LoadedMod last = LoadFromDisk(Mod);

        (first.Load, second.Load, inMemory.Load, last.Load).Should().Be((1, 2, 3, 4));
        string assembly = Path.Combine(_mods.PathOf(Mod), Mod + ".dll");
        string manifest = Path.Combine(_mods.PathOf(Mod), "mod.manifest.json");
        last.Files.Should().Be(new ModFileStamp(assembly, HashOf(assembly), manifest, HashOf(manifest)));
        inMemory.Files.Should().BeNull();
    }

    /// <summary>
    /// Whoever looks for a new version compares the stamp with what lies on the disk by then. A build can write while
    /// the mod is loaded, so both files are others here as soon as they are read. A stamp of the later ones would
    /// hide the new version for good.
    /// </summary>
    [Fact]
    public void TheStamp_IsOfWhatWasLoaded_AndNotOfWhatLiesThereNow()
    {
        _mods.Put(MenuHarness.Manifest(Mod));
        string manifest = Path.Combine(_mods.PathOf(Mod), "mod.manifest.json");
        string assembly = Path.Combine(_mods.PathOf(Mod), Mod + ".dll");
        (string Manifest, string Assembly) before = (HashOf(manifest), HashOf(assembly));
        _loader.ReadAssembly = path =>
        {
            ModAssemblyFile read = ModAssemblyFile.Read(path);
            File.AppendAllText(manifest, "\n");
            File.AppendAllText(assembly, "a later build");
            return read;
        };

        ModFileStamp stamp = LoadFromDisk(Mod, put: false).Files!;

        (stamp.ManifestHash, stamp.AssemblyHash).Should().Be(before);
        before.Manifest.Should().NotBe(HashOf(manifest));
        before.Assembly.Should().NotBe(HashOf(assembly));
    }

    /// <summary>An editor may write the mark of the encoding, and the mod loads all the same.</summary>
    [Fact]
    public void AManifestWithAnEncodingMark_IsRead()
    {
        _mods.Put(MenuHarness.Manifest(Mod));
        string manifest = Path.Combine(_mods.PathOf(Mod), "mod.manifest.json");
        File.WriteAllBytes(manifest, [0xEF, 0xBB, 0xBF, .. File.ReadAllBytes(manifest)]);

        LoadedMod loaded = LoadFromDisk(Mod, put: false);

        loaded.ModId.Should().Be(Mod);
        loaded.Files!.ManifestHash.Should().Be(HashOf(manifest));
    }

    [Fact]
    public void ASharedMod_HasItsStampToo()
    {
        _mods.Put(MenuHarness.Manifest(Shared, kind: ModKind.Shared));

        LoadedSharedMod loaded = _loader.LoadSharedMod(_mods.PathOf(Shared), new SharedModLoadContext());

        string manifest = Path.Combine(_mods.PathOf(Shared), "mod.manifest.json");
        loaded.Files.Should().Be(new ModFileStamp(
            loaded.AssemblyPath, HashOf(loaded.AssemblyPath), manifest, HashOf(manifest)));
    }

    [Fact]
    public void UnloadingTheOldObject_LeavesThePromotedOne()
    {
        int earlierUnloads = 0, laterUnloads = 0;
        LoadedMod earlier = InMemory(Mod, () => earlierUnloads++);
        LoadedMod later = InMemory(Mod, () => laterUnloads++);
        _loader.RegisterLoaded(earlier);
        _loader.RegisterCandidate(later);
        _loader.Promote(Mod);

        _loader.Unload(earlier);

        (earlierUnloads, laterUnloads).Should().Be((1, 0));
        _loader.TryGetLoaded(Mod).Should().BeSameAs(later);

        _loader.UnloadMod(Mod);
        _loader.UnloadMod(Mod);

        (earlierUnloads, laterUnloads).Should().Be((1, 1));
        _loader.TryGetLoaded(Mod).Should().BeNull();
    }

    /// <summary>A refused exchange takes the candidate out and nothing else.</summary>
    [Fact]
    public void UnloadingACandidate_LeavesTheLoadedOne()
    {
        LoadedMod loaded = InMemory(Mod), candidate = InMemory(Mod, () => throw new InvalidOperationException("deliberate"));
        _loader.RegisterLoaded(loaded);
        _loader.RegisterCandidate(candidate);

        _loader.Unload(candidate);

        _loader.TryGetCandidate(Mod).Should().BeNull();
        _loader.TryGetLoaded(Mod).Should().BeSameAs(loaded);
    }

    [Fact]
    public void ACandidateBuiltInMemory_CanBeRegistered()
    {
        _loader.RegisterLoaded(InMemory(Mod));
        LoadedMod candidate = InMemory(Mod);

        _loader.RegisterCandidate(candidate);

        _loader.TryGetCandidate(Mod).Should().BeSameAs(candidate);
        candidate.Load.Should().Be(2);
        Action ofNothing = () => _loader.RegisterCandidate(InMemory("tests.loads.nobody"));
        ofNothing.Should().Throw<InvalidOperationException>().WithMessage("*is not loaded*");
    }

    /// <summary>A fault that the host reports by id is one of the version that is loaded.</summary>
    [Fact]
    public void AFaultReportedById_CarriesTheLoadOfTheLoadedMod()
    {
        _loader.RegisterLoaded(InMemory("tests.loads.first"));
        _loader.RegisterLoaded(InMemory(Mod));
        var faults = new ModFaultHandler();
        _loader.SetFaultHandler(faults);

        _loader.HandleModFault(Mod, new ModIsolationException("deliberate fault"));

        faults.GetFault(Mod)!.First.ModLoad.Should().Be(2).And.Be(_loader.TryGetLoaded(Mod)!.Load);
    }

    private LoadedMod LoadFromDisk(string id, bool besideTheLoaded = false, bool put = true)
    {
        if (put)
            _mods.Put(MenuHarness.Manifest(id));
        return _loader.LoadRegularMod(_mods.PathOf(id), sharedAlc: null, besideTheLoaded: besideTheLoaded);
    }

    private static LoadedMod InMemory(string id, Action? unload = null)
        => new(
            id, new ModManifest { Id = id, Name = id, Version = "1.0.0" }, new QuietMod(unload),
            new ModLoadContext(id), Array.Empty<Type>());

    private static string HashOf(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));

    private sealed class QuietMod(Action? unload) : IMod
    {
        public void Initialize(IModApi api) { }

        public void Unload() => unload?.Invoke();
    }
}
