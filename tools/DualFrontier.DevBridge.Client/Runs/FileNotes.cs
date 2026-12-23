using System;
using System.Collections.Generic;
using System.IO;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>
/// The files a tool could not write, as sentences for the lines below a verdict. What was seen of the engine
/// is said first whatever becomes of a file.
/// </summary>
public sealed class FileNotes
{
    private readonly List<string> _notes = new();

    /// <summary>Runs <paramref name="write"/>; false, and a note, when the file system refuses.</summary>
    public bool Try(string what, Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Add($"{what}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Notes something that was not written, once.</summary>
    public void Add(string note)
    {
        if (!_notes.Contains(note))
        {
            _notes.Add(note);
        }
    }

    /// <summary>The notes since the last time, which are forgotten here.</summary>
    public IReadOnlyList<string> Take()
    {
        string[] notes = _notes.ToArray();
        _notes.Clear();
        return notes;
    }
}
