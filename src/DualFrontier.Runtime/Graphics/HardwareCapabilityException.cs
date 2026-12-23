using DualFrontier.Core.Interop;

namespace DualFrontier.Runtime.Graphics;

/// <summary>The graphics device is below the hardware tier of K-L19.</summary>
public sealed class HardwareCapabilityException : CannotStartException
{
    public HardwareCapabilityException(string missing, string remedy) : base(missing, remedy) { }
}
