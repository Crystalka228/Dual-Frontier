using System;
using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop;

/// <summary>Asks the system why it does not load a library, for a refusal that has to name the reason.</summary>
public static class LibraryLoad
{
    /// <summary>
    /// The reason in one line, or null when the library loads. One name or path is asked for and not the
    /// row of names a P/Invoke tries, whose failures would hide the one that counts.
    /// </summary>
    /// <param name="library">
    /// A name, or the path of a file. On Linux the reason begins with what could not be opened: the name
    /// itself when there is no such library, a path when the file is unfit, and another name when something
    /// the library needs is absent.
    /// </param>
    public static string? WhyNot(string library)
    {
        try
        {
            NativeLibrary.Load(library);
            return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            // On Linux the first line is advice to a developer, and the words of the system follow.
            string[] lines = ex.Message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return lines.Length > 1 ? lines[1] : lines[0];
        }
    }
}
