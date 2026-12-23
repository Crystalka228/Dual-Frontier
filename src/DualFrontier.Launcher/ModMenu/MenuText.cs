namespace DualFrontier.Launcher.ModMenu;

/// <summary>
/// Every text of the engine in the mod menu. <see cref="EnglishTexts"/> and <see cref="RussianTexts"/> say what each is,
/// and <see cref="MenuTexts"/> how it is filled in.
/// </summary>
internal enum MenuText
{
    // The header and what stands around the panel.
    Title,
    Found,
    Running,
    Broken,
    Unusable,
    GamePaused,
    Tick,
    BackToGame,
    PleaseWait,
    KeyChoose,
    KeySpace,
    KeySwitch,
    KeyApply,
    KeyTab,
    KeyClose,

    // The list.
    ColumnMod,
    ColumnVersion,
    ColumnState,
    PartsOfTheGame,
    StateRunning,
    StateOff,
    StateBroken,
    StateRefused,
    StateUnreadable,
    StateRepeated,
    WillTurnOn,
    WillTurnOff,
    WillReload,

    // In place of the list.
    Waiting,
    NoMods,
    NoModsAdvice,
    DiskFailure,
    DiskFailureAdvice,

    // The buttons.
    Cancel,
    Close,
    Apply,
    Keep,
    TurnOffTogether,
    TryAgain,

    // The footer: what Apply will do, with the names or, when they are too long, with their number.
    NothingChanges,
    HowToAdd,
    On,
    Off,
    OffBroken,
    Reload,
    OnCount,
    OffCount,
    OffBrokenCount,
    ReloadCount,
    OnTogether,
    SeeTheReason,
    OthersNeedIt,
    OthersNeedItCount,
    TurnOffAll,
    ChoiceLasts,
    Refused,
    RefusedAdvice,

    // The steps of a commit, with the name of the mod.
    StepUnloading,
    StepMemory,
    StepLoading,
    StepChecking,
    StepStarting,
    StepScheduling,
    StepSeeding,
    DoneOf,

    // The facts about a mod.
    Author,
    AuthorUnknown,
    ForEngine,
    Needs,
    NeededBy,
    None,
    Absent,
    Optional,
    Kind,
    Library,
    Faults,
    FaultsLast,
    Folder,
    Folders,
    Or,
    And,

    // Why a mod cannot be switched, and what the player can do.
    WhyNotOn,
    WhyNotOff,
    PartOfTheGame,
    SharedBase,
    NeedsRestart,
    BackAfterRestart,
    LeavesAtFault,
    NeedsAbsentMod,
    NeedsLockedMod,
    NeedsOtherVersion,
    ForOtherEngine,
    IsOtherVersion,
    IsInACircle,
    ChangesTheSame,
    AsksTooMuch,
    LibraryThatRuns,
    NeededByLocked,
    IsRepeated,
    IsGone,

    // The fault of a mod.
    StoppedAt,
    WasStoppedAt,
    BrokeInUpdate,
    BrokeInHandler,
    BrokeElsewhere,
    BrokeOutside,
    GoesOnWithout,
    OthersMayFail,
    StartAnew,

    // Why a mod was refused, and what the player can do.
    NotTurnedOn,
    RefusedVersion,
    RefusedFile,
    RefusedThrew,
    RefusedConflict,
    RefusedConflictWithGame,
    RefusedCycle,
    RefusedData,
    RefusedMod,

    // Remarks about a mod that did not stop it.
    Notes,
    NoteOptional,
    NoteTypes,
    NoteUnload,
    NoteMemory,

    // A folder that holds no mod the game can load.
    CannotBeRead,
    CannotBeReadAdvice,
    SeveralTimes,
    SeveralTimesAdvice,

    // Over the running game: what a commit has done, and that a mod broke.
    DoneOn,
    DoneOff,
    DoneOffBroken,
    DoneReload,
    HasStopped,
    ModsHaveStopped,
    ShowsWhy,
}
