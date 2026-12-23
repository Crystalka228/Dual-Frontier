using System;
using System.IO;
using System.Text.Json;
using DualFrontier.Application.Modding;

namespace DualFrontier.Mod.ManifestRewriter;

/// <summary>
/// Sets <c>hotReload</c> to false in a mod manifest. The Release build of a vanilla mod runs it on the
/// manifest in its output (<c>mods/Directory.Build.targets</c>): the source keeps <c>true</c>, so that
/// development can reload the mod, and the shipped game cannot (MOD_OS_ARCHITECTURE section 9.7,
/// hot-reload-disabled mods).
///
/// <para>
/// It rewrites whatever manifest it is given; which one may be rewritten is decided by the build. It reads
/// the manifest with the reader of the game (<see cref="ManifestJson"/>). Comments do not survive a
/// rewrite.
/// </para>
/// </summary>
public static class ManifestRewriter
{
    private const string HotReload = "hotReload";

    /// <summary>
    /// Outcome of <see cref="Rewrite(string)"/>. The first three are success and exit code 0 of the
    /// program; each of the others has an exit code of its own.
    /// </summary>
    public enum Result
    {
        /// <summary>The field was true and is false now.</summary>
        Rewritten,

        /// <summary>The field was false or null; the file is unchanged.</summary>
        AlreadyFalse,

        /// <summary>
        /// There is no such field, which means false; the file is unchanged, because an added field would
        /// be a statement its author did not make.
        /// </summary>
        FieldAbsent,

        /// <summary>The path does not exist or could not be opened for reading.</summary>
        NotFound,

        /// <summary>The game would refuse the file as well: no JSON, no object, or a field that is no boolean.</summary>
        ParseError,

        /// <summary>The result could not be written.</summary>
        WriteError,
    }

    /// <summary>
    /// Rewrites the manifest at <paramref name="manifestPath"/> when its <c>hotReload</c> is true. The
    /// other fields keep their values and their order.
    /// </summary>
    public static Result Rewrite(string manifestPath)
    {
        if (!File.Exists(manifestPath)) return Result.NotFound;

        string text;
        try
        {
            text = File.ReadAllText(manifestPath);
        }
        catch (IOException) { return Result.NotFound; }
        catch (UnauthorizedAccessException) { return Result.NotFound; }

        JsonDocument manifest;
        try
        {
            manifest = ManifestJson.Parse(text);
        }
        catch (JsonException) { return Result.ParseError; }

        using (manifest)
        {
            JsonElement root = manifest.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Result.ParseError;
            if (!ManifestJson.TryGetField(root, HotReload, out JsonElement current)) return Result.FieldAbsent;

            return current.ValueKind switch
            {
                JsonValueKind.False or JsonValueKind.Null => Result.AlreadyFalse,
                JsonValueKind.True => WriteWithoutHotReload(root, manifestPath),
                _ => Result.ParseError,
            };
        }
    }

    private static Result WriteWithoutHotReload(JsonElement root, string manifestPath)
    {
        using var bytes = new MemoryStream();
        using (var writer = new Utf8JsonWriter(bytes, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (ManifestJson.IsNamed(property, HotReload))
                    writer.WriteBoolean(property.Name, false);
                else
                    property.WriteTo(writer);
            }
            writer.WriteEndObject();
        }

        try
        {
            File.WriteAllBytes(manifestPath, bytes.ToArray());
        }
        catch (IOException) { return Result.WriteError; }
        catch (UnauthorizedAccessException) { return Result.WriteError; }

        return Result.Rewritten;
    }
}
