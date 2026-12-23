using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using AwesomeAssertions;
using DualFrontier.Launcher;
using Xunit;

namespace DualFrontier.Runtime.Tests;

/// <summary>
/// The host's resolver for distribution assemblies: the file lookup, and the
/// registration on a load context. A private context stands in for the default one,
/// so no resolver outlives its test.
/// </summary>
public sealed class DistributionAssemblyProbeTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), $"df-probe-{Guid.NewGuid():N}");

    public DistributionAssemblyProbeTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public void TheInstalledProbeResolvesARequestOnItsContext()
    {
        // A name no other assembly has, so only the probe can satisfy the request.
        string name = $"df-probe-target-{Guid.NewGuid():N}";
        var builder = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        builder.DefineDynamicModule(name).DefineType("Target", TypeAttributes.Public).CreateType();
        builder.Save(Path.Combine(_root, name + ".dll"));
        var context = new AssemblyLoadContext(name, isCollectible: true);
        try
        {
            DistributionAssemblyProbe.Install(_root, context);

            Assembly loaded = context.LoadFromAssemblyName(new AssemblyName(name));

            loaded.GetType("Target").Should().NotBeNull();
            AssemblyLoadContext.GetLoadContext(loaded).Should().BeSameAs(context);
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void AnAssemblyPresentInTheDistributionRootIsFound()
    {
        string expected = Path.Combine(_root, "DualFrontier.Components.dll");
        File.WriteAllBytes(expected, Array.Empty<byte>());

        string? found = DistributionAssemblyProbe.PathFor(
            _root, new AssemblyName("DualFrontier.Components"));

        found.Should().Be(expected);
    }

    [Fact]
    public void AnAssemblyTheDistributionDoesNotCarryIsNotFound()
    {
        // Null hands the request back to the runtime, whose error names the assembly.
        string? found = DistributionAssemblyProbe.PathFor(
            _root, new AssemblyName("Some.Other.Package"));

        found.Should().BeNull();
    }

    [Theory]
    [InlineData("../DualFrontier.Components")]
    [InlineData("nested/DualFrontier.Components")]
    public void AnAssemblyNameCarryingAPathSeparatorIsRefused(string hostile)
    {
        // The file sits where the name resolves, so only the separator check can
        // refuse it.
        string root = Path.Combine(_root, "distribution");
        string file = Path.Combine(root, hostile + ".dll");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, Array.Empty<byte>());

        string? found = DistributionAssemblyProbe.PathFor(root, new AssemblyName(hostile));

        found.Should().BeNull();
    }

    [Fact]
    public void VersionIsNotMatched()
    {
        // The distribution root is built as one, so the simple name decides.
        string expected = Path.Combine(_root, "DualFrontier.Systems.dll");
        File.WriteAllBytes(expected, Array.Empty<byte>());

        var requested = new AssemblyName("DualFrontier.Systems") { Version = new Version(9, 9, 9, 9) };

        DistributionAssemblyProbe.PathFor(_root, requested).Should().Be(expected);
    }
}
