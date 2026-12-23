using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace DualFrontier.Modding.Tests.Sdk;

/// <summary>
/// Reads the MSBuild files of the mods as XML: what they reference, and which properties they set.
/// </summary>
internal static class ModProjectFiles
{
    /// <summary>The path of every mod project of the repository.</summary>
    public static string[] All() =>
        Directory.GetFiles(Path.Combine(RepoRoot(), "mods"), "*.csproj", SearchOption.AllDirectories);

    /// <summary>
    /// The projects and assemblies whose types reach the compiler. Whatever is not plainly a build-order
    /// reference counts as one.
    /// </summary>
    public static HashSet<string> AssemblyReferences(XDocument msbuildFile) =>
        Names(Items(msbuildFile).Where(e => !IsBuildOrderOnly(e)));

    /// <summary>The projects that are only built first.</summary>
    public static HashSet<string> BuildOrderReferences(XDocument msbuildFile) =>
        Names(Items(msbuildFile).Where(IsBuildOrderOnly));

    /// <summary>The value of a property the file sets, or null.</summary>
    public static string? Property(XDocument msbuildFile, string name) =>
        msbuildFile.Descendants().LastOrDefault(e => e.Name.LocalName == name)?.Value;

    /// <summary>The directory that holds the solution file.</summary>
    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DualFrontier.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("repo root (DualFrontier.sln) not found");
    }

    private static IEnumerable<XElement> Items(XDocument msbuildFile) =>
        msbuildFile.Descendants().Where(e => e.Name.LocalName is "ProjectReference" or "Reference");

    // OutputItemType can hand the assembly to the compiler even when ReferenceOutputAssembly is false, and a
    // condition can take the metadata away.
    private static bool IsBuildOrderOnly(XElement item) =>
        item.Name.LocalName == "ProjectReference"
        && string.Equals(Metadata(item, "ReferenceOutputAssembly"), "false", StringComparison.OrdinalIgnoreCase)
        && Metadata(item, "OutputItemType") is null;

    private static string? Metadata(XElement item, string name)
    {
        XElement? child = item.Elements().LastOrDefault(e => e.Name.LocalName == name);
        if (child is null)
        {
            return (string?)item.Attribute(name);
        }

        return child.Attribute("Condition") is null ? child.Value.Trim() : "conditional";
    }

    private static HashSet<string> Names(IEnumerable<XElement> items) =>
        items
            // An Update can turn a build-order reference into a real one. One value may carry a
            // semicolon-separated list of items.
            .SelectMany(e => ((string?)e.Attribute("Include") ?? (string?)e.Attribute("Update") ?? "").Split(
                ';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(v => v.Replace('\\', '/'))
            .Select(v => v.EndsWith(".csproj", StringComparison.Ordinal)
                ? Path.GetFileNameWithoutExtension(v)
                : v.Split(',')[0])
            .ToHashSet(StringComparer.Ordinal);
}
