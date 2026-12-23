using System;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Distribution.Tests;

/// <summary>
/// When a publish refuses: before it has written anything. The refusal alone would come as well from a target that
/// runs too late, when the files are where they must not be.
/// </summary>
public sealed class RefusedPublishTests : IDisposable
{
    private readonly ProjectCopy _project = new();

    [Fact]
    public async Task AnotherOutputFolder_IsRefusedBeforeAnyFolderIsTouched()
    {
        string stranger = _project.FolderWithAStranger("dist", withManifest: true);

        (int exitCode, string output) = await _project.PublishAloneAsync("Configuration=Release", "PublishDir=../elsewhere/");

        exitCode.Should().NotBe(0);
        output.Should().Contain("and nowhere else");
        File.Exists(stranger).Should().BeTrue("dist/ is left as it was");
        Directory.Exists(Path.Combine(_project.Root, "elsewhere")).Should().BeFalse("nothing is written there");
    }

    public void Dispose() => _project.Dispose();
}
