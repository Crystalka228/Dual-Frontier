using System;
using System.IO;
using DualFrontier.Core.Interop.Marshalling;

namespace DualFrontier.Core.Interop;

/// <summary>
/// The engine's way into the native kernel: checks that the loaded library
/// speaks this build's ABI, runs the native bootstrap graph (K-L5) and returns a
/// ready <see cref="NativeWorld"/>. It either returns a fully initialised world
/// or throws <see cref="BootstrapFailedException"/>.
/// </summary>
public static class Bootstrap
{
    // A library of another MAJOR is refused (IDENTITY_AND_ABI_CONTRACT section
    // 3.1, versioning and negotiation). This side needs no entry point added
    // after MINOR 0; calling a later one requires a MINOR check here.
    private const int AbiMajor = 1;

    private const string BuildAgain =
        "build native/DualFrontier.Core.Native, then the solution (README.md, Build and run)";

    /// <summary>
    /// Performs native engine bootstrap and returns a ready
    /// <see cref="NativeWorld"/>.
    /// </summary>
    /// <param name="useRegistry">
    /// True (the production path) binds a <see cref="ComponentTypeRegistry"/> to
    /// the new world, so component type ids are sequential (K-L4). False leaves
    /// the world on hash-derived ids; tests use it to drive a registry of their
    /// own over the same handle.
    /// </param>
    /// <returns>
    /// The bootstrapped world. With a registry, <see cref="NativeWorld.Registry"/>
    /// is empty: every component type is registered later by the mod that owns
    /// it, and the engine names none.
    /// </returns>
    /// <exception cref="BootstrapFailedException">
    /// The library is missing, cannot be loaded, has another ABI major or no
    /// version entry point, or the native bootstrap failed and rolled itself back.
    /// </exception>
    public static NativeWorld Run(bool useRegistry = true)
        => RunAgainst(useRegistry, NativeMethods.df_abi_version, NativeMethods.df_engine_bootstrap);

    // The native calls arrive as delegates so a test can put a stale library
    // behind them and observe the order.
    internal static NativeWorld RunAgainst(bool useRegistry, Func<int> abiVersion, Func<IntPtr> engineBootstrap)
    {
        RequireCompatibleAbi(abiVersion);

        IntPtr handle = engineBootstrap();
        if (handle == IntPtr.Zero)
        {
            // The library says no more than this. What its bootstrap needs from the
            // system is memory and threads.
            throw new BootstrapFailedException(
                "the native library of the game could not set itself up (df_engine_bootstrap returned null)",
                "close other programs to free memory and start the game again");
        }

        // The registry needs the handle and must be bound before any caller sees
        // the world.
        ComponentTypeRegistry? registry =
            useRegistry ? new ComponentTypeRegistry(handle) : null;

        return NativeWorld.AdoptBootstrappedHandle(handle, registry);
    }

    // Where the build and the distribution put it.
    private static string LibraryFile => Path.Combine(
        AppContext.BaseDirectory, NativeMethods.DllName + (OperatingSystem.IsWindows() ? ".dll" : ".so"));

    /// <summary>
    /// Tells a file that is not there from one that this system cannot load. A new copy of the game helps
    /// against the first only: the second is mostly a system older than the one the game was built on.
    /// </summary>
    internal static BootstrapFailedException LibraryNotLoaded(string file, Exception cause)
        => File.Exists(file)
            ? new BootstrapFailedException(
                $"this system cannot load the native library of the game, {Path.GetFileName(file)} " +
                $"({LibraryLoad.WhyNot(file) ?? cause.Message})",
                "update your system; if the reason names a damaged file, unpack the game again", BuildAgain, cause)
            : new BootstrapFailedException(
                $"the game is incomplete: its native library {Path.GetFileName(file)} is missing",
                CannotStartException.UnpackAgain, BuildAgain, cause);

    internal static void RequireCompatibleAbi(Func<int> abiVersion)
    {
        int packed;
        try
        {
            packed = abiVersion();
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            throw LibraryNotLoaded(LibraryFile, ex);
        }
        catch (EntryPointNotFoundException ex)
        {
            throw new BootstrapFailedException(
                $"the game is damaged: its native library {NativeMethods.DllName} is older than the program, " +
                $"which needs ABI {AbiMajor}.x (it has no df_abi_version)",
                CannotStartException.UnpackAgain, BuildAgain, ex);
        }

        int major = packed >> 16;
        if (major != AbiMajor)
        {
            throw new BootstrapFailedException(
                $"the game is damaged: its native library {NativeMethods.DllName} speaks " +
                $"ABI {major}.{packed & 0xFFFF} and the program needs ABI {AbiMajor}.x",
                CannotStartException.UnpackAgain, BuildAgain);
        }
    }
}
