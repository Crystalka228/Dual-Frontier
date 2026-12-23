using System.Security.Cryptography;
using System.Text;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Runtime.Tests.Graphics;

/// <summary>The committed SPIR-V belongs to the sources beside it: the game runs on the one, and a person edits the
/// other.</summary>
public sealed class ShaderSourceTests
{
    private static readonly string Sources = Path.Combine(Repository.Root, "tools", "shaders");
    private static readonly string Compiled = Path.Combine(Repository.Root, "assets", "shaders");

    [Fact]
    public void Every_source_has_its_compiled_file_and_no_compiled_file_is_left_over()
        => Directory.GetFiles(Compiled, "*.spv").Select(Path.GetFileNameWithoutExtension)
            .Should().BeEquivalentTo(Directory.GetFiles(Sources).Select(Path.GetFileName));

    /// <summary>
    /// The build writes down what it has compiled, so this finds a source that nobody has compiled since it was
    /// changed also on a computer without the compiler. Line endings do not matter: a checkout can change them, and
    /// the compiler gives the same.
    /// </summary>
    [Fact]
    public void Every_source_is_the_one_its_compiled_file_was_made_from()
        => File.ReadAllLines(Path.Combine(Compiled, "sources.sha256"))
            .Should().BeEquivalentTo(
                Directory.GetFiles(Sources).Select(source => $"{HashOfTheText(source)}  {Path.GetFileName(source)}"),
                "a build of DualFrontier.Runtime with glslangValidator compiles them and writes this file; commit both " +
                "with the sources");

    [RequiresShaderCompilerFact]
    public void The_compiled_files_are_what_the_sources_give()
    {
        using var directory = new TempDirectory();

        string[] stale = Directory.GetFiles(Sources)
            .Where(source =>
            {
                string name = Path.GetFileName(source) + ".spv";
                byte[] fresh = ShaderCompiler.Compile(source, directory.File(name));
                return !fresh.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(Compiled, name)));
            })
            .Select(Path.GetFileName)
            .ToArray()!;

        stale.Should().BeEmpty("a build of DualFrontier.Runtime compiles them; commit the results with the sources");
    }

    private static string HashOfTheText(string source)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(File.ReadAllText(source).Replace("\r", ""))));
}
