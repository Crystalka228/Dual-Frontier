using System.Runtime.InteropServices;
using DualFrontier.Core.Interop;

namespace DualFrontier.Runtime.Native;

/// <summary>
/// Asks for a library of the system before the first call into it, so that a missing one is refused by
/// name and with the way to install it.
/// </summary>
internal static class SystemLibrary
{
    /// <summary>Loads the library by the search a P/Invoke of this assembly uses. It stays loaded.</summary>
    /// <param name="name">The name to load it by.</param>
    /// <param name="remedy">How the player gets it.</param>
    /// <exception cref="CannotStartException">It is missing or cannot be loaded.</exception>
    public static void Require(string name, string remedy)
    {
        if (!NativeLibrary.TryLoad(name, typeof(SystemLibrary).Assembly, searchPath: null, out _))
        {
            throw new CannotStartException(
                $"this computer lacks the library {name}, or it cannot be loaded", remedy);
        }
    }
}
