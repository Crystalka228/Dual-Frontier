using System;
using System.Diagnostics.CodeAnalysis;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// Opens the native provider of the development bridge.
/// </summary>
public static unsafe class DevBridgeNative
{
    internal delegate int NativeTable(IntPtr world, DevBridgeTable* outTable);

    /// <summary>
    /// <c>df_abi_version</c> of the loaded library, for the hello reply. It is here because a call
    /// into the library may be declared in this assembly only (К-L2).
    /// </summary>
    public static uint LibraryAbiVersion => (uint)NativeMethods.df_abi_version();

    /// <summary>
    /// Whether the loaded library has the native provider. No world is needed to ask: without one the export
    /// refuses, and only a library that lacks it throws.
    /// </summary>
    public static bool LibraryHasTheNativeProvider()
    {
        try
        {
            _ = DevBridgeNativeMethods.df_devbridge_native_table(IntPtr.Zero, null);
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// The native provider over <paramref name="world"/>, or false when the loaded
    /// library was built without it. That is no fault: the ABI version is the same
    /// with and without the bridge (IDENTITY_AND_ABI_CONTRACT section 3.1,
    /// versioning and negotiation), so the missing symbol is the only sign.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The world is disposed.</exception>
    /// <exception cref="InvalidOperationException">The library refused the table.</exception>
    public static bool TryOpen(
        NativeWorld world, [NotNullWhen(true)] out DevBridgeProvider? provider)
        => TryOpen(world, DevBridgeNativeMethods.df_devbridge_native_table, out provider);

    // The native call arrives as a delegate so that a test can put a library
    // without the symbol behind it.
    internal static bool TryOpen(
        NativeWorld world, NativeTable nativeTable, [NotNullWhen(true)] out DevBridgeProvider? provider)
    {
        ArgumentNullException.ThrowIfNull(world);
        ObjectDisposedException.ThrowIf(world.HandleForInternalUse == IntPtr.Zero, world);

        DevBridgeTable table = default;
        table.StructSize = (uint)sizeof(DevBridgeTable);
        int status;
        try
        {
            status = nativeTable(world.HandleForInternalUse, &table);
        }
        catch (EntryPointNotFoundException)
        {
            provider = null;
            return false;
        }

        if (status != (int)DevBridgeStatus.Ok)
        {
            throw new InvalidOperationException(
                $"df_devbridge_native_table returned {(DevBridgeStatus)status}. The native library " +
                "and the managed assemblies are built from different sources.");
        }

        provider = new DevBridgeProvider(table, world);
        return true;
    }
}
