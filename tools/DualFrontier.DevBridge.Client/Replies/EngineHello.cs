namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>Who is behind the socket.</summary>
public sealed record EngineHello(uint ContractVersion, uint AbiVersion, uint ProcessId, bool HasNativeProvider)
{
    public string Contract => $"{ContractVersion >> 16}.{ContractVersion & 0xFFFF}";
}
