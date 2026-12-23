using System;
using System.Runtime.InteropServices;
using Xunit;

namespace DualFrontier.Core.Interop.Tests.DevBridge;

/// <summary>
/// A test that needs a native library built with the CMake option
/// <c>DF_DEVBRIDGE</c>; skipped with the normal one.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class BridgeLibraryFactAttribute : FactAttribute
{
    public BridgeLibraryFactAttribute()
    {
        if (!BuiltIn) Skip = "the native library is built without DF_DEVBRIDGE";
    }

    // Asks the loader and not the binding under test.
    public static bool BuiltIn { get; } =
        NativeLibrary.TryLoad(
            NativeMethods.DllName, typeof(NativeMethods).Assembly, null, out IntPtr library) &&
        NativeLibrary.TryGetExport(library, "df_devbridge_native_table", out _);
}
