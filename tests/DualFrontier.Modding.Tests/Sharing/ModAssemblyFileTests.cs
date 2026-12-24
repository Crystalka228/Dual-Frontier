using System;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Modding.Tests.Pipeline;
using DualFrontier.Tests.Shared;
using Xunit;

namespace DualFrontier.Modding.Tests.Sharing;

/// <summary>
/// The assemblies of mods come from memory (MOD_OS_ARCHITECTURE section 1.3, what the load context of a mod does).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ModAssemblyFileTests : IDisposable
{
    private const string Mod = "tests.file.mod";
    private const string Vendor = Mod + ".vendor";
    private static readonly string Own = typeof(ModAssemblyFileTests).Assembly.Location;

    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    /// <summary>The assembly of these tests has symbols beside it, as that of an author has.</summary>
    [Theory]
    [InlineData("its own", true)]
    [InlineData("none", false)]
    [InlineData("of another build", false)]
    [InlineData("damaged", false)]
    public void WithItsSymbolsBesideIt_AStackTraceHasTheLines(string symbols, bool hasLines)
    {
        string copy = _directory.File("copy.dll"), beside = _directory.File("copy.pdb");
        File.Copy(Own, copy);
        if (symbols == "its own")
            File.Copy(Path.ChangeExtension(Own, ".pdb"), beside);
        else if (symbols == "of another build")
            File.WriteAllBytes(beside, WithAnotherId(File.ReadAllBytes(Path.ChangeExtension(Own, ".pdb"))));
        else if (symbols == "damaged")
            File.WriteAllText(beside, "no symbols");

        // A context that is not collectible, because this large assembly need not be taken apart.
        Assembly loaded = ModAssemblyFile.Read(copy).LoadInto(new SharedModLoadContext());
        Action thrower = loaded.GetType(typeof(Thrower).FullName!)!.GetMethod(nameof(Thrower.Throw))!.CreateDelegate<Action>();

        string trace = thrower.Should().Throw<InvalidOperationException>().Which.StackTrace!;
        trace.Split('\n')[0].Contains("ModAssemblyFileTests.cs:line").Should().Be(hasLines, trace);
        ChangedModFiles.NothingIsHeld(_directory.Path);
    }

    /// <summary>
    /// A mod has no private assemblies (MOD_OS_ARCHITECTURE section 1.3): the one beside it is not looked for, so it
    /// is refused like one that is nowhere, and its file is not touched.
    /// </summary>
    [Fact]
    public void AnAssemblyBesideTheMod_IsNotLoaded_AndTheReasonNamesIt()
    {
        using var mods = new DiskMenu();
        string folder = Directory.CreateDirectory(mods.PathOf(Mod)).FullName;
        new WrittenAssembly(Vendor).WithInterface(Vendor + ".IHelp", out Type help).SaveTo(folder);
        new WrittenAssembly(Mod).WithEntryPoint(Mod + ".Entry").WithReadableComponent(Mod + ".Built", help).SaveTo(folder);
        mods.Put(MenuHarness.Manifest(Mod));

        PipelineResult result = mods.Engine.Apply(folder);

        result.Errors.Should().ContainSingle().Which.Message.Should().Contain($"'{Mod}.Built'").And.Contain(Vendor);
        ChangedModFiles.NothingIsHeld(folder);
    }

    /// <summary>
    /// The context of the shared mods keeps what it has once loaded, also when the mod was refused then. A second
    /// version beside the first would give two types of one name.
    /// </summary>
    [Fact]
    public void ASharedModThatWasRefused_AndIsMended_SaysThatItTakesARestart()
    {
        using var mods = new DiskMenu();
        string folder = Directory.CreateDirectory(mods.PathOf(Mod)).FullName;
        new WrittenAssembly(Mod)
            .WithReadableComponent(Mod + ".Broken", WrittenAssembly.InterfaceOfAnAbsentAssembly(Vendor)).SaveTo(folder);
        mods.Put(MenuHarness.Manifest(Mod, kind: ModKind.Shared));
        mods.Engine.Apply(folder).Success.Should().BeFalse();
        File.Delete(Path.Combine(folder, Mod + ".dll"));
        new WrittenAssembly(Mod).WithReadableComponent(Mod + ".Whole").SaveTo(folder);

        PipelineResult result = mods.Engine.Apply(folder);

        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("until the game is restarted");
    }

    /// <summary>What a mod that asks for its own place gets. MODDING section 11 says so to authors.</summary>
    [Fact]
    public void TheAssemblyOfAMod_KnowsNoPlace_AndTheLoaderDoes()
    {
        using var mods = new DiskMenu();
        mods.Put(MenuHarness.Manifest(Mod, kind: ModKind.Shared));
        mods.Engine.Apply(mods.PathOf(Mod)).Success.Should().BeTrue();

        LoadedSharedMod loaded = mods.Engine.Loader.TryGetLoadedShared(Mod)!;

        loaded.Assembly.Location.Should().BeEmpty();
        loaded.AssemblyPath.Should().Be(Path.Combine(mods.PathOf(Mod), Mod + ".dll"));
    }

    private static byte[] WithAnotherId(byte[] symbols)
    {
        using MetadataReaderProvider provider = MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(symbols));
        symbols[provider.GetMetadataReader().DebugMetadataHeader!.IdStartOffset] ^= 0xFF;
        return symbols;
    }

    /// <summary>Is called in a copy of this assembly.</summary>
    public static class Thrower
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Throw() => throw new InvalidOperationException("deliberate failure");
    }
}
