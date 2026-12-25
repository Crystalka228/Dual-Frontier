using System;
using DualFrontier.Application.Modding;
using DualFrontier.Core.ECS;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The unit of a load on its own: it holds systems and disposes them together (K-L12).
/// </summary>
public sealed class ModSubSchedulerTests
{
    private sealed class FakeSystem : SystemBase
    {
        public int Disposals { get; private set; }
        public bool Disposed => Disposals > 0;
        public override void Update(float deltaSeconds) { }
        protected override void OnDispose() => Disposals++;
    }

    [Fact]
    public void Construct_StoresModId()
    {
        var sub = new ModSubScheduler("test.mod");
        sub.ModId.Should().Be("test.mod");
        sub.SystemCount.Should().Be(0);
    }

    [Fact]
    public void AddSystem_GrowsList()
    {
        var sub = new ModSubScheduler("test.mod");
        sub.AddSystem(new FakeSystem());
        sub.AddSystem(new FakeSystem());
        sub.SystemCount.Should().Be(2);
        sub.Systems.Count.Should().Be(2);
    }

    [Fact]
    public void Teardown_DisposesAndClears()
    {
        var sub = new ModSubScheduler("test.mod");
        var s1 = new FakeSystem();
        var s2 = new FakeSystem();
        sub.AddSystem(s1);
        sub.AddSystem(s2);

        sub.Teardown();

        s1.Disposed.Should().BeTrue();
        s2.Disposed.Should().BeTrue();
        sub.SystemCount.Should().Be(0);
    }

    [Fact]
    public void Teardown_ASystemThatThrows_KeepsNoOtherFromBeingDisposed_AndNoneIsDisposedTwice()
    {
        var sub = new ModSubScheduler("test.mod");
        var before = new FakeSystem();
        var after = new FakeSystem();
        sub.AddSystem(before);
        sub.AddSystem(new ThrowingSystem());
        sub.AddSystem(after);

        sub.Teardown();
        sub.Teardown();

        (before.Disposals, after.Disposals).Should().Be((1, 1));
    }

    [Fact]
    public void Teardown_AbsorbsDisposeExceptions()
    {
        // An unload is best effort (MOD_OS_ARCHITECTURE section 9.4, the unload chain).
        var sub = new ModSubScheduler("test.mod");
        sub.AddSystem(new ThrowingSystem());

        Action act = () => sub.Teardown();
        act.Should().NotThrow();
    }

    [Fact]
    public void TakeSeeders_HandsThemOverOnce()
    {
        var sub = new ModSubScheduler("test.mod");
        sub.AddSeeder(_ => { });

        sub.TakeSeeders().Should().ContainSingle();
        sub.TakeSeeders().Should().BeEmpty();
    }

    [Fact]
    public void Constructor_NullModId_Throws()
    {
        Action act = () => new ModSubScheduler(null!);
        act.Should().Throw<ArgumentNullException>();
    }

    private sealed class ThrowingSystem : SystemBase
    {
        public override void Update(float deltaSeconds) { }
        protected override void OnDispose() => throw new InvalidOperationException("boom");
    }
}

public sealed class ModRegistrySubSchedulerTests
{
    [Fact]
    public void GetOrCreateSubScheduler_CreatesPerModInstance()
    {
        var registry = new TestableModRegistry();
        var a = registry.GetOrCreateSubScheduler("mod.a");
        var b = registry.GetOrCreateSubScheduler("mod.b");
        a.Should().NotBeSameAs(b);
        a.ModId.Should().Be("mod.a");
        b.ModId.Should().Be("mod.b");
    }

    [Fact]
    public void GetOrCreateSubScheduler_ReturnsSameForSameModId()
    {
        var registry = new TestableModRegistry();
        var first = registry.GetOrCreateSubScheduler("mod.a");
        var second = registry.GetOrCreateSubScheduler("mod.a");
        first.Should().BeSameAs(second);
    }

    [Fact]
    public void RemoveSubScheduler_InvokesTeardownAndDrops()
    {
        var registry = new TestableModRegistry();
        var sub = registry.GetOrCreateSubScheduler("mod.x");
        sub.AddSystem(new TestSystem());

        bool removed = registry.RemoveSubScheduler("mod.x");
        removed.Should().BeTrue();
        sub.SystemCount.Should().Be(0);
        registry.TryGetSubScheduler("mod.x").Should().BeNull();
    }

    [Fact]
    public void RemoveSubScheduler_AbsentModId_ReturnsFalse()
    {
        var registry = new TestableModRegistry();
        bool removed = registry.RemoveSubScheduler("nonexistent.mod");
        removed.Should().BeFalse();
    }

    private sealed class TestableModRegistry
    {
        private readonly ModRegistry _inner = new();
        public ModSubScheduler GetOrCreateSubScheduler(string modId) => _inner.GetOrCreateSubScheduler(modId);
        public ModSubScheduler? TryGetSubScheduler(string modId) => _inner.TryGetSubScheduler(modId);
        public bool RemoveSubScheduler(string modId) => _inner.RemoveSubScheduler(modId);
    }

    private sealed class TestSystem : SystemBase
    {
        public override void Update(float deltaSeconds) { }
    }
}
