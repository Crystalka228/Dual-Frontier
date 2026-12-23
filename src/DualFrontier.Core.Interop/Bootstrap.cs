using System;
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
    /// The library has another ABI major or no version entry point, or the
    /// native bootstrap failed and rolled itself back.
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
            throw new BootstrapFailedException(
                "df_engine_bootstrap returned null. Native side performed " +
                "full rollback. See native logs (when implemented) for the " +
                "specific task that failed.");
        }

        // The registry needs the handle and must be bound before any caller sees
        // the world.
        ComponentTypeRegistry? registry =
            useRegistry ? new ComponentTypeRegistry(handle) : null;

        return NativeWorld.AdoptBootstrappedHandle(handle, registry);
    }

    internal static void RequireCompatibleAbi(Func<int> abiVersion)
    {
        int packed;
        try
        {
            packed = abiVersion();
        }
        catch (EntryPointNotFoundException ex)
        {
            throw new BootstrapFailedException(
                $"{NativeMethods.DllName} has no df_abi_version entry point: the native library " +
                $"is older than this build, which needs ABI {AbiMajor}.x. Rebuild it from " +
                "native/DualFrontier.Core.Native.",
                ex);
        }

        int major = packed >> 16;
        if (major != AbiMajor)
        {
            throw new BootstrapFailedException(
                $"{NativeMethods.DllName} speaks ABI {major}.{packed & 0xFFFF} and this build " +
                $"needs ABI {AbiMajor}.x. Rebuild the native library from the same source as " +
                "the managed assemblies.");
        }
    }
}

/// <summary>
/// Thrown when native engine bootstrap fails or the library is refused before
/// it starts. No native state is left to clean up.
/// </summary>
public sealed class BootstrapFailedException : Exception
{
    public BootstrapFailedException(string message) : base(message) { }
    public BootstrapFailedException(string message, Exception inner)
        : base(message, inner) { }
}
