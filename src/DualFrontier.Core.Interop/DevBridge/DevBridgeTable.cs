using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_table</c>: a provider as one context and one function. A managed
/// provider points <see cref="Call"/> at a static method with
/// <see cref="UnmanagedCallersOnlyAttribute"/> and lets no exception out of it
/// (IDENTITY_AND_ABI_CONTRACT section 3.4, no-exception law).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct DevBridgeTable
{
    public uint StructSize;
    public uint Version;
    public void* Ctx;
    public delegate* unmanaged[Cdecl]<void*, uint, void*, uint, void*, uint, uint*, int> Call;
}
