using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;
namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>
/// One process, named by its number and its start time. A number is used again after its process
/// ends, so a tool signals only a process whose start time it read when it started it.
/// </summary>
public readonly record struct ProcessIdentity(int Pid, ulong StartTime)
{
    /// <summary>The process that has the number now, or null when there is none.</summary>
    public static ProcessIdentity? Of(int pid)
        => Read(pid) is (_, ulong startTime) ? new ProcessIdentity(pid, startTime) : null;

    /// <summary>This process still runs: the number, the start time, and not a zombie.</summary>
    [JsonIgnore]
    public bool IsAlive => Read(Pid) is (char state, ulong startTime) && startTime == StartTime && state is not ('Z' or 'X');

    /// <summary>Ends it at once; does nothing to any other process.</summary>
    public void Kill()
    {
        if (!IsAlive)
        {
            return;
        }

        try
        {
            using Process process = Process.GetProcessById(Pid);
            process.Kill();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // It ended meanwhile.
        }
    }

    public override string ToString() => $"{Pid}@{StartTime}";

    private static (char State, ulong StartTime)? Read(int pid)
    {
        string stat;
        try
        {
            stat = File.ReadAllText($"/proc/{pid}/stat");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        // The command name is in parentheses and may hold anything, so the fields are counted after it.
        string[] fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
        return fields.Length > 19
            && ulong.TryParse(fields[19], NumberStyles.None, CultureInfo.InvariantCulture, out ulong startTime)
            ? (fields[0][0], startTime)
            : null;
    }
}
