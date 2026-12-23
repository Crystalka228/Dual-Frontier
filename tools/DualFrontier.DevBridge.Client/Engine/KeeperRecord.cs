using System;
using System.Globalization;
using System.IO;
namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>What the keeper of a run has written about its processes so far.</summary>
internal sealed record KeeperRecord(
    ProcessIdentity? Display,
    string? DisplayNumber,
    bool DisplayFailed,
    ProcessIdentity? Engine,
    int? ExitCode,
    bool Done)
{
    public const string FileName = "record";

    public static KeeperRecord Empty { get; } = new(null, null, false, null, null, false);

    /// <summary>What the file says; nothing when there is no file or it cannot be read.</summary>
    public static KeeperRecord Read(string path)
    {
        KeeperRecord record = Empty;
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return record;
        }

        // The last line may be half written; only whole lines count.
        foreach (string line in text[..(text.LastIndexOf('\n') + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            record = words[0] switch
            {
                "display" => record with { Display = IdentityOf(words) },
                "display-failed" => record with { DisplayFailed = true },
                "number" => record with { DisplayNumber = words[1] },
                "engine" => record with { Engine = IdentityOf(words) },
                "exit" => record with { ExitCode = int.Parse(words[1], CultureInfo.InvariantCulture) },
                "done" => record with { Done = true },
                _ => record,
            };
        }

        return record;
    }

    /// <summary>This record, with <paramref name="earlier"/> for what it does not name.</summary>
    public KeeperRecord Over(KeeperRecord earlier) => new(
        Display ?? earlier.Display,
        DisplayNumber ?? earlier.DisplayNumber,
        DisplayFailed || earlier.DisplayFailed,
        Engine ?? earlier.Engine,
        ExitCode ?? earlier.ExitCode,
        Done || earlier.Done);

    // Without a start time the process had ended before the keeper could read it.
    private static ProcessIdentity? IdentityOf(string[] words)
        => words.Length == 3
            ? new ProcessIdentity(
                int.Parse(words[1], CultureInfo.InvariantCulture), ulong.Parse(words[2], CultureInfo.InvariantCulture))
            : null;
}
