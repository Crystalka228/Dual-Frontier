namespace DualFrontier.Core.Interop;

/// <summary>
/// The native list of compute dispatches that wait for the compute phase of a tick. The process has one, and it names
/// the slots of <see cref="PipelineSlotInterop"/>.
/// </summary>
public static class PhaseComputeInterop
{
    /// <summary>Empties the list. The slots themselves stay as they are.</summary>
    public static void Reset() => NativeMethods.df_scheduler_phase_compute_reset();
}
