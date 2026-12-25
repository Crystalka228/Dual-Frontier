using System.Collections.Generic;

namespace DualFrontier.Application.Modding;

/// <summary>A switched-on mod that a start goes without, with the reason in words for the log and for a row.</summary>
internal sealed record LeftOutMod(ModLeftOut Mod, IReadOnlyList<SwitchObstacle> Obstacles);
