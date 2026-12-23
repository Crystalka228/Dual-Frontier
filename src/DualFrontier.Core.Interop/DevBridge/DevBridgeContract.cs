namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// The other numbers of <c>df_devbridge.h</c>: version, limits, operation groups,
/// pause owners and pixel formats.
/// </summary>
public static class DevBridgeContract
{
    public const uint VersionMajor = 1;
    public const uint VersionMinor = 0;

    public const uint MaxPayloadBytes = 67108864;
    public const uint MaxStepTicks = 1000;

    public const uint GroupMask = 0xFF00;
    public const uint GroupNativeSim = 0x0100;
    public const uint GroupAny = 0x0200;
    public const uint GroupSim = 0x0300;
    public const uint GroupMain = 0x0400;

    public const uint PausedByBridge = 1;
    public const uint PausedByEngine = 2;

    public const uint FormatBgra8Srgb = 1;
    public const uint FormatRgba8Srgb = 2;

    /// <summary>The version as a table and the hello reply carry it.</summary>
    public static uint PackedVersion => (VersionMajor << 16) | VersionMinor;

    /// <summary>The group of an operation: its provider and its thread.</summary>
    public static uint GroupOf(DevBridgeOp op) => (uint)op & GroupMask;
}
