using System;
using System.Text.Json;

namespace DualFrontier.Application.Modding;

/// <summary>
/// How the JSON of a <c>mod.manifest.json</c> is read: comments and trailing commas are allowed, and the
/// case of a field name does not count (MOD_OS_ARCHITECTURE section 2.2, field reference).
///
/// <para>
/// The build tool DualFrontier.Mod.ManifestRewriter compiles this file too, so that it accepts every
/// manifest the game accepts and finds the same field in it. The file must therefore need nothing beyond
/// the .NET base library.
/// </para>
/// </summary>
internal static class ManifestJson
{
    private static readonly JsonDocumentOptions s_options = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <exception cref="JsonException">The text is no JSON.</exception>
    internal static JsonDocument Parse(string json) => JsonDocument.Parse(json, s_options);

    /// <summary>Finds a field. When a name occurs twice, the first one counts.</summary>
    internal static bool TryGetField(JsonElement obj, string name, out JsonElement value)
    {
        foreach (JsonProperty property in obj.EnumerateObject())
        {
            if (IsNamed(property, name))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    internal static bool IsNamed(JsonProperty property, string name)
        => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase);
}
