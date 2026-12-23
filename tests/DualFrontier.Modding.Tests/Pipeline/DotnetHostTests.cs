using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// A build that a test starts leaves no process behind: a node or a compiler server that stays would inherit
/// the pipes of the build and hold them open (TESTING_STRATEGY section 8, test invocation truth).
/// </summary>
public sealed class DotnetHostTests
{
    [Fact]
    public void ABuild_KeepsNeitherANodeNorACompilerServer()
    {
        var info = DotnetHost.Build("build", "some.csproj");

        info.ArgumentList.Should().Equal("build", "some.csproj", "-p:UseSharedCompilation=false");
        info.Environment.Should().Contain("MSBUILDDISABLENODEREUSE", "1");
    }
}
