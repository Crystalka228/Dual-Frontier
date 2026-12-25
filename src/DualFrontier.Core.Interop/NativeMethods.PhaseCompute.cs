using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop;

/// <summary>
/// The entry points of <c>native/DualFrontier.Core.Native/include/phase_compute.h</c> that the managed side calls.
/// </summary>
internal static partial class NativeMethods
{
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void df_scheduler_phase_compute_reset();
}
