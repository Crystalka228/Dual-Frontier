using System.IO;
using System.Linq;
using System.Xml.Linq;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Analyzers.Tests;

/// <summary>Every project under <c>src/</c> and <c>mods/</c> is analyzed (CODING_STANDARDS section 4.2).</summary>
public sealed class AnalyzerScopeTests
{
    [Theory]
    [InlineData("src")]
    [InlineData("mods")]
    public void TheProjectsBelow_GetTheAnalyzer(string folder)
    {
        string root = Path.Combine(Repository.Root, folder);
        XDocument props = XDocument.Load(Path.Combine(root, "Directory.Build.props"));

        props.Descendants("ProjectReference").Should().ContainSingle(reference =>
            ((string?)reference.Attribute("Include"))!.EndsWith("DualFrontier.Analyzers.csproj")
            && (string?)reference.Attribute("OutputItemType") == "Analyzer"
            && reference.Attribute("Condition") == null && reference.Parent!.Attribute("Condition") == null);
        Git.Lines("ls-files", "--", folder).Where(file => Path.GetFileName(file) == "Directory.Build.props")
            .Should().ContainSingle("MSBuild takes the nearest one, so one further down would hide it");
    }
}
