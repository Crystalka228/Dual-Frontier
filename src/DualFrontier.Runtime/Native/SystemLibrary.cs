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
    /// <param name="remedy">How the player gets it when it is not there.</param>
    /// <exception cref="CannotStartException">It is missing, or this system cannot load it.</exception>
    public static void Require(string name, string remedy)
    {
        if (NativeLibrary.TryLoad(name, typeof(SystemLibrary).Assembly, searchPath: null, out _)
            || LibraryLoad.WhyNot(name) is not { } reason)
        {
            return;
        }

        throw Refusal(name, reason, remedy);
    }

    // The system names what it could not open: the library by the bare name it was asked for when there is
    // none, by its path when the file is unfit, and otherwise something the library needs.
    internal static CannotStartException Refusal(string name, string reason, string remedy)
        => reason.StartsWith(name + ":", StringComparison.Ordinal)
            ? new CannotStartException($"this computer lacks the library {name}", remedy)
            : new CannotStartException(
                $"this system cannot load the library {name} ({reason})",
                "update your system, or install the library again");
}
