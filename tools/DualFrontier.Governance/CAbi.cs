using System.Text.RegularExpressions;

namespace DualFrontier.Governance;

/// <summary>
/// The two ends of the C ABI as the source declares them: the entry points a
/// header exports with <c>DF_API</c>, and the entry points a C# file imports with
/// <c>DllImport</c> or <c>LibraryImport</c>. Declarations are found by their
/// attribute, so a file that only mentions one in a sentence, or holds code as
/// the text of a raw string, declares nothing.
/// </summary>
public static class CAbi
{
    /// <summary>The macro that marks an exported entry point.</summary>
    public const string Export = "DF_API";

    /// <summary>The entry point that gives the version of all others (IDENTITY_AND_ABI_CONTRACT section 3.1, versioning and negotiation).</summary>
    public const string VersionEntryPoint = "df_abi_version";

    private static readonly Regex Exported = new(@"^[ \t]*DF_API\b[^;(#]*?\b(?<name>\w+)\s*\(", RegexOptions.Multiline);
    private static readonly Regex Import = new(@"^[ \t]*\[(?:DllImport|LibraryImport)\((?<arguments>[^\]]*)\)\]", RegexOptions.Multiline);
    private static readonly Regex EntryPoint = new(@"\bEntryPoint\s*=\s*""(?<name>\w+)""");
    private static readonly Regex RawString = new("\"\"\"[\\s\\S]*?\"\"\"");
    private static readonly Regex Declared = new(@"\G(?:\s*(?://[^\n]*|\[[^\]]*\]))*[^;({]*?\b(?<name>\w+)\s*\(");

    public static IEnumerable<string> Exports(string header) =>
        header.Contains(Export, StringComparison.Ordinal)
            ? Exported.Matches(header).Select(m => m.Groups["name"].Value)
            : Array.Empty<string>();

    public static IEnumerable<string> Imports(string code)
    {
        if (!code.Contains("DllImport", StringComparison.Ordinal) && !code.Contains("LibraryImport", StringComparison.Ordinal))
        {
            yield break;
        }

        code = code.Contains("\"\"\"", StringComparison.Ordinal) ? RawString.Replace(code, string.Empty) : code;
        foreach (Match import in Import.Matches(code))
        {
            Match named = EntryPoint.Match(import.Groups["arguments"].Value);
            named = named.Success ? named : Declared.Match(code, import.Index + import.Length);
            if (named.Success)
            {
                yield return named.Groups["name"].Value;
            }
        }
    }
}
