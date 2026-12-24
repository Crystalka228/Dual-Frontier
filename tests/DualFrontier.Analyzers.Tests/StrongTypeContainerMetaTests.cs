using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Analyzers.Tests;

/// <summary>
/// The ratchet over strong containers of <see cref="Type"/> in src. A mod's type held by one that
/// outlives the mod keeps the mod's load context from being collected, so each one is listed here
/// with the reason it cannot. A new one is made weak (<c>ConditionalWeakTable</c>) or is listed with
/// its reason; a listed one that leaves the tree leaves the list.
/// </summary>
public sealed class StrongTypeContainerMetaTests
{
    private const string Modding = "src/DualFrontier.Application/Modding/";

    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        [Modding + "ModSubScheduler.cs: ModSubScheduler._componentTypes"] =
            "the unit of one load; Close and TearDown drop it",
        [Modding + "ModSubScheduler.cs: ModSubScheduler.ComponentTypes"] =
            "the read side of _componentTypes",
        [Modding + "ModContractStore.cs: ModContractStore._entries"] =
            "RevokeAll drops every contract a mod published, on unload and on a refused apply",
        [Modding + "RestrictedModApi.cs: RestrictedModApi._managedStores"] =
            "the API of one load owns it, and the unit of the load empties it when it is closed",
        [Modding + "ModIntegrationPipeline.cs: ApplyBatch.NewComponentRows"] =
            "lives inside one Apply call",
        [Modding + "ContractValidator.cs: WriteEntry.Writes"] =
            "lives inside one Validate call",
        [Modding + "LoadedMod.cs: LoadedMod.DeclaredSystemTypes"] =
            "part of the mod's load record, which the unload drops from the loader and the pipeline",
        [Modding + "LoadedSharedMod.cs: LoadedSharedMod.ExportedTypes"] =
            "types of the shared context, which is not collectible (MOD_OS_ARCHITECTURE section 1.4)",
        ["src/DualFrontier.Core/Bus/DomainEventBus.cs: DomainEventBus._handlers"] =
            "a key lives while it has a subscriber, whose delegate holds the type anyway; "
            + "the unload of a mod removes those made through the mod API",
        ["src/DualFrontier.DevBridge/ComponentJson.cs: ComponentJson.Handles"] =
            "four open generic types of the engine, fixed at compile time",
        ["src/DualFrontier.Contracts/Attributes/SystemAccessAttribute.cs: SystemAccessAttribute.Reads"] =
            "an instance lasts as long as who reflected it; the static that keeps one is stored with the mod's types",
        ["src/DualFrontier.Contracts/Attributes/SystemAccessAttribute.cs: SystemAccessAttribute.Writes"] =
            "as Reads",
    };

    [Fact]
    public void StrongContainersOfType_AreExactlyTheAllowedOnes()
    {
        IReadOnlyList<string> found = StrongTypeContainers.Find(
            RepoTree.TrackedCsFiles("src").Select(file => (file, RepoTree.Read(file))));

        found.Except(Allowed.Keys).Should().BeEmpty(
            "a new strong container of Type can keep a mod's load context alive: hold the keys weakly, "
            + "or list it with the reason it cannot");
        Allowed.Keys.Except(found).Should().BeEmpty("an entry whose member is gone is removed from the list");
    }

    [Fact]
    public void TheDetector_SeesStrongContainersAndPassesWeakOnes()
    {
        const string source = """
            using System.Collections.Concurrent;
            using System.Runtime.CompilerServices;
            using Map = System.Collections.Generic.Dictionary<System.Type, int>;

            class Index : Dictionary<Type, int> { }

            record Loaded(IReadOnlyList<Type> Exported, string Id);

            class Primary(HashSet<Type> seen) { public int Count => seen.Count; }

            class Sample
            {
                ConcurrentDictionary<Type, int> _keys, _more;
                Dictionary<string, List<Type>> _nested;
                List<(string, Type)> _pairs;
                Lazy<HashSet<Type>> _lazy;
                Map _aliased;
                Index _derived;
                Type[] Array { get; }
                ConditionalWeakTable<Type, string> _weak;
                ConditionalWeakTable<string, List<Type>> _weakByName;
                Dictionary<string, int> _strings;
                Type _one;
            }
            """;

        StrongTypeContainers.Find(new[] { ("s.cs", source) }).Should().BeEquivalentTo(
            "s.cs: Loaded.Exported",
            "s.cs: Primary.seen",
            "s.cs: Sample._keys",
            "s.cs: Sample._more",
            "s.cs: Sample._nested",
            "s.cs: Sample._pairs",
            "s.cs: Sample._lazy",
            "s.cs: Sample._aliased",
            "s.cs: Sample._derived",
            "s.cs: Sample.Array",
            "s.cs: Sample._weakByName");
    }
}
