namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// The <c>df_status</c> codes a bridge operation returns. Negative: a mistake of
/// the caller; positive: a condition of the moment (IDENTITY_AND_ABI_CONTRACT
/// section 4, error contract).
/// </summary>
public enum DevBridgeStatus
{
    Ok = 0,

    ErrInvalidHandle = -1,
    ErrSizeMismatch = -3,
    ErrUnsupported = -7,
    ErrInvalidArgument = -8,
    ErrInvalidState = -9,

    CondNotFound = 1,
    CondBufferTooSmall = 3,
    CondPending = 5,
    CondBusy = 7,

    FailProvider = 100,
}
