using System;
using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// The one export of the native bridge provider. Only a library built with the
/// CMake option <c>DF_DEVBRIDGE</c> has it; call it through
/// <see cref="DevBridgeNative"/>, which tells its absence from a failure.
/// </summary>
internal static unsafe class DevBridgeNativeMethods
{
    [DllImport(NativeMethods.DllName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int df_devbridge_native_table(IntPtr world, DevBridgeTable* outTable);
}
