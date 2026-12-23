using System;
using System.Collections.Generic;
using System.IO;

namespace DualFrontier.Core.Interop;

/// <summary>
/// The one rule by which the game finds its own files: from the directory of the program upwards. The
/// working directory plays no part, because it belongs to whoever starts the game.
/// </summary>
public static class ProgramDirectory
{
    /// <summary>
    /// The first directory, from that of the program upwards, that holds <paramref name="marker"/>; null
    /// when none does.
    /// </summary>
    /// <param name="marker">A path relative to the directory that is looked for.</param>
    /// <param name="exists"><see cref="File.Exists"/> or <see cref="Directory.Exists"/>.</param>
    /// <param name="places">Every path that was looked at, in order.</param>
    /// <param name="from">Where to begin instead of the directory of the program.</param>
    public static string? FindUpwards(
        string marker, Func<string, bool> exists, out IReadOnlyList<string> places, string? from = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(marker);
        ArgumentNullException.ThrowIfNull(exists);

        var looked = new List<string>();
        places = looked;
        for (DirectoryInfo? directory = new(from ?? AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, marker);
            looked.Add(candidate);
            if (exists(candidate))
                return directory.FullName;
        }
        return null;
    }
}
