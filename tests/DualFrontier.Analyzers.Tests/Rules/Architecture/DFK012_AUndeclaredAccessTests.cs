using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Xunit;
using Verify = DualFrontier.Analyzers.Tests.Verifiers.CSharpAnalyzerVerifier<
    DualFrontier.Analyzers.Rules.Architecture.DFK012_AUndeclaredAccessAnalyzer>;

namespace DualFrontier.Analyzers.Tests.Rules.Architecture;

/// <summary>
/// DFK012_A (К-L12): a system reads only what it declares in either list and writes only what it
/// declares in <c>writes</c>.
/// </summary>
public sealed class DFK012_AUndeclaredAccessTests
{
    private static Task Check(string body) => Verify.VerifyAnalyzerAsync(SystemAccessFixture.With(body));

    [Theory]
    [InlineData("NativeWorld.TryGetComponent<Position>(id, out _)")]
    [InlineData("NativeWorld.GetComponent<Position>(id)")]
    [InlineData("NativeWorld.HasComponent<Position>(id)")]
    [InlineData("NativeWorld.GetComponents<Position>(null, null)")]
    [InlineData("NativeWorld.GetComponentCount<Position>()")]
    [InlineData("NativeWorld.AcquireSpan<Position>()")]
    [InlineData("context.TryGetComponent<Position>(id, out _)")]
    [InlineData("context.GetComponent<Position>(id)")]
    [InlineData("context.HasComponent<Position>(id)")]
    [InlineData("context.AcquireSpan<Position>()")]
    public async Task ARead_NeedsOneOfTheTwoLists(string call)
    {
        await Check(System("new Type[0]", "new Type[0]", $"{{|DFK012_A:{call}|}};"));
        await Check(System("new[] { typeof(Position) }", "new Type[0]", $"{call};"));
        await Check(System("new Type[0]", "new[] { typeof(Position) }", $"{call};"));
    }

    [Theory]
    [InlineData("NativeWorld.BeginBatch<Position>()")]
    [InlineData("NativeWorld.AddComponent<Position>(id, default)")]
    [InlineData("NativeWorld.AddComponents<Position>(null, null)")]
    [InlineData("NativeWorld.RemoveComponent<Position>(id)")]
    [InlineData("context.BeginBatch<Position>()")]
    public async Task AWrite_NeedsTheListOfWrites(string call)
    {
        await Check(System("new Type[0]", "new Type[0]", $"{{|DFK012_A:{call}|}};"));
        await Check(System("new[] { typeof(Position) }", "new Type[0]", $"{{|DFK012_A:{call}|}};"));
        await Check(System("new Type[0]", "new[] { typeof(Position) }", $"{call};"));
    }

    [Fact]
    public async Task TheManagedStore_NeedsOneOfTheTwoLists()
    {
        await Check(System("new Type[0]", "new Type[0]", "{|DFK012_A:ManagedStore<Diary>()|};"));
        await Check(System("new[] { typeof(Diary) }", "new Type[0]", "ManagedStore<Diary>();"));
    }

    [Fact]
    public async Task TheMessage_NamesTheSystemTheComponentAndTheList()
    {
        string source = SystemAccessFixture.With(
            System("new[] { typeof(Position) }", "new Type[0]", "{|#0:context.BeginBatch<Position>()|};"));

        await Verify.VerifyAnalyzerAsync(
            source,
            Verify.Diagnostic("DFK012_A").WithLocation(0).WithArguments("Sys", "writes", "Position", "writes"));
    }

    [Fact]
    public async Task AnInferredTypeArgument_Counts()
        => await Check(System(
            "new Type[0]",
            "new Type[0]",
            "{|DFK012_A:context.TryGetComponent(id, out Position p)|}; {|DFK012_A:NativeWorld.AddComponent(id, p)|};"));

    [Fact]
    public async Task HelpersHandlersLambdasAndLocalFunctions_BelongToTheClass()
        => await Check("""
            namespace App
            {
                [SystemAccess(reads: new Type[0], writes: new Type[0])]
                public sealed class Sys
                {
                    private readonly Func<ISystemContext, IDisposable> _field = c => {|DFK012_A:c.AcquireSpan<Position>()|};
                    private ISystemContext _context;

                    public void Start(ISystemContext context)
                    {
                        context.Subscribe<Hit>(OnHit);
                        context.Subscribe<Hit>(h => {|DFK012_A:context.HasComponent<Position>(default)|});
                        void Local() => {|DFK012_A:context.BeginBatch<Position>()|};
                        Local();
                        Helper(context);
                    }

                    private void OnHit(Hit hit) => {|DFK012_A:_context.AcquireSpan<Position>()|};

                    private static void Helper(ISystemContext context) => {|DFK012_A:context.AcquireSpan<Position>()|};

                    private static class Nested
                    {
                        public static void Read(ISystemContext context) => {|DFK012_A:context.AcquireSpan<Position>()|};
                    }
                }
            }
            """);

    [Fact]
    public async Task AMethodGroupOfTheApi_Counts()
        => await Check(System(
            "new Type[0]",
            "new Type[0]",
            "Func<EntityId, bool> has = {|DFK012_A:context.HasComponent<Position>|}; has(id);"));

    [Fact]
    public async Task ADeclaration_CoversEveryPartOfAPartialClass()
        => await Check("""
            namespace App
            {
                [SystemAccess(reads: new[] { typeof(Position) }, writes: new Type[0])]
                public sealed partial class Sys { }

                public sealed partial class Sys
                {
                    public void Tick(ISystemContext context)
                    {
                        context.AcquireSpan<Position>();
                        {|DFK012_A:context.AcquireSpan<Needs>()|};
                    }
                }
            }
            """);

    [Fact]
    public async Task ATypeParameter_IsSkipped()
        => await Check("""
            namespace App
            {
                [SystemAccess(reads: new Type[0], writes: new Type[0])]
                public sealed class Sys
                {
                    private static void Write<T>(ISystemContext context) where T : unmanaged, IComponent
                        => context.BeginBatch<T>();
                }
            }
            """);

    /// <summary>No attribute can name a component whose argument is a type parameter, at any depth.</summary>
    [Fact]
    public async Task AComponentBuiltOnATypeParameter_IsSkipped_AndAClosedOneIsNot()
        => await Check("""
            namespace App
            {
                [SystemAccess(reads: new Type[0], writes: new Type[0])]
                public sealed class Sys
                {
                    private static void Look<T>(ISystemContext context, EntityId id) where T : unmanaged
                    {
                        context.HasComponent<Slot<T>>(id);
                        context.HasComponent<Slot<Slot<T>>>(id);
                        context.HasComponent<Box<T[]>>(id);
                        {|DFK012_A:context.HasComponent<Slot<int>>(id)|};
                    }
                }
            }
            """);

    [Fact]
    public async Task AnAliasAndNamedArgumentsInAnyOrder_AreTheSameDeclaration()
        => await Check("""
            namespace App
            {
                [SystemAccess(writes: new[] { typeof(Needs) }, reads: new[] { typeof(PosAlias) })]
                public sealed class Sys
                {
                    public void Tick(ISystemContext context)
                    {
                        context.AcquireSpan<Position>();
                        context.BeginBatch<Needs>();
                        {|DFK012_A:context.BeginBatch<PosAlias>()|};
                    }
                }
            }
            """);

    [Fact]
    public async Task AStub_StillDeclaresWhatItTouches()
        => await Check("""
            namespace App
            {
                [BridgeImplementation]
                [SystemAccess(reads: new Type[0], writes: new Type[0])]
                public sealed class Sys
                {
                    public void Tick(ISystemContext context) => {|DFK012_A:context.AcquireSpan<Position>()|};
                }
            }
            """);

    [Fact]
    public async Task ATypeArgumentThatIsNoComponent_IsSilent()
        => await Check(System(
            "new Type[0]",
            "new Type[0]",
            "context.CreateComposite<Position>(); NativeWorld.CreateSet<Position>(); context.Publish(new Hit());"));

    [Fact]
    public async Task AClassWithoutTheAttribute_IsSilent()
        => await Check("""
            namespace App
            {
                public sealed class Seeder
                {
                    public void Run(ISystemContext context) => context.BeginBatch<Position>();
                }
            }
            """);

    private static string System(string reads, string writes, string body) => $$"""
        namespace App
        {
            [SystemAccess(reads: {{reads}}, writes: {{writes}})]
            public sealed class Sys : SystemBase
            {
                public void Tick(ISystemContext context, EntityId id)
                {
                    {{body}}
                }
            }
        }
        """;
}
