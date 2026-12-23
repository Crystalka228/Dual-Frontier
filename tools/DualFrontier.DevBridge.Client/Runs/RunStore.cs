using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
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
        catch (IOException) when (File.Exists(Path.Combine(Directory, "start.lock")))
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

    /// <summary>Writes the run, together with what another command has written of the same run meanwhile.</summary>
    public void Save(KeptRun state)
    {
        using FileStream alone = LockWrites();
        try
        {
            if (Load() is KeptRun written && written.RunDirectory == state.RunDirectory)
            {
                state.TakeOver(written);
            }
        }
        catch (UsageException)
        {
            // What cannot be read is replaced.
        }

        string partial = File_ + ".partial";
        File.WriteAllText(partial, JsonSerializer.Serialize(state));
        File.Move(partial, File_, overwrite: true);
    }

    public void Clear() => File.Delete(File_);

    // A write is short, so a lock that stays is an error of the file system like any other.
    private FileStream LockWrites()
    {
        string path = Path.Combine(Directory, "engine.lock");
        Stopwatch clock = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (clock.Elapsed < TimeSpan.FromSeconds(5) && File.Exists(path))
            {
                Thread.Sleep(10);
            }
        }
    }

    /// <summary>
    /// A new, private run directory; the oldest beyond the last runs are removed. One whose engine or display
    /// still lives stays: a server keeps its run under the same directory and names it nowhere else. The
    /// caller holds <see cref="LockStarts"/>, so that no run is between its directory and its processes.
    /// </summary>
    public string NewRun()
    {
        string runs = Path.Combine(Directory, "runs");
        PrivateDirectory.Create(runs);
        foreach (string old in System.IO.Directory.GetDirectories(runs)
                     .OrderByDescending(System.IO.Directory.GetCreationTimeUtc)
                     .Skip(RunsKept - 1)
                     .Where(run => !Lives(run)))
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

    private static bool Lives(string run)
    {
        KeeperRecord record = KeeperRecord.Read(Path.Combine(run, KeeperRecord.FileName));
        return record.Engine is { IsAlive: true } || record.Display is { IsAlive: true };
    }
}
