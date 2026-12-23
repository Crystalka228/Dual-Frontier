using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Xunit;
using Verify = DualFrontier.Analyzers.Tests.Verifiers.CSharpAnalyzerVerifier<
    DualFrontier.Analyzers.Rules.Architecture.DFK012_BUnusedDeclarationAnalyzer>;

namespace DualFrontier.Analyzers.Tests.Rules.Architecture;

/// <summary>
/// DFK012_B (К-L12): every entry of <c>[SystemAccess]</c> is a component the class touches, unless
/// the class is marked as one without a body.
/// </summary>
public sealed class DFK012_BUnusedDeclarationTests
{
    private const string Unused = "no call in the class touches it";
    private const string Event = "it is an event and the attribute takes components";

    private static Task Check(string body, params DiagnosticResult[] expected)
        => Verify.VerifyAnalyzerAsync(SystemAccessFixture.With(body), expected);

    [Fact]
    public async Task AnEntryNobodyTouches_IsReportedOnItsTypeof()
        => await Check(
            System(
                "",
                "new[] { typeof(Position), {|#0:typeof(Needs)|} }",
                "new[] { {|#1:typeof(Both)|} }",
                "context.AcquireSpan<Position>();"),
            Verify.Diagnostic("DFK012_B").WithLocation(0).WithArguments("Sys", "Needs", Unused),
            Verify.Diagnostic("DFK012_B").WithLocation(1).WithArguments("Sys", "Both", Unused));

    [Fact]
    public async Task AnEvent_IsNamedAsOne()
        => await Check(
            System("", "new[] { {|#0:typeof(Hit)|} }", "new Type[0]", "context.Publish(new Hit());"),
            Verify.Diagnostic("DFK012_B").WithLocation(0).WithArguments("Sys", "Hit", Event));

    [Theory]
    [InlineData("context.TryGetComponent(id, out Position p);")]
    [InlineData("context.BeginBatch<Position>();")]
    [InlineData("NativeWorld.AddComponent(id, new Position());")]
    [InlineData("NativeWorld.GetComponentCount<PosAlias>();")]
    [InlineData("Func<EntityId, bool> has = context.HasComponent<Position>;")]
    [InlineData("Action a = () => context.AcquireSpan<Position>();")]
    [InlineData("void Local() => context.AcquireSpan<Position>();")]
    public async Task AnEntryTheClassTouches_IsSilent(string body)
    {
        await Check(System("", "new[] { typeof(Position) }", "new Type[0]", body));
        await Check(System("", "new[] { typeof(PosAlias) }", "new[] { typeof(Position) }", body));
    }

    // An element behind a handle changes without a call that names the component.
    [Fact]
    public async Task AnEntryInWritesThatIsOnlyRead_IsSilent()
        => await Check(System("", "new Type[0]", "new[] { typeof(Position) }", "context.AcquireSpan<Position>();"));

    [Fact]
    public async Task TheManagedStore_TouchesItsComponent()
        => await Check(System("", "new Type[0]", "new[] { typeof(Diary) }", "ManagedStore<Diary>();"));

    /// <summary>A constructor and a property hand the argument on as a method does.</summary>
    [Theory]
    [InlineData("_ = new Reader<Position>(context, id);")]
    [InlineData("_ = Reader<Position>.Any;")]
    [InlineData("_ = Reader<Position>.Field;")]
    public async Task AMemberOfAGenericTypeInsideTheClass_TouchesWhatItIsGiven(string use)
        => await Check($$"""
            namespace App
            {
                [SystemAccess(reads: new[] { typeof(Position), {|DFK012_B:typeof(Needs)|} }, writes: new Type[0])]
                public sealed class Sys
                {
                    private static ISystemContext s_context;

                    public void Tick(ISystemContext context, EntityId id) { {{use}} }

                    private sealed class Reader<T> where T : unmanaged, IComponent
                    {
                        public static bool Field = s_context.HasComponent<T>(default);
                        public Reader(ISystemContext context, EntityId id) => context.HasComponent<T>(id);
                        public static bool Any => s_context.HasComponent<T>(default);
                    }
                }
            }
            """);

    [Fact]
    public async Task AComponentBuiltOnATypeParameter_StandsForEveryClosedOne()
        => await Check("""
            namespace App
            {
                [SystemAccess(reads: new[] { typeof(Slot<int>), {|DFK012_B:typeof(Box<int>)|} }, writes: new Type[0])]
                public sealed class Sys
                {
                    public void Tick(ISystemContext context, EntityId id) => Look<int>(context, id);

                    private static void Look<T>(ISystemContext context, EntityId id) where T : unmanaged
                        => context.HasComponent<Slot<T>>(id);
                }
            }
            """);

    [Fact]
    public async Task AGenericTypeInsideTheClass_TouchesWhatItIsGiven()
        => await Check("""
            namespace App
            {
                [SystemAccess(reads: new[] { typeof(Position), {|DFK012_B:typeof(Needs)|} }, writes: new Type[0])]
                public sealed class Sys
                {
                    public void Tick(ISystemContext context, EntityId id) => Reader<Position>.Has(context, id);

                    private static class Reader<T> where T : unmanaged, IComponent
                    {
                        public static bool Has(ISystemContext context, EntityId id) => context.HasComponent<T>(id);
                    }
                }
            }
            """);

    [Fact]
    public async Task AGenericHelperOfTheClass_TouchesWhatItIsGiven()
        => await Check("""
            namespace App
            {
                [SystemAccess(reads: new[] { {|DFK012_B:typeof(Needs)|} }, writes: new[] { typeof(Position) })]
                public sealed class Sys
                {
                    public void Tick(ISystemContext context) => Write<Position>(context);

                    private static void Write<T>(ISystemContext context) where T : unmanaged, IComponent
                        => context.BeginBatch<T>();
                }
            }
            """);

    [Fact]
    public async Task EveryPartOfAPartialClassAndItsNestedTypes_Count()
        => await Check("""
            namespace App
            {
                [SystemAccess(
                    reads: new[] { typeof(Position), typeof(Needs), {|DFK012_B:typeof(Both)|} },
                    writes: new Type[0])]
                public sealed partial class Sys { }

                public sealed partial class Sys
                {
                    private static void OnHit(ISystemContext context) => context.AcquireSpan<Position>();

                    private static class Nested
                    {
                        public static void Read(ISystemContext context) => context.AcquireSpan<Needs>();
                    }
                }
            }
            """);

    [Fact]
    public async Task AnotherClass_DoesNotCount()
        => await Check("""
            namespace App
            {
                [SystemAccess(reads: new[] { {|DFK012_B:typeof(Position)|} }, writes: new Type[0])]
                public sealed class Sys
                {
                    public void Tick(ISystemContext context) => Other.Read(context);

                    [SystemAccess(reads: new[] { typeof(Position) }, writes: new Type[0])]
                    private sealed class Inner
                    {
                        public void Tick(ISystemContext context) => context.AcquireSpan<Position>();
                    }
                }

                public static class Other
                {
                    public static void Read(ISystemContext context) => context.AcquireSpan<Position>();
                }
            }
            """);

    [Theory]
    [InlineData("[BridgeImplementation]")]
    [InlineData("[ReservedStub]")]
    public async Task AStub_IsSilent(string mark)
        => await Check(System(mark, "new[] { typeof(Needs), typeof(Hit) }", "new[] { typeof(Position) }", ""));

    // The mark has to stand on the class: one unfinished method does not excuse the others.
    [Fact]
    public async Task AStubMethod_DoesNotMakeTheSystemAStub()
        => await Check("""
            namespace App
            {
                [SystemAccess(reads: new[] { {|DFK012_B:typeof(Position)|} }, writes: new Type[0])]
                public sealed class Sys
                {
                    [ReservedStub]
                    public void Later() { }
                }
            }
            """);

    [Fact]
    public async Task ATypeofOutsideTheDeclaration_IsSilent()
        => await Check("""
            namespace App
            {
                public sealed class NoteAttribute : Attribute { public NoteAttribute(Type type) { } }

                [Note(typeof(Needs))]
                [SystemAccess(reads: new Type[0], writes: new Type[0])]
                public sealed class Sys
                {
                    [Note(typeof(Position))]
                    public Type Kind() => typeof(Position);
                }

                [Note(typeof(Needs))]
                public sealed class NoSystem { }
            }
            """);

    private static string System(string mark, string reads, string writes, string body) => $$"""
        namespace App
        {
            {{mark}}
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
