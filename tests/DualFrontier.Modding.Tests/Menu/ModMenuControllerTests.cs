using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// The editing session of <see cref="ModMenuController"/>: what a toggle may change
/// (MOD_OS_ARCHITECTURE section 9.7, hot-reload-disabled mods), and that a commit which fails leaves the
/// simulation paused and the session open (section 9.2, hot reload through the menu).
/// </summary>
// The unload calls a native primitive that is one for the process and refuses concurrent callers, so
// the suites that unload mods run one after the other.
[Collection("GameLoopSerial")]
public sealed class ModMenuControllerTests
{
    [Fact]
    public void BeginEditing_OnIdleController_PausesPipelineAndSetsIsEditing()
    {
        using var h = new Harness();

        h.Controller.BeginEditing();

        h.Controller.IsEditing.Should().BeTrue();
        h.Pipeline.IsRunning.Should().BeFalse(
            "fresh pipeline starts paused; BeginEditing keeps it paused");
    }

    [Fact]
    public void BeginEditing_OnRunningPipeline_PausesPipeline()
    {
        using var h = new Harness();
        h.Pipeline.Resume();

        h.Controller.BeginEditing();

        h.Pipeline.IsRunning.Should().BeFalse(
            "BeginEditing must drop the run flag");
    }

    [Fact]
    public void BeginEditing_Twice_Idempotent()
    {
        using var h = new Harness();

        h.Controller.BeginEditing();
        h.Controller.BeginEditing();

        h.Controller.IsEditing.Should().BeTrue();
    }

    [Fact]
    public void Cancel_AfterBeginEditing_DiscardsPendingAndResumes()
    {
        using var h = new Harness();
        var b = TestMod.Build("tests.menu.b", hotReload: true);
        h.Discoverer.Mods.Add(new DiscoveredModInfo(b.Manifest.Id, b.Manifest));
        h.Loader.RegisterLoaded(b);

        h.Controller.BeginEditing();
        h.Controller.Toggle("tests.menu.b");
        h.Controller.Cancel();

        h.Controller.IsEditing.Should().BeFalse();
        h.Pipeline.IsRunning.Should().BeTrue();
        h.Controller.Toggle("tests.menu.b").Should().Be(ToggleResult.NoSession);
    }

    [Fact]
    public void Cancel_WithoutBeginEditing_NoOp()
    {
        using var h = new Harness();

        h.Controller.Cancel();

        h.Controller.IsEditing.Should().BeFalse();
        h.Pipeline.IsRunning.Should().BeFalse(
            "Cancel without an active session must not call Resume");
    }

    [Fact]
    public void Toggle_OnHotReloadFalseCurrentlyActiveMod_ReturnsRejected()
    {
        using var h = new Harness();
        var a = TestMod.Build("tests.menu.a", hotReload: false);
        h.RegisterAndApply(a);

        h.Controller.BeginEditing();
        ToggleResult result = h.Controller.Toggle("tests.menu.a");

        result.Should().Be(ToggleResult.RejectedHotReloadDisabled);
        IReadOnlyList<EditableModInfo> rows = h.Controller.GetEditableState();
        rows.Should().ContainSingle(r => r.ModId == "tests.menu.a")
            .Which.IsPendingActive.Should().BeTrue(
                "the pending set must not change on a rejected toggle");
    }

    [Fact]
    public void Toggle_OnHotReloadFalseNotActiveMod_AllowedSinceFirstLoadIsNotReload()
    {
        // A mod that is not active yet is loaded, not reloaded, so hotReload does not forbid it.
        using var h = new Harness();
        var b = TestMod.Build("tests.menu.b", hotReload: false);
        h.Discoverer.Mods.Add(new DiscoveredModInfo(b.Manifest.Id, b.Manifest));
        h.Loader.RegisterLoaded(b);

        h.Controller.BeginEditing();
        ToggleResult result = h.Controller.Toggle("tests.menu.b");

        result.Should().Be(ToggleResult.Toggled);
        IReadOnlyList<EditableModInfo> rows = h.Controller.GetEditableState();
        rows.Should().ContainSingle(r => r.ModId == "tests.menu.b")
            .Which.IsPendingActive.Should().BeTrue();
    }

    [Fact]
    public void Toggle_OnHotReloadTrueMod_TogglesPendingSet()
    {
        using var h = new Harness();
        var b = TestMod.Build("tests.menu.b", hotReload: true);
        h.Discoverer.Mods.Add(new DiscoveredModInfo(b.Manifest.Id, b.Manifest));
        h.Loader.RegisterLoaded(b);

        h.Controller.BeginEditing();

        h.Controller.Toggle("tests.menu.b").Should().Be(ToggleResult.Toggled);
        h.Controller.GetEditableState()
            .Should().ContainSingle(r => r.ModId == "tests.menu.b")
            .Which.IsPendingActive.Should().BeTrue();

        h.Controller.Toggle("tests.menu.b").Should().Be(ToggleResult.Toggled);
        h.Controller.GetEditableState()
            .Should().ContainSingle(r => r.ModId == "tests.menu.b")
            .Which.IsPendingActive.Should().BeFalse(
                "second toggle must revert to the starting state");
    }

    [Fact]
    public void Toggle_WithoutBeginEditing_ReturnsNoSession()
    {
        using var h = new Harness();

        h.Controller.Toggle("anything").Should().Be(ToggleResult.NoSession);
    }

    [Fact]
    public void Toggle_OnUnknownModId_ReturnsUnknownMod()
    {
        using var h = new Harness();

        h.Controller.BeginEditing();
        h.Controller.Toggle("tests.menu.nonexistent").Should().Be(ToggleResult.UnknownMod);
    }

    [Fact]
    public void CanToggle_ForHotReloadFalseCurrentlyActive_ReturnsFalse()
    {
        using var h = new Harness();
        var a = TestMod.Build("tests.menu.a", hotReload: false);
        h.RegisterAndApply(a);

        h.Controller.BeginEditing();

        h.Controller.CanToggle("tests.menu.a").Should().BeFalse();
    }

    [Fact]
    public void CanToggle_ForHotReloadFalseDiscoveredOnly_ReturnsTrue()
    {
        using var h = new Harness();
        var b = TestMod.Build("tests.menu.b", hotReload: false);
        h.Discoverer.Mods.Add(new DiscoveredModInfo(b.Manifest.Id, b.Manifest));
        h.Loader.RegisterLoaded(b);

        h.Controller.BeginEditing();

        h.Controller.CanToggle("tests.menu.b").Should().BeTrue();
    }

    [Fact]
    public void CanToggle_WithoutSession_ReturnsFalse()
    {
        // The first load is no reload, as for Toggle.
        using var h = new Harness();

        h.Controller.CanToggle("anything").Should().BeFalse();
    }

    [Fact]
    public void GetEditableState_ReturnsCombinedActiveAndDiscovered_WithFlags()
    {
        using var h = new Harness();
        var a = TestMod.Build("tests.menu.a", hotReload: true);
        var b = TestMod.Build("tests.menu.b", hotReload: true);
        h.RegisterAndApply(a);
        h.Discoverer.Mods.Add(new DiscoveredModInfo(b.Manifest.Id, b.Manifest));
        h.Loader.RegisterLoaded(b);

        h.Controller.BeginEditing();
        IReadOnlyList<EditableModInfo> rows = h.Controller.GetEditableState();

        rows.Should().HaveCount(2);
        EditableModInfo activeRow = rows.Should().ContainSingle(r => r.ModId == "tests.menu.a").Subject;
        activeRow.IsCurrentlyActive.Should().BeTrue();
        activeRow.IsPendingActive.Should().BeTrue();
        activeRow.CanToggle.Should().BeTrue();

        EditableModInfo discRow = rows.Should().ContainSingle(r => r.ModId == "tests.menu.b").Subject;
        discRow.IsCurrentlyActive.Should().BeFalse();
        discRow.IsPendingActive.Should().BeFalse();
        discRow.CanToggle.Should().BeTrue();
    }

    [Fact]
    public void GetEditableState_WithoutSession_Throws()
    {
        using var h = new Harness();

        Action act = () => h.Controller.GetEditableState();

        act.Should().ThrowExactly<InvalidOperationException>()
            .WithMessage("*BeginEditing*");
    }

    [Fact]
    public void Commit_NoChanges_NoOpSuccess_Resumes()
    {
        using var h = new Harness();

        h.Controller.BeginEditing();
        CommitResult result = h.Controller.Commit();

        result.Success.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.Warnings.Should().BeEmpty();
        result.NewlyActiveModIds.Should().BeEmpty();
        result.NewlyInactiveModIds.Should().BeEmpty();
        h.Pipeline.IsRunning.Should().BeTrue();
        h.Controller.IsEditing.Should().BeFalse();
    }

    [Fact]
    public void Commit_AddOnly_CallsApply_NoUnload_Resumes()
    {
        using var h = new Harness();
        var b = TestMod.Build("tests.menu.b", hotReload: true);
        h.Discoverer.Mods.Add(new DiscoveredModInfo(b.Manifest.Id, b.Manifest));
        h.Loader.RegisterLoaded(b);

        h.Controller.BeginEditing();
        h.Controller.Toggle("tests.menu.b");
        CommitResult result = h.Controller.Commit();

        result.Success.Should().BeTrue();
        result.NewlyActiveModIds.Should().Contain("tests.menu.b");
        result.NewlyInactiveModIds.Should().BeEmpty();
        h.Pipeline.IsRunning.Should().BeTrue();
    }

    [Fact]
    public void Commit_RemoveOnly_CallsUnloadMod_NoApply_Resumes()
    {
        using var h = new Harness();
        var a = TestMod.Build("tests.menu.a", hotReload: true);
        h.RegisterAndApply(a);

        h.Controller.BeginEditing();
        h.Controller.Toggle("tests.menu.a");
        CommitResult result = h.Controller.Commit();

        result.Success.Should().BeTrue();
        result.NewlyActiveModIds.Should().BeEmpty();
        result.NewlyInactiveModIds.Should().Contain("tests.menu.a");
        h.Pipeline.IsRunning.Should().BeTrue();
    }

    [Fact]
    public void Commit_AddAndRemove_BothCalled_WarningsAccumulated()
    {
        using var h = new Harness();
        var a = TestMod.Build("tests.menu.a", hotReload: true);
        var b = TestMod.Build("tests.menu.b", hotReload: true);
        h.RegisterAndApply(a);
        h.Discoverer.Mods.Add(new DiscoveredModInfo(b.Manifest.Id, b.Manifest));
        h.Loader.RegisterLoaded(b);

        h.Controller.BeginEditing();
        h.Controller.Toggle("tests.menu.a");
        h.Controller.Toggle("tests.menu.b");
        CommitResult result = h.Controller.Commit();

        result.Success.Should().BeTrue();
        result.NewlyActiveModIds.Should().Contain("tests.menu.b");
        result.NewlyInactiveModIds.Should().Contain("tests.menu.a");
        h.Pipeline.IsRunning.Should().BeTrue();
    }

    [Fact]
    public void Commit_ApplyValidationFailure_StaysPaused_SessionOpen_ReturnsErrors()
    {
        using var h = new Harness();
        var bad = TestMod.BuildThrowing("tests.menu.bad");
        h.Discoverer.Mods.Add(new DiscoveredModInfo(bad.Manifest.Id, bad.Manifest));
        h.Loader.RegisterLoaded(bad);

        h.Controller.BeginEditing();
        h.Controller.Toggle("tests.menu.bad");
        CommitResult result = h.Controller.Commit();

        result.Success.Should().BeFalse();
        result.Errors.Should().NotBeEmpty();
        result.Errors.Should().Contain(e =>
            e.Kind == ValidationErrorKind.MissingDependency);
        h.Pipeline.IsRunning.Should().BeFalse(
            "a failed Apply must leave the simulation paused");
        h.Controller.IsEditing.Should().BeTrue(
            "a failed commit must leave the editing session open");
    }

    [Fact]
    public void Commit_WithoutBeginEditing_Throws()
    {
        using var h = new Harness();

        Action act = () => h.Controller.Commit();

        act.Should().ThrowExactly<InvalidOperationException>()
            .WithMessage("*BeginEditing*");
    }

    [Fact]
    public void Commit_PostFailureRetry_AfterFixingPending_Succeeds()
    {
        using var h = new Harness();
        var bad = TestMod.BuildThrowing("tests.menu.bad");
        h.Discoverer.Mods.Add(new DiscoveredModInfo(bad.Manifest.Id, bad.Manifest));
        h.Loader.RegisterLoaded(bad);

        h.Controller.BeginEditing();
        h.Controller.Toggle("tests.menu.bad");
        CommitResult firstAttempt = h.Controller.Commit();
        firstAttempt.Success.Should().BeFalse(
            "test setup must produce a failing first commit");

        h.Controller.Toggle("tests.menu.bad");  // remove offending mod
        CommitResult retry = h.Controller.Commit();

        retry.Success.Should().BeTrue();
        h.Pipeline.IsRunning.Should().BeTrue();
        h.Controller.IsEditing.Should().BeFalse();
    }

    [Fact]
    public void WithTheMenuClosed_NothingIsLookedAt()
    {
        using var h = new Harness();
        var b = TestMod.Build("tests.menu.b", hotReload: true);
        h.Discoverer.Mods.Add(new DiscoveredModInfo(b.Manifest.Id, b.Manifest));
        h.Loader.RegisterLoaded(b);
        h.RegisterAndApply(TestMod.BuildFromFiles("tests.menu.a"));

        h.Frames(3);
        h.Files.Looked.Should().BeEmpty("no session was opened");

        h.Controller.BeginEditing();
        h.Frames(2);
        h.Files.Looked.Should().NotBeEmpty();
        h.Controller.Toggle("tests.menu.b");
        h.Controller.BeginCommit();
        h.Files.Looked.Clear();
        for (int step = 0; step < 100 && h.Controller.State == ModMenuState.Committing; step++)
        {
            h.Frames(1);
            if (h.Controller.State == ModMenuState.Committing)
                h.Files.Looked.Should().BeEmpty("a commit runs");
        }
        h.Controller.State.Should().Be(ModMenuState.Closed);
        h.Files.Looked.Clear();

        h.Frames(3);

        h.Files.Looked.Should().BeEmpty("the session is over");
    }

    [Fact]
    public void AMarkThatComes_MovesTheRevision()
    {
        using var h = new Harness();
        LoadedMod a = TestMod.BuildFromFiles("tests.menu.a");
        h.RegisterAndApply(a);
        h.Discoverer.Mods.Add(new DiscoveredModInfo(a.ModId, a.Manifest));
        h.Files.Put(a.Files!.AssemblyPath, "rebuilt", length: 2);

        h.Controller.BeginEditing();
        long opened = h.Controller.Revision;
        h.Frames(1);
        h.Controller.Revision.Should().Be(opened, "one look does not tell that the file stands still");
        h.Controller.GetEditableState()[0].NewVersionOnDisk.Should().BeFalse();

        h.Frames(1);

        h.Controller.Revision.Should().Be(opened + 1);
        h.Controller.GetEditableState()[0].NewVersionOnDisk.Should().BeTrue();
        h.Frames(3);
        h.Controller.Revision.Should().Be(opened + 1, "the mark has not moved");
    }

    /// <summary>Over real files, so that the look and the load of a shared mod are seen to hash alike.</summary>
    [Fact]
    public void ASharedMod_WithOtherBytesOnTheDisk_IsMarkedToo()
    {
        const string Library = "tests.menu.library";
        using var mods = new DiskMenu();
        mods.Start(
            MenuHarness.Manifest(Library, kind: ModKind.Shared),
            MenuHarness.Manifest("tests.menu.a", needs: ModDependency.Required(Library)));
        var clock = new DiskVersionsTests.ManualClock();
        var controller = new ModMenuController(
            mods.Engine.Pipeline, new DefaultModDiscoverer(Path.GetDirectoryName(mods.PathOf(Library))!), clock: clock);
        controller.BeginEditing();
        new WrittenAssembly(Library).WithInternalEvent(Library + ".Newer").SaveTo(mods.PathOf(Library));

        // Two mods are loaded, and each is looked at twice.
        for (int frame = 0; frame < 4; frame++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            controller.Update();
        }

        controller.GetEditableState().Should().ContainSingle(row => row.NewVersionOnDisk)
            .Which.ModId.Should().Be(Library);
    }

    [Fact]
    public void AModThatARefusedCommitUnloaded_KeepsNoMark()
    {
        using var h = new Harness();
        const string A = "tests.menu.a";
        PutInFromOtherFiles(h, A);
        var bad = TestMod.BuildThrowing("tests.menu.bad");
        h.Discoverer.Mods.Add(new DiscoveredModInfo(bad.Manifest.Id, bad.Manifest));
        h.Loader.RegisterLoaded(bad);
        h.Fault(A);
        h.Controller.BeginEditing();
        h.Frames(2);
        h.Controller.GetEditableState()[0].NewVersionOnDisk.Should().BeTrue("a mod at fault is loaded and watched");
        h.Controller.Toggle(bad.ModId);

        CommitResult refused = h.Controller.Commit();

        refused.Success.Should().BeFalse();
        refused.UnloadedAtFault.Should().Equal(A);
        refused.Warnings.Should().BeEmpty("nothing holds its memory");
        h.Controller.GetEditableState().Should().OnlyContain(row => !row.IsCurrentlyActive && !row.NewVersionOnDisk);
    }

    // In a frame of its own, so that the test holds no mod while the commit waits for its memory.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PutInFromOtherFiles(Harness h, string modId)
    {
        LoadedMod mod = TestMod.BuildFromFiles(modId);
        h.RegisterAndApply(mod);
        h.Discoverer.Mods.Add(new DiscoveredModInfo(modId, mod.Manifest));
        h.Files.Put(mod.Files!.AssemblyPath, "rebuilt", length: 2);
    }

    /// <summary>The folder can be away for a moment, and the player has not finished choosing.</summary>
    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void AFolderThatCannotBeReadAgain_LeavesTheSessionAsItIs(Type failure)
    {
        using var h = new Harness();
        PutInFromOtherFiles(h, "tests.menu.a");
        h.Controller.BeginEditing();
        h.Controller.Reload("tests.menu.a").Should().Be(ToggleResult.Toggled);
        h.Discoverer.Failure = (Exception)Activator.CreateInstance(failure, "the disk is gone")!;

        h.Frames(2);

        h.Controller.State.Should().Be(ModMenuState.Editing);
        EditableModInfo row = h.Controller.GetEditableState().Should().ContainSingle().Subject;
        row.NewVersionOnDisk.Should().BeTrue();
        row.Change.Should().Be(ModChange.Reload);
        h.Discoverer.Reads.Should().Be(2, "the mark has come, and that is when it tries");
    }

    /// <summary>A menu controller over a real pipeline and a list of mods that the test writes.</summary>
    private sealed class Harness : IDisposable
    {
        private readonly ApplyHarness _engine = new();

        private readonly DiskVersionsTests.ManualClock _clock = new();

        public Harness() => Controller = new ModMenuController(Pipeline, Discoverer, clock: _clock, files: Files);

        /// <summary>The disk that the controller looks at for newer versions.</summary>
        public DiskVersionsTests.FakeFiles Files { get; } = new();

        public ModLoader Loader => _engine.Loader;
        public ModIntegrationPipeline Pipeline => _engine.Pipeline;
        public FakeModDiscoverer Discoverer { get; } = new();
        public ModMenuController Controller { get; }

        public void Dispose() => _engine.Dispose();

        /// <summary>Lets the menu draw this many frames, a second apart.</summary>
        public void Frames(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                _clock.Advance(TimeSpan.FromSeconds(1));
                Controller.Update();
            }
        }

        public void Fault(string modId)
            => _engine.Faults.ReportFault(Faults.Report(modId, "deliberate fault"));

        public void RegisterAndApply(LoadedMod mod)
        {
            if (mod.Files is { } stamp)
            {
                Files.Put(stamp.AssemblyPath, stamp.AssemblyHash);
                Files.Put(stamp.ManifestPath, stamp.ManifestHash);
            }
            Loader.RegisterLoaded(mod);
            PipelineResult result = Pipeline.Apply(new[] { mod.ModId });
            result.Success.Should().BeTrue(
                $"setup mod '{mod.ModId}' must apply cleanly " +
                $"(errors: {ApplyHarness.Describe(result)})");
        }
    }

    private sealed class FakeModDiscoverer : IModDiscoverer
    {
        public List<DiscoveredModInfo> Mods { get; } = new();

        /// <summary>What the disk answers with instead of the mods; null while it can be read.</summary>
        public Exception? Failure { get; set; }

        public int Reads { get; private set; }

        public ModDiscovery Discover()
        {
            Reads++;
            return Failure is null ? ModDiscovery.Of(Mods) : throw Failure;
        }
    }

    private static class TestMod
    {
        public static LoadedMod Build(string id, bool hotReload)
        {
            var manifest = new ModManifest
            {
                Id = id,
                Name = id,
                Version = "1.0.0",
                Author = "Test",
                HotReload = hotReload,
            };
            var context = new ModLoadContext(id);
            return new LoadedMod(id, manifest, new EmptyMod(), context, Array.Empty<Type>());
        }

        /// <summary>A mod that says it was loaded from files, which the test keeps.</summary>
        public static LoadedMod BuildFromFiles(string id)
            => Build(id, hotReload: true) with { Files = DiskVersionsTests.StampOf(id) };

        /// <summary>A mod whose manifest is all right, so only an apply finds out that it cannot run.</summary>
        public static LoadedMod BuildThrowing(string id)
            => Build(id, hotReload: true) with { Instance = new ThrowingMod() };
    }

    private sealed class ThrowingMod : IMod
    {
        public void Initialize(IModApi api) => throw new InvalidOperationException("deliberate failure");
        public void Unload() { }
    }

    private sealed class EmptyMod : IMod
    {
        public void Initialize(IModApi api) { }
        public void Unload() { }
    }
}
