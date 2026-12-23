using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Core.Interop;

namespace DualFrontier.Application.Distribution;

/// <summary>
/// Finds and reads <c>game.manifest.json</c>. It is strict where the parser of a mod manifest is lenient:
/// every field must be there and a key it does not know is refused. A mod manifest may come from a third
/// party, whose file the host cannot repair; this file ships with the product, so a slip in it is a defect
/// to name before release.
/// </summary>
internal static class DistributionManifestLoader
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Loads the manifest from <paramref name="explicitPath"/>, or from where <see cref="Locate"/> finds it.
    /// </summary>
    /// <exception cref="CannotStartException">
    /// The manifest is missing, unreadable, malformed, incomplete, or holds an unknown key.
    /// </exception>
    internal static DistributionManifest Load(string? explicitPath = null)
    {
        string path = explicitPath ?? Locate();
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CannotStartException(
                $"the manifest of the game '{path}' cannot be read ({ex.Message})",
                "check that you may read the folder of the game, or unpack the game again",
                inner: ex);
        }
        return Parse(json, path);
    }

    /// <summary>
    /// The distribution root: the directory of the manifest. The composer looks for the mods in it, so the
    /// manifest and the mods it names lie together. The assets are not looked for here but by the same
    /// upward search as the manifest, because a build puts none beside the program.
    /// </summary>
    internal static string RootFor(string manifestPath)
        => Path.GetDirectoryName(Path.GetFullPath(manifestPath))
           ?? throw new InvalidOperationException(
               $"Distribution manifest path '{manifestPath}' has no containing directory.");

    /// <summary>The manifest that <see cref="ProgramDirectory.FindUpwards"/> finds.</summary>
    /// <param name="from">Where to begin instead of the directory of the program.</param>
    /// <exception cref="CannotStartException">There is none; the message names every place.</exception>
    internal static string Locate(string? from = null)
    {
        string? directory = ProgramDirectory.FindUpwards(
            DistributionManifest.FileName, File.Exists, out IReadOnlyList<string> places, from);
        return directory is not null
            ? Path.Combine(directory, DistributionManifest.FileName)
            : throw new CannotStartException(
                $"the game is incomplete: {DistributionManifest.FileName} is missing " +
                $"(looked for {string.Join(", ", places)})",
                CannotStartException.UnpackAgain);
    }

    internal static DistributionManifest Parse(string json, string sourcePath)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, DocumentOptions);
        }
        catch (JsonException ex)
        {
            throw Damaged(sourcePath, $"is not valid JSON: {ex.Message}", ex);
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw Damaged(sourcePath, "must be a JSON object");
            }

            RejectUnknownKeys(root, sourcePath, "",
                "manifestVersion", "product", "rootMods", "scenario",
                "assetRoots", "saveNamespace", "minEngineCapabilities");

            string version = RequiredString(root, "manifestVersion", sourcePath, "");
            if (version != DistributionManifest.SupportedVersion)
            {
                throw Damaged(
                    sourcePath,
                    $"declares manifestVersion '{version}', and this program reads " +
                    $"'{DistributionManifest.SupportedVersion}'");
            }

            IReadOnlyList<string> assetRoots = RequiredStringArray(root, "assetRoots", sourcePath, "");
            if (assetRoots.Count != 1)
            {
                // The asset manager works over one directory, so the first entry of a longer list would
                // count and the others would be dropped without a word.
                throw Damaged(
                    sourcePath,
                    $"declares {assetRoots.Count} assetRoots, and exactly one is required");
            }
            if (string.IsNullOrWhiteSpace(assetRoots[0]))
                throw Damaged(sourcePath, "declares an empty path in 'assetRoots'");

            return new DistributionManifest(
                version,
                ReadProduct(RequiredObject(root, "product", sourcePath, ""), sourcePath),
                RequiredStringArray(root, "rootMods", sourcePath, ""),
                ReadScenario(RequiredObject(root, "scenario", sourcePath, ""), sourcePath),
                assetRoots,
                RequiredString(root, "saveNamespace", sourcePath, ""),
                RequiredStringArray(root, "minEngineCapabilities", sourcePath, ""));
        }
    }

    private static ProductInfo ReadProduct(JsonElement product, string sourcePath)
    {
        RejectUnknownKeys(product, sourcePath, "product.", "id", "name", "version");
        return new ProductInfo(
            RequiredString(product, "id", sourcePath, "product."),
            RequiredString(product, "name", sourcePath, "product."),
            RequiredString(product, "version", sourcePath, "product."));
    }

    private static ScenarioConfig ReadScenario(JsonElement scenario, string sourcePath)
    {
        RejectUnknownKeys(scenario, sourcePath, "scenario.",
            "id", "worldSeed", "mapWidth", "mapHeight", "obstacleCount",
            "obstacleSeed", "factorySeed", "itemFactorySeed", "counts");

        JsonElement counts = RequiredObject(scenario, "counts", sourcePath, "scenario.");
        RejectUnknownKeys(counts, sourcePath, "scenario.counts.",
            "pawns", "food", "water", "beds", "decorations");

        // Any int is a legal seed, also a negative one. Extents and counts become the sizes of arrays, and a
        // mod that gets them cannot repair them.
        return new ScenarioConfig(
            RequiredString(scenario, "id", sourcePath, "scenario."),
            RequiredInt(scenario, "worldSeed", sourcePath, "scenario."),
            PositiveInt(scenario, "mapWidth", sourcePath, "scenario."),
            PositiveInt(scenario, "mapHeight", sourcePath, "scenario."),
            NonNegativeInt(scenario, "obstacleCount", sourcePath, "scenario."),
            RequiredInt(scenario, "obstacleSeed", sourcePath, "scenario."),
            RequiredInt(scenario, "factorySeed", sourcePath, "scenario."),
            RequiredInt(scenario, "itemFactorySeed", sourcePath, "scenario."),
            new ScenarioCounts(
                NonNegativeInt(counts, "pawns", sourcePath, "scenario.counts."),
                NonNegativeInt(counts, "food", sourcePath, "scenario.counts."),
                NonNegativeInt(counts, "water", sourcePath, "scenario.counts."),
                NonNegativeInt(counts, "beds", sourcePath, "scenario.counts."),
                NonNegativeInt(counts, "decorations", sourcePath, "scenario.counts.")));
    }

    /// <summary>
    /// Case-sensitive, unlike the parser of a mod manifest: <c>RootMods</c> where <c>rootMods</c> was meant
    /// is a slip to name.
    /// </summary>
    private static void RejectUnknownKeys(
        JsonElement obj, string sourcePath, string prefix, params string[] known)
    {
        foreach (JsonProperty property in obj.EnumerateObject())
        {
            bool recognised = false;
            for (int i = 0; i < known.Length; i++)
            {
                if (string.Equals(property.Name, known[i], StringComparison.Ordinal))
                {
                    recognised = true;
                    break;
                }
            }

            if (!recognised)
            {
                throw Damaged(
                    sourcePath,
                    $"has unknown key '{prefix}{property.Name}' (known here: {string.Join(", ", known)})");
            }
        }
    }

    private static CannotStartException Damaged(string sourcePath, string reason, Exception? inner = null)
        => new(
            $"the game is damaged: its manifest '{sourcePath}' {reason}",
            CannotStartException.UnpackAgain, inner: inner);

    private static JsonElement Require(JsonElement obj, string key, string sourcePath, string prefix)
        => obj.TryGetProperty(key, out JsonElement value)
            ? value
            : throw Damaged(sourcePath, $"is missing required field '{prefix}{key}'");

    private static string RequiredString(JsonElement obj, string key, string sourcePath, string prefix)
    {
        JsonElement value = Require(obj, key, sourcePath, prefix);
        return value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw Damaged(sourcePath, $"has a field '{prefix}{key}' that must be a string");
    }

    private static int RequiredInt(JsonElement obj, string key, string sourcePath, string prefix)
    {
        JsonElement value = Require(obj, key, sourcePath, prefix);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int i)
            ? i
            : throw Damaged(sourcePath, $"has a field '{prefix}{key}' that must be a 32-bit integer");
    }

    /// <summary>A count: zero is legal, negative is not.</summary>
    private static int NonNegativeInt(JsonElement obj, string key, string sourcePath, string prefix)
    {
        int value = RequiredInt(obj, key, sourcePath, prefix);
        return value >= 0
            ? value
            : throw Damaged(sourcePath, $"sets '{prefix}{key}' to {value}, and a count cannot be negative");
    }

    /// <summary>An extent: zero leaves nowhere to stand, so it must be at least one.</summary>
    private static int PositiveInt(JsonElement obj, string key, string sourcePath, string prefix)
    {
        int value = RequiredInt(obj, key, sourcePath, prefix);
        return value >= 1
            ? value
            : throw Damaged(
                sourcePath, $"sets '{prefix}{key}' to {value}, and a map extent must be at least one tile");
    }

    private static JsonElement RequiredObject(JsonElement obj, string key, string sourcePath, string prefix)
    {
        JsonElement value = Require(obj, key, sourcePath, prefix);
        return value.ValueKind == JsonValueKind.Object
            ? value
            : throw Damaged(sourcePath, $"has a field '{prefix}{key}' that must be an object");
    }

    private static IReadOnlyList<string> RequiredStringArray(
        JsonElement obj, string key, string sourcePath, string prefix)
    {
        JsonElement value = Require(obj, key, sourcePath, prefix);
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw Damaged(sourcePath, $"has a field '{prefix}{key}' that must be an array of strings");
        }

        var list = new List<string>();
        foreach (JsonElement element in value.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String)
            {
                throw Damaged(sourcePath, $"has a field '{prefix}{key}' that must hold strings only");
            }
            list.Add(element.GetString()!);
        }
        return list;
    }
}
