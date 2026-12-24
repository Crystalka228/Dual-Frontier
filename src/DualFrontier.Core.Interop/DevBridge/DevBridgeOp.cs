namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// The operations of the development bridge, <c>DF_DEVBRIDGE_OP_*</c> of
/// <c>native/DualFrontier.Core.Native/include/df_devbridge.h</c>. The header says
/// what each one takes, answers and may return, and on which thread it runs.
/// </summary>
public enum DevBridgeOp : uint
{
    WorldEntityCount = 0x0101,
    WorldComponentTypes = 0x0102,
    WorldEntitiesWith = 0x0103,
    WorldComponentBytes = 0x0104,
    WorldFields = 0x0105,

    Hello = 0x0201,
    Status = 0x0202,
    LogTail = 0x0203,

    SimState = 0x0301,
    SimPause = 0x0302,
    SimResume = 0x0303,
    SimStep = 0x0304,
    ComponentRead = 0x0305,
    EntityQuery = 0x0306,
    ComponentList = 0x0307,

    FrameCapture = 0x0401,
    CameraGet = 0x0402,
    CameraSet = 0x0403,
    Quit = 0x0404,
    InputKey = 0x0405,
    InputMouse = 0x0406,
}
