using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Turns the text of a <c>mod.manifest.json</c> into a <see cref="ModManifest"/>. The fields are listed in
/// MOD_OS_ARCHITECTURE section 2.2 (field reference). A field nobody knows is ignored.
/// </summary>
internal static class ManifestParser
{
    // Two or three small letters, then any number of parts such as "-BR" or "-Hans".
    private static readonly Regex s_language = new(@"^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// Parses a manifest of <see cref="ModManifest.SchemaVersion"/>; any other version is refused (MOD_OS_ARCHITECTURE section 4.4,
    /// strict v3).
    /// </summary>
    /// <param name="json">Raw JSON content of <c>mod.manifest.json</c>.</param>
    /// <param name="sourcePath">
    /// Path shown in exception messages. Use the manifest file path.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the JSON is malformed, required fields are missing or empty,
    /// a field cannot be parsed into its target type, an id breaks the rule for mod ids, or a
    /// capability string is invalid. The message names the file and the field.
    /// </exception>
    public static ModManifest Parse(string json, string sourcePath = "")
    {
        JsonDocument doc;
        try
        {
            doc = ManifestJson.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"Failed to parse mod manifest at '{sourcePath}': {ex.Message}", ex);
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException(
                    $"Mod manifest at '{sourcePath}' must be a JSON object.");

            string manifestVersion = ReadRequiredString(root, "manifestVersion", sourcePath);
            if (manifestVersion != ModManifest.SchemaVersion)
                throw new InvalidOperationException(
                    $"Mod manifest at '{sourcePath}' declares manifestVersion: " +
                    $"'{manifestVersion}'; only '{ModManifest.SchemaVersion}' is accepted. Bring the manifest " +
                    "to that version (ValidationErrorKind.IncompatibleContractsVersion).");

            string id = ReadRequiredString(root, "id", sourcePath);
            if (!ModIdRule.IsLegal(id))
                throw new InvalidOperationException(
                    $"Mod manifest at '{sourcePath}' has the 'id' '{id}', which is no mod id: " +
                    $"a mod id is {ModIdRule.InWords}.");

            string name = ReadRequiredString(root, "name", sourcePath);
            string version = ReadRequiredString(root, "version", sourcePath);
            RequireReadable(ContractsVersion.Parse, version, "version", sourcePath);

            string author = ReadOptionalString(root, "author", "", sourcePath);
            ModDescription description = ReadDescription(root, sourcePath);
            string requiresVersion = ReadOptionalString(
                root, "requiresContractsVersion", ModManifest.DefaultRequiredContractsVersion, sourcePath);
            RequireReadable(VersionConstraint.Parse, requiresVersion, "requiresContractsVersion", sourcePath);
            string entryAssembly = ReadOptionalString(root, "entryAssembly", "", sourcePath);
            string entryType = ReadOptionalString(root, "entryType", "", sourcePath);

            ModKind kind = ReadKind(root, sourcePath);
            VersionConstraint? apiVersion = ReadApiVersion(root, sourcePath);
            bool hotReload = ReadOptionalBool(root, "hotReload", false, sourcePath);
            IReadOnlyList<string> replaces = ReadReplaces(root, sourcePath);
            IReadOnlyList<ModDependency> dependencies = ReadDependencies(root, sourcePath);
            ManifestCapabilities capabilities = ReadCapabilities(root, sourcePath);

            return new ModManifest
            {
                ManifestVersion = manifestVersion,
                Id = id,
                Name = name,
                Version = version,
                Author = author,
                Description = description,
                RequiresContractsVersion = requiresVersion,
                EntryAssembly = entryAssembly,
                EntryType = entryType,
                Kind = kind,
                ApiVersion = apiVersion,
                HotReload = hotReload,
                Replaces = replaces,
                Dependencies = dependencies,
                Capabilities = capabilities,
            };
        }
    }

    private static string ReadRequiredString(JsonElement root, string key, string sourcePath)
    {
        if (!ManifestJson.TryGetField(root, key, out JsonElement element))
            throw new InvalidOperationException(
                $"Mod manifest at '{sourcePath}' is missing required field '{key}'.");

        if (element.ValueKind == JsonValueKind.Null)
            throw new InvalidOperationException(
                $"Mod manifest at '{sourcePath}' has null required field '{key}'.");

        if (element.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException(
                $"Mod manifest field '{key}' at '{sourcePath}' must be a string.");

        string? value = element.GetString();
        if (string.IsNullOrEmpty(value))
            throw new InvalidOperationException(
                $"Mod manifest at '{sourcePath}' has empty required field '{key}'.");

        return value;
    }

    private static string ReadOptionalString(JsonElement root, string key, string defaultValue, string sourcePath)
    {
        if (!ManifestJson.TryGetField(root, key, out JsonElement element))
            return defaultValue;

        if (element.ValueKind == JsonValueKind.Null)
            return defaultValue;

        if (element.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException(
                $"Mod manifest field '{key}' at '{sourcePath}' must be a string.");

        return element.GetString() ?? defaultValue;
    }

    /// <summary>One text for every language, or an object that holds a text for each language.</summary>
    private static ModDescription ReadDescription(JsonElement root, string sourcePath)
    {
        if (!ManifestJson.TryGetField(root, "description", out JsonElement element))
            return ModDescription.None;

        if (element.ValueKind == JsonValueKind.Null)
            return ModDescription.None;

        if (element.ValueKind == JsonValueKind.String)
        {
            string text = element.GetString()!;
            return string.IsNullOrWhiteSpace(text) ? ModDescription.None : new ModDescription { ForAll = text };
        }

        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException(
                $"Mod manifest field 'description' at '{sourcePath}' must be a string " +
                "or an object with a string for each language.");

        Dictionary<string, string> byLanguage = new(StringComparer.OrdinalIgnoreCase);
        foreach (JsonProperty member in element.EnumerateObject())
        {
            if (!s_language.IsMatch(member.Name))
                throw new InvalidOperationException(
                    $"Mod manifest field 'description' at '{sourcePath}' has the member '{member.Name}', " +
                    "which names no language such as 'en' or 'pt-BR'.");

            if (member.Value.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException(
                    $"Mod manifest field 'description' at '{sourcePath}' must contain only strings.");

            // A blank text is none, so that a reader gets the one of another language. A language written twice: the
            // first counts, as for a field.
            string text = member.Value.GetString()!;
            if (!string.IsNullOrWhiteSpace(text))
                byLanguage.TryAdd(member.Name, text);
        }

        return byLanguage.Count == 0 ? ModDescription.None : new ModDescription { ByLanguage = byLanguage };
    }

    private static bool ReadOptionalBool(JsonElement root, string key, bool defaultValue, string sourcePath)
    {
        if (!ManifestJson.TryGetField(root, key, out JsonElement element))
            return defaultValue;

        if (element.ValueKind == JsonValueKind.Null)
            return defaultValue;

        if (element.ValueKind == JsonValueKind.True)
            return true;

        if (element.ValueKind == JsonValueKind.False)
            return false;

        throw new InvalidOperationException(
            $"Mod manifest field '{key}' at '{sourcePath}' must be a boolean.");
    }

    private static ModKind ReadKind(JsonElement root, string sourcePath)
    {
        if (!ManifestJson.TryGetField(root, "kind", out JsonElement element))
            return ModKind.Regular;

        if (element.ValueKind == JsonValueKind.Null)
            return ModKind.Regular;

        if (element.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException(
                $"Mod manifest field 'kind' at '{sourcePath}' must be a string.");

        string value = element.GetString()!;

        if (string.Equals(value, "regular", StringComparison.OrdinalIgnoreCase))
            return ModKind.Regular;

        if (string.Equals(value, "shared", StringComparison.OrdinalIgnoreCase))
            return ModKind.Shared;

        throw new InvalidOperationException(
            $"Mod manifest at '{sourcePath}' has unknown 'kind' value '{value}'. " +
            "Expected 'regular' or 'shared'.");
    }

    private static VersionConstraint? ReadApiVersion(JsonElement root, string sourcePath)
    {
        if (!ManifestJson.TryGetField(root, "apiVersion", out JsonElement element))
            return null;

        if (element.ValueKind == JsonValueKind.Null)
            return null;

        if (element.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException(
                $"Mod manifest field 'apiVersion' at '{sourcePath}' must be a string.");

        return RequireReadable(VersionConstraint.Parse, element.GetString()!, "apiVersion", sourcePath);
    }

    /// <summary>
    /// Reads a version at once, also one that is kept as text: whoever needs it later, such as the mod menu, has no
    /// way to refuse the manifest any more.
    /// </summary>
    private static T RequireReadable<T>(Func<string, T> read, string value, string key, string sourcePath)
    {
        try
        {
            return read(value);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException(
                $"Mod manifest at '{sourcePath}' has invalid '{key}': {ex.Message}", ex);
        }
    }

    private static IReadOnlyList<string> ReadReplaces(JsonElement root, string sourcePath)
    {
        if (!ManifestJson.TryGetField(root, "replaces", out JsonElement element))
            return Array.Empty<string>();

        if (element.ValueKind == JsonValueKind.Null)
            return Array.Empty<string>();

        if (element.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException(
                $"Mod manifest field 'replaces' at '{sourcePath}' must be an array.");

        List<string> result = new();
        foreach (JsonElement entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException(
                    $"Mod manifest field 'replaces' at '{sourcePath}' must contain only strings.");

            string? text = entry.GetString();
            if (string.IsNullOrEmpty(text))
                throw new InvalidOperationException(
                    $"Mod manifest field 'replaces' at '{sourcePath}' contains an empty string.");

            result.Add(text);
        }

        return result.Count == 0 ? Array.Empty<string>() : result;
    }

    private static IReadOnlyList<ModDependency> ReadDependencies(JsonElement root, string sourcePath)
    {
        if (!ManifestJson.TryGetField(root, "dependencies", out JsonElement element))
            return Array.Empty<ModDependency>();

        if (element.ValueKind == JsonValueKind.Null)
            return Array.Empty<ModDependency>();

        if (element.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException(
                $"Mod manifest field 'dependencies' at '{sourcePath}' must be an array.");

        JsonValueKind formatKind = JsonValueKind.Undefined;
        foreach (JsonElement first in element.EnumerateArray())
        {
            formatKind = first.ValueKind;
            break;
        }

        if (formatKind == JsonValueKind.Undefined)
            return Array.Empty<ModDependency>();

        if (formatKind != JsonValueKind.String && formatKind != JsonValueKind.Object)
            throw new InvalidOperationException(
                $"Mod manifest field 'dependencies' at '{sourcePath}' must contain " +
                "strings (v1) or objects (v2).");

        List<ModDependency> result = new();
        foreach (JsonElement entry in element.EnumerateArray())
        {
            if (entry.ValueKind != formatKind)
                throw new InvalidOperationException(
                    $"Mod manifest field 'dependencies' at '{sourcePath}' mixes string " +
                    "and object entries; choose one format.");

            if (formatKind == JsonValueKind.String)
            {
                string depId = RequireDependencyId(entry.GetString(), sourcePath);
                result.Add(new ModDependency(depId, null, IsOptional: false));
            }
            else
            {
                result.Add(ReadDependencyObject(entry, sourcePath));
            }
        }

        return result.Count == 0 ? Array.Empty<ModDependency>() : result;
    }

    private static ModDependency ReadDependencyObject(JsonElement entry, string sourcePath)
    {
        if (!ManifestJson.TryGetField(entry, "id", out JsonElement idEl))
            throw new InvalidOperationException(
                $"Mod manifest dependency at '{sourcePath}' is missing required field 'id'.");

        if (idEl.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException(
                $"Mod manifest dependency at '{sourcePath}' has non-string 'id'.");

        string depId = RequireDependencyId(idEl.GetString(), sourcePath);

        VersionConstraint? version = null;
        if (ManifestJson.TryGetField(entry, "version", out JsonElement verEl) &&
            verEl.ValueKind != JsonValueKind.Null)
        {
            if (verEl.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException(
                    $"Mod manifest dependency '{depId}' at '{sourcePath}' has non-string 'version'.");

            string verText = verEl.GetString()!;
            try
            {
                version = VersionConstraint.Parse(verText);
            }
            catch (FormatException ex)
            {
                throw new InvalidOperationException(
                    $"Mod manifest dependency '{depId}' at '{sourcePath}' has invalid 'version': {ex.Message}", ex);
            }
            catch (ArgumentNullException ex)
            {
                throw new InvalidOperationException(
                    $"Mod manifest dependency '{depId}' at '{sourcePath}' has invalid 'version': {ex.Message}", ex);
            }
        }

        bool isOptional = false;
        if (ManifestJson.TryGetField(entry, "optional", out JsonElement optEl) &&
            optEl.ValueKind != JsonValueKind.Null)
        {
            if (optEl.ValueKind == JsonValueKind.True)
                isOptional = true;
            else if (optEl.ValueKind == JsonValueKind.False)
                isOptional = false;
            else
                throw new InvalidOperationException(
                    $"Mod manifest dependency '{depId}' at '{sourcePath}' has non-boolean 'optional'.");
        }

        return new ModDependency(depId, version, isOptional);
    }

    private static string RequireDependencyId(string? id, string sourcePath)
        => ModIdRule.IsLegal(id)
            ? id!
            : throw new InvalidOperationException(
                $"Mod manifest at '{sourcePath}' has the dependency '{id}', which is no mod id: " +
                $"a mod id is {ModIdRule.InWords}.");

    private static ManifestCapabilities ReadCapabilities(JsonElement root, string sourcePath)
    {
        if (!ManifestJson.TryGetField(root, "capabilities", out JsonElement element))
            return ManifestCapabilities.Empty;

        if (element.ValueKind == JsonValueKind.Null)
            return ManifestCapabilities.Empty;

        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException(
                $"Mod manifest field 'capabilities' at '{sourcePath}' must be an object.");

        IEnumerable<string>? required = ReadCapabilityArray(element, "required", sourcePath);
        IEnumerable<string>? provided = ReadCapabilityArray(element, "provided", sourcePath);

        try
        {
            return ManifestCapabilities.Parse(required, provided);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException(
                $"Mod manifest at '{sourcePath}' has invalid capability token: {ex.Message}", ex);
        }
    }

    private static IEnumerable<string>? ReadCapabilityArray(JsonElement obj, string key, string sourcePath)
    {
        if (!ManifestJson.TryGetField(obj, key, out JsonElement element))
            return null;

        if (element.ValueKind == JsonValueKind.Null)
            return null;

        if (element.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException(
                $"Mod manifest field 'capabilities.{key}' at '{sourcePath}' must be an array.");

        List<string> result = new();
        foreach (JsonElement entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException(
                    $"Mod manifest field 'capabilities.{key}' at '{sourcePath}' must contain only strings.");

            string? text = entry.GetString();
            if (text is not null)
                result.Add(text);
        }

        return result;
    }
}
