using System.IO;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The smallest manifest a mod can have, for a mod directory that a test makes. The version of the format and
/// the required fields stand here for all of them; a test of the parser writes its own.
/// </summary>
internal static class TestManifest
{
    internal const string FileName = "mod.manifest.json";

    /// <summary>Writes a manifest into <paramref name="directory"/>, which is made when it is not there.</summary>
    /// <param name="directory">The directory of the mod.</param>
    /// <param name="id">The id of the mod.</param>
    /// <param name="kind">"regular" or "shared".</param>
    /// <param name="entryAssembly">Empty lets the loader derive the file name from the id.</param>
    /// <param name="entryType">Empty lets the loader search the assembly.</param>
    /// <param name="name">The name a player sees; the id when it is left out.</param>
    /// <param name="more">Further fields as JSON, such as <c>"apiVersion": "^1.0.0"</c>.</param>
    internal static void Write(
        string directory, string id, string kind = "regular", string entryAssembly = "", string entryType = "",
        string? name = null, string more = "")
    {
        string rest = more.Length == 0 ? "" : ", " + more;
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, FileName),
            $$"""
            {
              "manifestVersion": "3", "id": "{{id}}", "name": "{{name ?? id}}", "version": "1.0.0",
              "kind": "{{kind}}", "entryAssembly": "{{entryAssembly}}", "entryType": "{{entryType}}"{{rest}}
            }
            """);
    }
}
