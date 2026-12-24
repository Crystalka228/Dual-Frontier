using System;
using System.Security.Cryptography;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Which files a mod was loaded from. A mod runs from memory, so the files may be others by now; whoever compares
/// them hashes what lies there with <see cref="HashOf"/>.
/// </summary>
/// <param name="AssemblyPath">The full path of the assembly.</param>
/// <param name="AssemblyHash">The hash of the bytes that were loaded.</param>
/// <param name="ManifestPath">The full path of the manifest.</param>
/// <param name="ManifestHash">The hash of the bytes that were parsed.</param>
internal sealed record ModFileStamp(string AssemblyPath, string AssemblyHash, string ManifestPath, string ManifestHash)
{
    /// <summary>The SHA-256 of a file, in hexadecimal digits.</summary>
    internal static string HashOf(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
