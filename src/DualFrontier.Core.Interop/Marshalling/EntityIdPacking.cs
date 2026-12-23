using DualFrontier.Contracts.Core;

namespace DualFrontier.Core.Interop.Marshalling;

/// <summary>
/// Packing between <see cref="EntityId"/> and the <c>ulong</c> of the C ABI (<c>df_capi.h</c>), which the
/// development bridge uses on its socket as well: the version in the high 32 bits, the index in the low
/// ones. Both are signed; the casts through <c>uint</c> keep the bits of a negative value.
/// </summary>
internal static class EntityIdPacking
{
    internal static ulong Pack(EntityId id)
    {
        ulong lo = (uint)id.Index;
        ulong hi = (uint)id.Version;
        return (hi << 32) | lo;
    }

    internal static EntityId Unpack(ulong packed)
    {
        int index = (int)(packed & 0xFFFFFFFFu);
        int version = (int)((packed >> 32) & 0xFFFFFFFFu);
        return new EntityId(index, version);
    }
}
