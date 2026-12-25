using System.Runtime.InteropServices;
using DualFrontier.Runtime.Ui;

namespace DualFrontier.Runtime.Backdrop;

/// <summary>The push constants of <c>planet.frag</c> and <c>sky.frag</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PlanetConstants
{
    public const uint Size = 44;

    // Different, so that the clouds move over the ground. Each angle goes round by itself and nothing jumps.
    private const double SecondsPerTurn = 1500.0;
    private const double SecondsPerTurnOfClouds = 1240.0;

    // In units of the design: right of the texts, and cut by the right and the lower edge at 16 to 9.
    private const float DesignX = 985f;
    private const float DesignY = 432f;
    private const float DesignRadius = 425f;

    public float CentreX, CentreY, Radius, Unit;
    public float GroundCos, GroundSin, CloudCos, CloudSin;
    public uint Seed;
    public float TargetEncodes;
    public float Shrink;

    public static PlanetConstants For(uint width, uint height, uint seed, double seconds, bool targetEncodes)
    {
        UiViewport viewport = UiViewport.Fit(width, height);
        (double sin, double cos) = Math.SinCos(Angle(seconds, SecondsPerTurn));
        (double cloudSin, double cloudCos) = Math.SinCos(Angle(seconds, SecondsPerTurnOfClouds));
        return new PlanetConstants
        {
            CentreX = viewport.OffsetX + DesignX * viewport.Scale,
            CentreY = viewport.OffsetY + DesignY * viewport.Scale,
            Radius = DesignRadius * viewport.Scale,
            Unit = viewport.Scale,
            GroundCos = (float)cos,
            GroundSin = (float)sin,
            CloudCos = (float)cloudCos,
            CloudSin = (float)cloudSin,
            Seed = seed,
            TargetEncodes = targetEncodes ? 1f : 0f,
        };
    }

    private static double Angle(double seconds, double secondsPerTurn)
        => Math.IEEERemainder(seconds, secondsPerTurn) / secondsPerTurn * Math.Tau;
}
