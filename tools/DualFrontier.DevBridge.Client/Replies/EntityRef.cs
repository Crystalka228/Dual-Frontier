using System.Globalization;
namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>One entity: its index and version, written <c>index:version</c>.</summary>
public readonly record struct EntityRef(uint Index, uint Version)
{
    /// <summary>The form of the contract: the index low, the version high.</summary>
    public ulong Packed => ((ulong)Version << 32) | Index;

    public static EntityRef FromPacked(ulong packed) => new((uint)packed, (uint)(packed >> 32));

    /// <summary>Reads <c>index:version</c>, or the packed number.</summary>
    public static bool TryParse(string text, out EntityRef entity)
    {
        entity = default;
        int colon = text.IndexOf(':');
        if (colon < 0)
        {
            if (!ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong packed))
            {
                return false;
            }

            entity = FromPacked(packed);
            return true;
        }

        if (!uint.TryParse(text.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out uint index)
            || !uint.TryParse(text.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out uint version))
        {
            return false;
        }

        entity = new EntityRef(index, version);
        return true;
    }

    /// <summary>The same for a text that has to be an entity.</summary>
    /// <exception cref="UsageException">It is none.</exception>
    public static EntityRef Parse(string text)
        => TryParse(text, out EntityRef entity)
            ? entity
            : throw new UsageException($"an entity is index:version or its number, not \"{text}\"");

    public override string ToString() => $"{Index}:{Version}";
}
