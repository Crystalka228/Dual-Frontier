using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using DualFrontier.Tests.Shared;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// What a player or an author does to the files of his mods while the game runs, played in a process of its own: a
/// runtime that still reads such a file ends the process, and no test could catch that. The entry point of this assembly
/// calls it for <see cref="ChangedModFilesTests"/>.
/// </summary>
internal static class ChangedModFiles
{
    internal const string Command = "changed-mod-files";
    internal const string WentWell = "all of it went well";

    internal const string WhileItRuns = "while-it-runs";
    internal const string AfterARefusedLoad = "after-a-refused-load";
    internal const string BetweenOffAndOn = "between-off-and-on";
    internal const string OfASharedMod = "of-a-shared-mod";
    internal const string TenTimes = "ten-times";
    internal const string CutOff = "cut-off";

    internal const string Overwritten = "overwritten";
    internal const string Moved = "moved";

    internal const string EndIsMissing = "end-is-missing";
    internal const string EndIsEmpty = "end-is-empty";

    private const string Mod = "tests.changed.mod";
    private const string Library = "tests.changed.library";

    internal static int Run(string when, string how)
    {
        using (var mods = new DiskMenu())
        {
            switch (when)
            {
                case WhileItRuns:
                    ChangeItWhileItRuns(mods, how);
                    break;
                case AfterARefusedLoad:
                    MendItAfterARefusedLoad(mods, how);
                    break;
                case BetweenOffAndOn:
                    ChangeItBetweenOffAndOn(mods, how);
                    break;
                case OfASharedMod:
                    ChangeALibrary(mods, how);
                    break;
                case TenTimes:
                    ChangeItTenTimes(mods, how);
                    break;
                case CutOff:
                    LoadWhatIsCutOff(mods, how);
                    break;
                default:
                    return 3;
            }

            // The runtime looks at a file again when it takes a load context apart, and that is the work of finalizers.
            CollectAll();
            NothingIsHeld(Path.GetDirectoryName(mods.PathOf(Mod))!);
        }
        Console.Out.WriteLine(WentWell);
        return 0;
    }

    private static void ChangeItWhileItRuns(DiskMenu mods, string how)
    {
        Install(mods, version: 1);
        SwitchOn(mods);

        Replace(mods, Mod, version: 2, how);
        RunningVersion(mods).Should().Be(1, "it goes on as it was loaded");
        SwitchOff(mods);
        SwitchOn(mods);
        RunningVersion(mods).Should().Be(2);

        Replace(mods, Mod, version: 3, how);
        mods.Controller.BeginEditing();
        mods.Controller.Reload(Mod).Should().Be(ToggleResult.Toggled);
        Commit(mods).Success.Should().BeTrue();
        RunningVersion(mods).Should().Be(3);
    }

    private static void MendItAfterARefusedLoad(DiskMenu mods, string how)
    {
        Directory.CreateDirectory(mods.PathOf(Mod));
        new WrittenAssembly(Mod).SaveTo(mods.PathOf(Mod));
        mods.Put(MenuHarness.Manifest(Mod));
        mods.Controller.BeginEditing();
        mods.Controller.Toggle(Mod);
        mods.Controller.Commit().Success.Should().BeFalse("nothing in it can be started");

        Replace(mods, Mod, version: 2, how);
        Commit(mods).Success.Should().BeTrue("the choice of the player has stayed");

        RunningVersion(mods).Should().Be(2);
    }

    private static void ChangeItBetweenOffAndOn(DiskMenu mods, string how)
    {
        Install(mods, version: 1);
        SwitchOn(mods);
        SwitchOff(mods);

        Replace(mods, Mod, version: 2, how);
        SwitchOn(mods);

        RunningVersion(mods).Should().Be(2);
    }

    // Nothing takes a shared mod out before the game ends, so the old version goes on, for a mod that comes later too.
    private static void ChangeALibrary(DiskMenu mods, string how)
    {
        Write(Library, version: 1).SaveTo(Directory.CreateDirectory(mods.PathOf(Library)).FullName);
        mods.Put(MenuHarness.Manifest(Library, kind: ModKind.Shared));
        Install(mods, version: 1, ModDependency.Required(Library));
        SwitchOn(mods);
        LoadedSharedMod before = mods.Engine.Loader.TryGetLoadedShared(Library)!;

        Replace(mods, Library, version: 2, how);
        CollectAll();
        SwitchOff(mods);
        SwitchOn(mods);

        mods.Engine.Loader.TryGetLoadedShared(Library).Should().BeSameAs(before);
        before.Assembly.GetTypes().Should().ContainSingle(type => type.Name == "V1");
        before.Context.Assemblies.Should().ContainSingle();
    }

    private static void ChangeItTenTimes(DiskMenu mods, string how)
    {
        Install(mods, version: 1);
        SwitchOn(mods);
        for (int version = 2; version <= 11; version++)
        {
            Replace(mods, Mod, version, how);

            // The unload waits until the collector has the old context, and would warn otherwise.
            SwitchOff(mods);
            SwitchOn(mods);
            RunningVersion(mods).Should().Be(version);
        }
        CollectAll();
        System.Runtime.Loader.AssemblyLoadContext.All.OfType<ModLoadContext>().Should().ContainSingle("the others are gone");
    }

    // Such a file is there for a moment while a copy is under way, and the menu can ask for it then.
    private static void LoadWhatIsCutOff(DiskMenu mods, string how)
    {
        Install(mods, version: 1);
        string file = FileOf(mods, Mod);
        byte[] whole = File.ReadAllBytes(file);
        for (int length = 0; length < whole.Length; length += 64)
        {
            byte[] part = how == EndIsEmpty ? new byte[whole.Length] : new byte[length];
            whole.AsSpan(0, length).CopyTo(part);
            if (part.AsSpan().SequenceEqual(whole))
                break;
            File.WriteAllBytes(file, part);
            mods.Engine.Apply(mods.PathOf(Mod)).Success.Should().BeFalse($"it has {length} of {whole.Length} bytes");
        }
        File.WriteAllBytes(file, whole);
        SwitchOn(mods);
    }

    /// <summary>On Linux the process can be asked for all its files.</summary>
    internal static void NothingIsHeld(string directory)
    {
        if (!File.Exists("/proc/self/maps"))
            return;
        File.ReadLines("/proc/self/maps").Where(line => line.Contains(directory)).Should().BeEmpty("no file of a mod is mapped");
        Directory.GetFiles("/proc/self/fd").Select(open => new FileInfo(open).LinkTarget)
            .Where(target => target?.Contains(directory) == true).Should().BeEmpty("no file of a mod is open");
    }

    private static void Install(DiskMenu mods, int version, params ModDependency[] needs)
    {
        Write(Mod, version).SaveTo(Directory.CreateDirectory(mods.PathOf(Mod)).FullName);
        mods.Put(MenuHarness.Manifest(Mod, needs: needs));
    }

    // Each version has a class of its own name, and more of them than the last one, so that the files differ in length.
    private static WrittenAssembly Write(string modId, int version)
    {
        var assembly = new WrittenAssembly(modId);
        if (modId == Mod)
            assembly.WithEntryPoint($"{modId}.V{version}");
        else
            assembly.WithReadableComponent($"{modId}.V{version}");
        for (int i = 0; i < 40 * (version % 3); i++)
            assembly.WithInterface($"{modId}.More{i}", out _);
        return assembly;
    }

    private static void Replace(DiskMenu mods, string modId, int version, string how)
    {
        using var elsewhere = new TempDirectory();
        Write(modId, version).SaveTo(elsewhere.Path);
        string built = Path.Combine(elsewhere.Path, modId + ".dll");
        if (how == Moved)
            File.Move(built, FileOf(mods, modId), overwrite: true);
        else
            File.Copy(built, FileOf(mods, modId), overwrite: true);
    }

    private static string FileOf(DiskMenu mods, string modId) => Path.Combine(mods.PathOf(modId), modId + ".dll");

    private static int RunningVersion(DiskMenu mods)
        => int.Parse(mods.Engine.Loader.TryGetLoaded(Mod)!.Instance.GetType().Name[1..]);

    private static void SwitchOn(DiskMenu mods) => Switch(mods, isOn: true);

    private static void SwitchOff(DiskMenu mods) => Switch(mods, isOn: false);

    private static void Switch(DiskMenu mods, bool isOn)
    {
        if (!mods.Controller.IsEditing)
            mods.Controller.BeginEditing();
        mods.Controller.Toggle(Mod, withOthers: true).Should().Be(ToggleResult.Toggled);
        CommitResult result = Commit(mods);
        result.Success.Should().BeTrue(string.Join("; ", result.Errors));
        mods.Engine.ActiveIds().Contains(Mod).Should().Be(isOn);
    }

    private static CommitResult Commit(DiskMenu mods)
    {
        CommitResult result = mods.Controller.Commit();
        result.Warnings.Should().BeEmpty();
        return result;
    }

    private static void CollectAll()
    {
        for (int i = 0; i < 10; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
