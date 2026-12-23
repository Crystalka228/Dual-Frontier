using System.Collections.Generic;
namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>
/// Part of the entities that hold a component; <c>Total</c> counts them all and is more than the list when
/// a limit cut it.
/// </summary>
public sealed record EntityPage(uint Total, IReadOnlyList<EntityRef> Entities);
