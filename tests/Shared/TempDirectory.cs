using System;
using System.IO;

namespace DualFrontier.Tests.Shared;

/// <summary>
/// A directory of one test, removed with everything in it. The name is short, because the path of a socket has
/// to fit into about a hundred characters, and begins with <c>df-</c>, by which one that a killed run left
/// behind is found.
/// </summary>
internal sealed class TempDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("df-").FullName;

    /// <summary>The path of <paramref name="name"/> in this directory; nothing is made there.</summary>
    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A throw from here would take the place of the failure of the test.
        }
    }
}
