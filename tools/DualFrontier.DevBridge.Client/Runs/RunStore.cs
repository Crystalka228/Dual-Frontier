using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using DualFrontier.DevBridge.Client.Engine;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>
/// The private state directory of the tools: <c>engine.json</c> names the run that is kept between calls,
/// and <c>runs/</c> keeps the logs and pictures of the last runs.
/// </summary>
public sealed class RunStore
{
    /// <summary>The environment variable that names the state directory.</summary>
    public const string DirectoryVariable = "DF_DEVBRIDGE_STATE";

    private const int RunsKept = 10;

    private const UnixFileMode OthersWrite = UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;

    /// <summary>
    /// An existing directory is left as it is, and refused when others may write into it; a new one is
    /// private.
    /// </summary>
    public RunStore(string directory)
    {
        Directory = Path.GetFullPath(directory);
        if (!System.IO.Directory.Exists(Directory))
        {
            PrivateDirectory.Create(Directory);
        }
        else if ((File.GetUnixFileMode(Directory) & OthersWrite) != 0)
        {
            throw new UsageException($"others may write into {Directory}; choose a private state directory");
        }
    }

    public string Directory { get; }

    /// <summary>
    /// What <see cref="DirectoryVariable"/> names, else a directory of this tool under
    /// <c>XDG_RUNTIME_DIR</c>, else under <c>~/.cache</c>.
    /// </summary>
    public static string DefaultDirectory()
    {
        string? state = Environment.GetEnvironmentVariable(DirectoryVariable);
        if (!string.IsNullOrEmpty(state))
        {
            return state;
        }

        string? runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        return !string.IsNullOrEmpty(runtime)
            ? Path.Combine(runtime, "df-devbridge")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "df-devbridge");
    }

    private string File_ => Path.Combine(Directory, "engine.json");

    /// <summary>Held while a run is being started.</summary>
    public FileStream LockStarts()
    {
        try
        {
            return new FileStream(
                Path.Combine(Directory, "start.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new UsageException("another `start` is going on; wait for it");
        }
    }

    public KeptRun? Load()
    {
        if (!File.Exists(File_))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<KeptRun>(File.ReadAllText(File_))
                ?? throw new UsageException($"{File_} is empty; remove it");
        }
        catch (JsonException ex)
        {
            throw new UsageException($"{File_} cannot be read ({ex.Message}); remove it");
        }
    }

    public void Save(KeptRun state)
    {
        string partial = File_ + ".partial";
        File.WriteAllText(partial, JsonSerializer.Serialize(state));
        File.Move(partial, File_, overwrite: true);
    }

    public void Clear() => File.Delete(File_);

    /// <summary>A new, private run directory; the oldest beyond the last runs are removed.</summary>
    public string NewRun()
    {
        string runs = Path.Combine(Directory, "runs");
        PrivateDirectory.Create(runs);
        foreach (string old in System.IO.Directory.GetDirectories(runs)
                     .OrderByDescending(System.IO.Directory.GetCreationTimeUtc)
                     .Skip(RunsKept - 1))
        {
            try
            {
                System.IO.Directory.Delete(old, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Kept; it is tried again at the next start.
            }
        }

        string run = Path.Combine(runs, $"{DateTime.Now:MMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}");
        PrivateDirectory.Create(run);
        return run;
    }
}
