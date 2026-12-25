using System;

namespace DualFrontier.Application.Modding;

/// <summary>
/// What the look for a newer version of a mod asks of the disk (<see cref="DiskVersions"/>), so that a test can say
/// what lies there and count the questions.
/// </summary>
internal interface IModFiles
{
    /// <summary>The length of a file and when it was last written; null when the file is not there.</summary>
    (long Length, DateTime WrittenUtc)? Look(string path);

    /// <summary>The hash of a file as <see cref="ModFileStamp.HashOf"/> gives it; null when it cannot be read now.</summary>
    string? Hash(string path);
}
