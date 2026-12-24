using System.Collections.Generic;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>What the menu says in English. The forms of <see cref="MenuTexts.Counted"/> are one and many.</summary>
internal static class EnglishTexts
{
    public static readonly IReadOnlyDictionary<MenuText, string> Table = new Dictionary<MenuText, string>
    {
        // The header and what stands around the panel.
        [MenuText.Title] = "Mods",
        [MenuText.Found] = "{0} mod found|{0} mods found",
        [MenuText.Running] = "{0} running|{0} running",
        [MenuText.Broken] = "{0} at fault|{0} at fault",
        [MenuText.Unusable] = "{0} cannot be loaded|{0} cannot be loaded",
        [MenuText.GamePaused] = "Game paused",
        [MenuText.Tick] = "Tick {0}",
        [MenuText.BackToGame] = "back to the game",
        [MenuText.PleaseWait] = "The mods are changing, please wait",
        [MenuText.KeyChoose] = "choose",
        [MenuText.KeySpace] = "Space",
        [MenuText.KeySwitch] = "switch on or off",
        [MenuText.KeyApply] = "apply",
        [MenuText.KeyTab] = "to the buttons",
        [MenuText.KeyClose] = "close",
        [MenuText.KeyKeep] = "keep",
        [MenuText.KeyTurnOffTogether] = "turn off together",

        // The list.
        [MenuText.ColumnMod] = "Mod",
        [MenuText.ColumnVersion] = "Version",
        [MenuText.ColumnState] = "State",
        [MenuText.PartsOfTheGame] = "Parts of the game",
        [MenuText.StateRunning] = "running",
        [MenuText.StateOff] = "off",
        [MenuText.StateBroken] = "fault",
        [MenuText.StateRefused] = "refused",
        [MenuText.StateUnreadable] = "unreadable",
        [MenuText.StateRepeated] = "several times",
        [MenuText.WillTurnOn] = "will turn on",
        [MenuText.WillTurnOff] = "will turn off",
        [MenuText.WillReload] = "will restart",

        // In place of the list.
        [MenuText.Waiting] = "The game is coming to a stop…",
        [MenuText.NoMods] = "There are no mods",
        [MenuText.NoModsAdvice] = "Put the folder of a mod into the folder mods beside the game and open this window again.",
        [MenuText.DiskFailure] = "The folder of the mods cannot be read",
        [MenuText.DiskFailureAdvice] = "Check that the folder mods beside the game is there and that you may open it, then try again.",

        // The buttons.
        [MenuText.Cancel] = "Cancel",
        [MenuText.Close] = "Close",
        [MenuText.Apply] = "Apply",
        [MenuText.Keep] = "Keep",
        [MenuText.TurnOffTogether] = "Turn off together",
        [MenuText.TryAgain] = "Try again",

        // The footer: what Apply will do, with the names or, when they are too long, with their number.
        [MenuText.NothingChanges] = "Nothing will change",
        [MenuText.HowToAdd] = "To add a mod, put its folder into the folder mods beside the game and open this window again.",
        [MenuText.On] = "Will turn on: {1}|Will turn on: {1}",
        [MenuText.Off] = "Will turn off: {1}|Will turn off: {1}",
        [MenuText.OffBroken] = "At fault, will turn off: {1}|At fault, will turn off: {1}",
        [MenuText.Reload] = "Will restart: {1}|Will restart: {1}",
        [MenuText.OnCount] = "On: {0} mod|On: {0} mods",
        [MenuText.OffCount] = "Off: {0} mod|Off: {0} mods",
        [MenuText.OffBrokenCount] = "Off because of a fault: {0} mod|Off because of a fault: {0} mods",
        [MenuText.ReloadCount] = "Restart: {0} mod|Restart: {0} mods",
        [MenuText.OnTogether] = "{1} needs {2}, so it turns on too.|{1} needs {2}, so they turn on too.",
        [MenuText.SeeTheReason] = "This mod cannot be switched. The reason is on the right.",
        [MenuText.OthersNeedIt] = "{2} needs {1}.|{2} need {1}.",
        [MenuText.OthersNeedItCount] = "{0} mod needs {1}.|{0} mods need {1}.",
        [MenuText.TurnOffAll] = "Turn them off together?",
        [MenuText.ChoiceLasts] = "The choice lasts until the game is closed.",
        [MenuText.Refused] = "The changes were not accepted",
        [MenuText.RefusedInPart] = "Not all changes were accepted",
        [MenuText.AlreadyOff] = "Already turned off: {1}|Already turned off: {1}",
        [MenuText.AlreadyOffCount] = "Already turned off: {0} mod|Already turned off: {0} mods",
        [MenuText.RefusedAdvice] = "Turn off the refused mods and apply again, or press Esc to go back to the game.",

        // The steps of a commit, with the name of the mod.
        [MenuText.StepUnloading] = "Turning off {0}",
        [MenuText.StepMemory] = "Waiting until {0} is gone",
        [MenuText.StepLoading] = "Loading {0}",
        [MenuText.StepChecking] = "Checking that the mods fit together",
        [MenuText.StepStarting] = "Starting {0}",
        [MenuText.StepScheduling] = "Putting the mods into the game",
        [MenuText.StepSeeding] = "{0} adds its own to the world",
        [MenuText.DoneOf] = "{0} of {1}",

        // The facts about a mod.
        [MenuText.Author] = "Author",
        [MenuText.AuthorUnknown] = "not given",
        [MenuText.ForEngine] = "For engine",
        [MenuText.Needs] = "Needs mods",
        [MenuText.NeededBy] = "Needed by",
        [MenuText.None] = "none",
        [MenuText.Absent] = "{0} (not there)",
        [MenuText.Optional] = "{0} (optional)",
        [MenuText.Kind] = "Kind",
        [MenuText.Library] = "library for other mods",
        [MenuText.Faults] = "Faults",
        [MenuText.FaultsLast] = "{0}, the last at tick {1}",
        [MenuText.Folder] = "Folder",
        [MenuText.Folders] = "Folders",
        [MenuText.Or] = "{0} or newer ({1}.x)",
        [MenuText.And] = "{0} and {1}",

        // Why a mod cannot be switched, and what the player can do.
        [MenuText.WhyNotOn] = "Why it cannot be turned on",
        [MenuText.WhyNotOff] = "Why it cannot be turned off",
        [MenuText.AndMore] = "and {0} more",
        [MenuText.PartOfTheGame] = "This is a part of the game and cannot be turned off.",
        [MenuText.SharedBase] = "It is a library for other mods and, once loaded, stays until the game is closed. After a restart it is off.",
        [MenuText.NeedsRestart] = "It cannot be turned off while the game runs. After a restart of the game it is off.",
        [MenuText.BackAfterRestart] = "After its fault it runs again only when the game is restarted.",
        [MenuText.OnAfterRestart] = "After its fault it cannot run again until the game is restarted. Then turn it on here.",
        [MenuText.LeavesAtFault] = "It is at fault, and Apply turns it off.",
        [MenuText.NeedsAbsentMod] = "It needs the mod {0}, which is not there. Put it into the folder mods and open this window again.",
        [MenuText.NeedsAbsentMods] = "It needs mods that are not there. Put them into the folder mods and open this window again: {0}.",
        [MenuText.NeedsLockedMod] = "It needs the mod {0}, which cannot be turned on. Look there for the reason.",
        [MenuText.NeedsOtherVersion] = "It needs the mod {0} in version {1}, and here it is {2}. Get the version that fits.",
        [MenuText.ForOtherEngine] = "It is made for another version of the game. Get the version of the mod that fits.",
        [MenuText.IsOtherVersion] = "The mod {0} needs this one in version {1}. Get the version that fits, or turn that mod off.",
        [MenuText.IsInACircle] = "It and the mod {0} need each other in a circle, so neither can be first. Turn that mod off.",
        [MenuText.ChangesTheSame] = "It changes the same part of the game as the mod {0}. Only one of them can be on.",
        [MenuText.AsksTooMuch] = "It asks for something that neither the game nor the mods it needs can give. Tell its author.",
        [MenuText.LibraryThatRuns] = "Its description is wrong: it is a library and wants to run by itself. Tell its author.",
        [MenuText.NeededByLocked] = "The mod {0} needs it, and that one cannot be turned off while the game runs.",
        [MenuText.IsRepeated] = "This mod is in the folder mods several times. Keep one folder and delete the others.",
        [MenuText.IsGone] = "Its folder is no longer there, so it could not be turned on again. Put the folder back and open this window again.",

        // The fault of a mod.
        [MenuText.StoppedAt] = "Mod stopped at tick {0}",
        [MenuText.WasStoppedAt] = "It was stopped at tick {0}",
        [MenuText.BrokeInUpdate] = "System {0} broke during its regular work.",
        [MenuText.BrokeInHandler] = "System {0} broke when it was told of {1}.",
        [MenuText.BrokeElsewhere] = "System {0} broke.",
        [MenuText.BrokeOutside] = "The mod broke outside of its systems.",
        [MenuText.GoesOnWithout] = "The game goes on without this mod.",
        [MenuText.OthersMayFail] = "These need it and may not work now: {0}.",
        [MenuText.StartAnew] = "Apply turns it off. To restart it, switch it on.",

        // Why a mod was refused, and what the player can do.
        [MenuText.NotTurnedOn] = "The mod was not turned on",
        [MenuText.RefusedForAnother] = "The reason is the mod {0}.",
        [MenuText.RefusedVersion] = "The versions do not fit together. Get a version of the mod that fits.",
        [MenuText.RefusedFile] = "A file of it is missing or damaged. Install the mod anew.",
        [MenuText.RefusedThrew] = "It broke while it was starting. Tell its author.",
        [MenuText.RefusedConflict] = "It changes the same things as the mod {0}. Keep only one of the two on.",
        [MenuText.RefusedConflictWithGame] = "It changes what the game itself changes. Tell its author.",
        [MenuText.RefusedCycle] = "These mods need each other in a circle, so none can be first. Turn one of them off.",
        [MenuText.RefusedData] = "Its data does not fit what is already in the game. Restart the game and try again.",
        [MenuText.RefusedMod] = "The mod is built wrong. Tell its author.",

        // Remarks about a mod that did not stop it.
        [MenuText.Notes] = "Remarks",
        [MenuText.NoteOptional] = "It can work with the mod {0}, which is not there.",
        [MenuText.NoteTypes] = "It does not work in full: a part of it did not load.",
        [MenuText.NoteUnload] = "Something of it may have stayed when it was turned off. A restart of the game clears it.",
        [MenuText.NoteMemory] = "Its memory comes back only when the game is restarted.",

        // A folder that holds no mod the game can load.
        [MenuText.CannotBeRead] = "The mod cannot be read",
        [MenuText.CannotBeReadAdvice] = "Its description mod.manifest.json is damaged. Install the mod anew, delete its folder, or tell its author.",
        [MenuText.SeveralTimes] = "One mod is there several times",
        [MenuText.SeveralTimesAdvice] = "None of them is loaded. Keep one folder and delete the others.",

        // Over the running game: what a commit has done, and that a mod broke.
        [MenuText.DoneOn] = "Turned on: {1}|Turned on: {1}",
        [MenuText.DoneOff] = "Turned off: {1}|Turned off: {1}",
        [MenuText.DoneOffBroken] = "Turned off at fault: {1}|Turned off at fault: {1}",
        [MenuText.DoneReload] = "Restarted: {1}|Restarted: {1}",
        [MenuText.HasStopped] = "has stopped",
        [MenuText.ModsHaveStopped] = "{0} mod has stopped|{0} mods have stopped",
        [MenuText.ShowsWhy] = "why",
    };
}
