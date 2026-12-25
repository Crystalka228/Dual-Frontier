using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Diagnostics;

namespace DualFrontier.Application.Settings;

/// <summary>
/// The settings file of the player, <c>settings.json</c> in the folder that is handed in. What is wrong with the
/// file never refuses a start: a value that cannot be used takes its default with a warning. Nothing of the player
/// is destroyed in silence: keys this program does not know are written back, a file that is no JSON object is moved
/// aside before the first write, and a write replaces the file as a whole or not at all. Another program may use the
/// same file, so a write reads it again and replaces only what was changed here. One thread uses a store.
/// </summary>
internal sealed class SettingsStore
{
    private const string FileName = "settings.json";
    private const string BrokenFileName = "settings.broken.json";
    private const int Version = 1;
    private const string LogSource = "settings";

    private const string VersionKey = "settingsVersion";
    private const string LanguageKey = "language";
    private const string TransitionsKey = "transitions";
    private const string LiveBackgroundKey = "liveBackground";
    private const string ModsKey = "mods";
    private const string ChosenKey = "chosen";
    private const string OffKey = "off";
    private const string KindKey = "kind";
    private const string ReasonKey = "reason";
    private const string ModVersionKey = "version";
    private const string TickKey = "tick";
    private const string AtKey = "at";

    private static readonly JsonDocumentOptions s_documentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Nobody can say which value of a key that stands twice counts, wherever it stands.
        AllowDuplicateProperties = false,
    };

    // Without a strict one a byte that is no text would be read as a replacement character and written back as one. A reader
    // that finds a byte order mark goes on with an encoding of its own that is not strict, so the mark is looked up here. The
    // first one is that of a file without a mark. UTF-32 stands before UTF-16, because its mark begins with that of UTF-16.
    private static readonly Encoding[] s_strictTexts =
    [
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true),
        new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
        new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true),
        new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
        new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
    ];

    // The file is read by people, so a text in another alphabet stays readable.
    private static readonly JsonWriterOptions s_writerOptions = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string? _directory;
    private readonly EngineLog _log;
    private readonly List<string> _readProblems = new();

    // What the file is known to hold. A change is what differs from it, so the next write after one that failed
    // still carries what the failed one had.
    private PlayerSettings _saved = new();

    /// <summary>
    /// Reads the settings of <paramref name="directory"/>. Nothing is made on the disk until a value changes.
    /// </summary>
    /// <param name="directory">The folder of the file; null when there is none, and then nothing is read or written.</param>
    /// <param name="log">Where the warnings go; the log of the process without one.</param>
    public SettingsStore(string? directory, EngineLog? log = null)
    {
        _directory = directory;
        _log = log ?? EngineLog.Shared;
        if (directory is null)
            Warn("there is no folder for the settings, so they are kept for this run only");
        else
            ReadAtStart(Path.Combine(directory, FileName));
        Current = _saved;
    }

    /// <summary>The values in memory, whether or not the file could take them.</summary>
    public PlayerSettings Current { get; private set; }

    /// <summary>What was wrong with the file when the store read it, a sentence each.</summary>
    public IReadOnlyList<string> ReadProblems => _readProblems;

    /// <summary>
    /// Makes <paramref name="next"/> the current settings and writes what changed. A file that another program
    /// changed keeps its other values, and <see cref="Current"/> then holds them too.
    /// </summary>
    /// <returns>
    /// False when the file could not be written; <paramref name="failure"/> says why, and the values stay in
    /// memory. Without a folder there is nothing to write, which counts as done.
    /// </returns>
    public bool TrySave(PlayerSettings next, out string? failure)
    {
        ArgumentNullException.ThrowIfNull(next);
        failure = null;
        Current = next;
        if (_directory is null || !Differ(_saved, next))
            return true;

        try
        {
            _saved = Write(_directory, next);
            Current = _saved;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            failure = ex.Message;
            Warn($"the settings could not be saved: {ex.Message}");
            return false;
        }
    }

    private static FileState Load(
        string path, out JsonObject? document, out PlayerSettings values, List<string> problems, out string reason)
    {
        document = null;
        values = new PlayerSettings();
        reason = string.Empty;
        string text;
        try
        {
            text = TextIn(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return FileState.Missing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            reason = ex.Message;
            return FileState.Unreadable;
        }
        catch (DecoderFallbackException ex)
        {
            reason = ex.Message;
            return FileState.Broken;
        }

        try
        {
            using JsonDocument parsed = JsonDocument.Parse(text, s_documentOptions);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object)
            {
                reason = "it holds no JSON object";
                return FileState.Broken;
            }

            JsonObject tree = JsonObject.Create(parsed.RootElement.Clone())!;
            // Half of a surrogate pair passes the parser and throws when the text is read or written back.
            _ = Serialize(tree);
            var found = new List<string>();
            values = Values(tree, found);
            problems.AddRange(found);
            document = tree;
            return FileState.Read;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            reason = ex.Message;
            return FileState.Broken;
        }
    }

    private static string TextIn(ReadOnlySpan<byte> content)
    {
        foreach (Encoding encoding in s_strictTexts)
        {
            if (content.StartsWith(encoding.Preamble))
                return encoding.GetString(content[encoding.Preamble.Length..]);
        }
        return s_strictTexts[0].GetString(content);
    }

    private static PlayerSettings Values(JsonObject document, List<string> problems)
    {
        if (document.TryGetPropertyValue(VersionKey, out JsonNode? version) && !IsVersion(version))
            problems.Add(WrongKind(VersionKey, "a number of 1 or more"));

        var values = new PlayerSettings
        {
            Language = Text(document, LanguageKey, LanguageKey, problems),
            Transitions = Flag(document, TransitionsKey, problems) ?? true,
            LiveBackground = Flag(document, LiveBackgroundKey, problems) ?? true,
        };

        JsonObject? mods = ObjectAt(document, ModsKey, ModsKey, problems);
        return mods is null
            ? values
            : values with { ChosenMods = Chosen(mods, problems), ModsOff = Off(mods, problems) };
    }

    private static bool IsVersion(JsonNode? node)
        => node is not null && node.GetValueKind() == JsonValueKind.Number
            && node.AsValue().TryGetValue(out double number) && number >= Version;

    private static string? Text(JsonObject owner, string key, string name, List<string> problems)
    {
        if (!owner.TryGetPropertyValue(key, out JsonNode? node) || node is null)
            return null;
        if (node.GetValueKind() == JsonValueKind.String)
            return node.GetValue<string>();
        problems.Add(WrongKind(name, "a text"));
        return null;
    }

    private static bool? Flag(JsonObject owner, string key, List<string> problems)
    {
        if (!owner.TryGetPropertyValue(key, out JsonNode? node))
            return null;
        JsonValueKind kind = node?.GetValueKind() ?? JsonValueKind.Null;
        if (kind is JsonValueKind.True or JsonValueKind.False)
            return kind == JsonValueKind.True;
        problems.Add(WrongKind(key, "true or false"));
        return null;
    }

    private static long? Number(JsonObject owner, string key, string name, List<string> problems)
    {
        if (!owner.TryGetPropertyValue(key, out JsonNode? node))
            return null;
        if (node is not null && node.GetValueKind() == JsonValueKind.Number && node.AsValue().TryGetValue(out long number))
            return number;
        problems.Add(WrongKind(name, "a whole number"));
        return null;
    }

    private static JsonObject? ObjectAt(JsonObject owner, string key, string name, List<string> problems)
    {
        if (!owner.TryGetPropertyValue(key, out JsonNode? node))
            return null;
        if (node is JsonObject found)
            return found;
        problems.Add(WrongKind(name, "an object"));
        return null;
    }

    private static IReadOnlyList<string> Chosen(JsonObject mods, List<string> problems)
    {
        var chosen = new List<string>();
        if (!mods.TryGetPropertyValue(ChosenKey, out JsonNode? node))
            return chosen;
        if (node is not JsonArray array)
        {
            problems.Add(WrongKind($"{ModsKey}.{ChosenKey}", "a list"));
            return chosen;
        }

        foreach (JsonNode? element in array)
        {
            string? id = TextOf(element);
            if (!ModIdRule.IsLegal(id))
                problems.Add(NoModId($"{ModsKey}.{ChosenKey}", element?.ToJsonString() ?? "null"));
            else if (!chosen.Contains(id!))
                chosen.Add(id!);
        }
        return chosen;
    }

    private static IReadOnlyDictionary<string, ModOffRecord> Off(JsonObject mods, List<string> problems)
    {
        var off = new Dictionary<string, ModOffRecord>(StringComparer.Ordinal);
        JsonObject? entries = ObjectAt(mods, OffKey, $"{ModsKey}.{OffKey}", problems);
        if (entries is null)
            return off;

        foreach (KeyValuePair<string, JsonNode?> pair in entries)
        {
            string name = $"{ModsKey}.{OffKey}.{pair.Key}";
            if (!ModIdRule.IsLegal(pair.Key))
            {
                problems.Add(NoModId($"{ModsKey}.{OffKey}", pair.Key));
            }
            else if (pair.Value is not JsonObject entry)
            {
                problems.Add(WrongKind(name, "an object"));
            }
            else
            {
                // An entry that stands keeps its mod off, whatever else is wrong with it.
                off.Add(pair.Key, new ModOffRecord(
                    Text(entry, KindKey, $"{name}.{KindKey}", problems) ?? "refused",
                    Text(entry, ReasonKey, $"{name}.{ReasonKey}", problems) ?? string.Empty,
                    Text(entry, ModVersionKey, $"{name}.{ModVersionKey}", problems) ?? string.Empty,
                    Number(entry, TickKey, $"{name}.{TickKey}", problems) ?? 0,
                    Text(entry, AtKey, $"{name}.{AtKey}", problems) ?? string.Empty));
            }
        }
        return off;
    }

    private static string WrongKind(string name, string expected)
        => $"'{name}' is not {expected}, so its default counts";

    private static string NoModId(string name, string found)
        => $"'{name}' holds '{found}', which is no mod id and is left out";

    private static bool Differ(PlayerSettings left, PlayerSettings right)
    {
        if (left.Language != right.Language || left.Transitions != right.Transitions
            || left.LiveBackground != right.LiveBackground || !Same(left.ChosenMods, right.ChosenMods)
            || left.ModsOff.Count != right.ModsOff.Count)
        {
            return true;
        }

        foreach (KeyValuePair<string, ModOffRecord> pair in right.ModsOff)
        {
            if (!left.ModsOff.TryGetValue(pair.Key, out ModOffRecord? other) || other != pair.Value)
                return true;
        }
        return false;
    }

    private static bool Same(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count != right.Count)
            return false;
        for (int i = 0; i < left.Count; i++)
        {
            if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    // Puts into the document what differs between the two, and leaves everything else as it stands there.
    private static void Change(JsonObject document, PlayerSettings before, PlayerSettings next)
    {
        if (next.Language != before.Language)
        {
            if (next.Language is null)
                document.Remove(LanguageKey);
            else
                document[LanguageKey] = next.Language;
        }
        if (next.Transitions != before.Transitions)
            document[TransitionsKey] = next.Transitions;
        if (next.LiveBackground != before.LiveBackground)
            document[LiveBackgroundKey] = next.LiveBackground;

        ChangeChosen(document, before.ChosenMods, next.ChosenMods);
        ChangeOff(document, before.ModsOff, next.ModsOff);
    }

    // Mod by mod: one that another program added, or that this one never saw because it could not read the file, is none of
    // its changes and keeps its place. The order says nothing, so another order alone is no change either.
    private static void ChangeChosen(JsonObject document, IReadOnlyList<string> before, IReadOnlyList<string> next)
    {
        List<string> added = Without(next, before);
        List<string> removed = Without(before, next);
        if (added.Count == 0 && removed.Count == 0)
            return;

        JsonObject mods = ObjectIn(document, ModsKey);
        if (mods[ChosenKey] is not JsonArray chosen)
        {
            chosen = new JsonArray();
            mods[ChosenKey] = chosen;
        }
        for (int i = chosen.Count - 1; i >= 0; i--)
        {
            if (TextOf(chosen[i]) is not { } id)
                continue;
            if (removed.Contains(id))
                chosen.RemoveAt(i);
            else
                added.Remove(id);
        }
        foreach (string id in added)
        {
            JsonNode element = id;
            chosen.Add(element);
        }
    }

    private static List<string> Without(IReadOnlyList<string> ids, IReadOnlyList<string> others)
    {
        var rest = new List<string>(ids);
        foreach (string other in others)
            rest.RemoveAll(id => string.Equals(id, other, StringComparison.Ordinal));
        return rest;
    }

    private static string? TextOf(JsonNode? node)
        => node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;

    // Entry by entry: an entry that another program added is none of this one's changes.
    private static void ChangeOff(
        JsonObject document, IReadOnlyDictionary<string, ModOffRecord> before,
        IReadOnlyDictionary<string, ModOffRecord> next)
    {
        foreach (KeyValuePair<string, ModOffRecord> pair in next)
        {
            if (before.TryGetValue(pair.Key, out ModOffRecord? old) && old == pair.Value)
                continue;
            JsonObject entry = ObjectIn(ObjectIn(ObjectIn(document, ModsKey), OffKey), pair.Key);
            entry[KindKey] = pair.Value.Kind;
            entry[ReasonKey] = pair.Value.Reason;
            entry[ModVersionKey] = pair.Value.Version;
            entry[TickKey] = pair.Value.Tick;
            entry[AtKey] = pair.Value.At;
        }

        foreach (string id in before.Keys)
        {
            if (!next.ContainsKey(id) && document[ModsKey] is JsonObject mods && mods[OffKey] is JsonObject off)
                off.Remove(id);
        }
    }

    private static JsonObject ObjectIn(JsonObject owner, string key)
    {
        if (owner[key] is JsonObject found)
            return found;
        var made = new JsonObject();
        owner[key] = made;
        return made;
    }

    private static byte[] Serialize(JsonObject document)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, s_writerOptions))
            document.WriteTo(writer);
        return buffer.ToArray();
    }

    // The file that holds the text: the player may keep it elsewhere, with a link here. A link that leads nowhere yet names
    // it too.
    private static string FileBehind(string path)
    {
        if (new FileInfo(path).LinkTarget is null)
            return path;

        // Step by step: a target may go up out of a folder that is a link itself. The system then starts where that link
        // leads, and .NET would start at its name.
        const int MostLinks = 40;
        string full = Path.GetFullPath(path);
        string found = Path.GetPathRoot(full)!;
        var ahead = new Stack<string>();
        Push(full[found.Length..]);
        for (int links = 0; ahead.TryPop(out string? step);)
        {
            if (step is "." or "..")
            {
                // The system goes up only out of a folder that is there, and what ends in a dot is a folder and no file. It
                // follows no other link, so the next start would not find what is written.
                if (step == "." ? ahead.Count == 0 : !Directory.Exists(found))
                    throw new IOException($"The link '{path}' leads through '{found}' and to no file.");
                found = step == "." ? found : Path.GetDirectoryName(found) ?? found;
                continue;
            }
            string next = Path.Combine(found, step);
            if (new FileInfo(next).LinkTarget is not { } target)
            {
                found = next;
                continue;
            }
            if (++links > MostLinks)
                throw new IOException($"The links of '{path}' lead in a circle.");
            if (Path.IsPathRooted(target))
            {
                found = Path.GetPathRoot(target)!;
                target = target[found.Length..];
            }
            Push(target);
        }
        return found;

        void Push(string steps)
        {
            string[] each = steps.Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            if (Path.EndsInDirectorySeparator(steps))
                ahead.Push(".");
            for (int i = each.Length - 1; i >= 0; i--)
                ahead.Push(each[i]);
        }
    }

    // The new text goes into a file of this process first and is renamed over the old one when it is on the disk. It lies
    // beside the old one, because a rename does not reach into another file system.
    private static void Replace(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = $"{path}.{Environment.ProcessId}.tmp";
        bool renamed = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 0))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
            renamed = true;
        }
        finally
        {
            if (!renamed)
                Remove(temporary);
        }
    }

    private static void Remove(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // What stopped the write is the thing to report.
        }
    }

    private void ReadAtStart(string path)
    {
        FileState state = Load(path, out _, out PlayerSettings values, _readProblems, out string reason);
        if (state == FileState.Broken)
            _readProblems.Add($"it is damaged, so the defaults count, and it is kept as {BrokenFileName} at the next change: {reason}");
        else if (state == FileState.Unreadable)
            _readProblems.Add($"it cannot be read, so the defaults count: {reason}");

        _saved = values;
        foreach (string problem in _readProblems)
            Warn($"{path}: {problem}");
    }

    // Returns what the file holds now.
    private PlayerSettings Write(string directory, PlayerSettings next)
    {
        string path = FileBehind(Path.Combine(directory, FileName));
        FileState state = Load(path, out JsonObject? document, out _, new List<string>(), out string reason);
        if (state == FileState.Unreadable)
            throw new IOException($"'{path}' is there and cannot be read, so it is not replaced: {reason}");
        if (state == FileState.Broken)
        {
            string aside = Path.Combine(directory, BrokenFileName);
            File.Move(path, aside, overwrite: true);
            Warn($"the damaged {path} is kept as {aside}");
        }

        // Without a document there is nothing to keep, and all that is not a default goes in.
        PlayerSettings before = document is null ? new PlayerSettings() : _saved;
        document ??= new JsonObject();
        if (!document.TryGetPropertyValue(VersionKey, out JsonNode? version) || !IsVersion(version))
            document[VersionKey] = Version;
        Change(document, before, next);

        byte[] content = Serialize(document);
        Replace(path, content);
        using JsonDocument written = JsonDocument.Parse(content, s_documentOptions);
        return Values(JsonObject.Create(written.RootElement.Clone())!, new List<string>());
    }

    private void Warn(string text) => _log.Write(EngineLogLevel.Warning, LogSource, text);

    private enum FileState
    {
        Missing,
        Read,
        Broken,
        Unreadable,
    }
}
