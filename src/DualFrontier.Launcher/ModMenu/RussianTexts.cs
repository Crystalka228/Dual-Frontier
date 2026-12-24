using System.Collections.Generic;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>What the menu says in Russian. The forms of <see cref="MenuTexts.Counted"/> are those of 1, 2 and 5.</summary>
internal static class RussianTexts
{
    public static readonly IReadOnlyDictionary<MenuText, string> Table = new Dictionary<MenuText, string>
    {
        // The header and what stands around the panel.
        [MenuText.Title] = "Моды",
        [MenuText.Found] = "Найден {0} мод|Найдено {0} мода|Найдено {0} модов",
        [MenuText.Running] = "работает {0}|работают {0}|работают {0}",
        [MenuText.Broken] = "с ошибкой {0}|с ошибкой {0}|с ошибкой {0}",
        [MenuText.Unusable] = "нельзя загрузить {0}|нельзя загрузить {0}|нельзя загрузить {0}",
        [MenuText.GamePaused] = "Игра на паузе",
        [MenuText.Tick] = "Тик {0}",
        [MenuText.BackToGame] = "назад в игру",
        [MenuText.PleaseWait] = "Моды меняются, подождите",
        [MenuText.KeyChoose] = "выбрать",
        [MenuText.KeySpace] = "Пробел",
        [MenuText.KeySwitch] = "включить или выключить",
        [MenuText.KeyApply] = "применить",
        [MenuText.KeyTab] = "к кнопкам",
        [MenuText.KeyClose] = "закрыть",
        [MenuText.KeyKeep] = "оставить",
        [MenuText.KeyTurnOffTogether] = "выключить вместе",

        // The list.
        [MenuText.ColumnMod] = "Мод",
        [MenuText.ColumnVersion] = "Версия",
        [MenuText.ColumnState] = "Состояние",
        [MenuText.PartsOfTheGame] = "Части игры",
        [MenuText.StateRunning] = "работает",
        [MenuText.StateOff] = "выключен",
        [MenuText.StateBroken] = "ошибка",
        [MenuText.StateRefused] = "отказ",
        [MenuText.StateUnreadable] = "не читается",
        [MenuText.StateRepeated] = "повторяется",
        [MenuText.WillTurnOn] = "включится",
        [MenuText.WillTurnOff] = "выключится",
        [MenuText.WillReload] = "перезапустится",

        // In place of the list.
        [MenuText.Waiting] = "Игра останавливается…",
        [MenuText.NoMods] = "Модов нет",
        [MenuText.NoModsAdvice] = "Положите папку мода в папку mods рядом с игрой и откройте это окно снова.",
        [MenuText.DiskFailure] = "Папку с модами не удалось прочитать",
        [MenuText.DiskFailureAdvice] = "Проверьте, что папка mods рядом с игрой на месте и вам можно её открыть, и попробуйте снова.",

        // The buttons.
        [MenuText.Cancel] = "Отмена",
        [MenuText.Close] = "Закрыть",
        [MenuText.Apply] = "Применить",
        [MenuText.Keep] = "Оставить",
        [MenuText.TurnOffTogether] = "Выключить вместе",
        [MenuText.TryAgain] = "Попробовать снова",

        // The footer: what Apply will do, with the names or, when they are too long, with their number.
        [MenuText.NothingChanges] = "Ничего не изменится",
        [MenuText.HowToAdd] = "Чтобы добавить мод, положите его папку в папку mods рядом с игрой и откройте это окно снова.",
        [MenuText.On] = "Включится: {1}|Включатся: {1}|Включатся: {1}",
        [MenuText.Off] = "Выключится: {1}|Выключатся: {1}|Выключатся: {1}",
        [MenuText.OffBroken] = "Выключится из-за ошибки: {1}|Выключатся из-за ошибки: {1}|Выключатся из-за ошибки: {1}",
        [MenuText.Reload] = "Перезапустится: {1}|Перезапустятся: {1}|Перезапустятся: {1}",
        [MenuText.OnCount] = "Включить: {0} мод|Включить: {0} мода|Включить: {0} модов",
        [MenuText.OffCount] = "Выключить: {0} мод|Выключить: {0} мода|Выключить: {0} модов",
        [MenuText.OffBrokenCount] = "Выключить из-за ошибки: {0} мод|Выключить из-за ошибки: {0} мода|Выключить из-за ошибки: {0} модов",
        [MenuText.ReloadCount] = "Перезапустить: {0} мод|Перезапустить: {0} мода|Перезапустить: {0} модов",
        [MenuText.OnTogether] = "Вместе с модом {1} включится {2}: он ему нужен.|Вместе с модом {1} включатся {2}: они ему нужны.|Вместе с модом {1} включатся {2}: они ему нужны.",
        [MenuText.SeeTheReason] = "Этот мод нельзя переключить. Причина справа.",
        [MenuText.OthersNeedIt] = "Мод {1} нужен моду {2}.|Мод {1} нужен модам {2}.|Мод {1} нужен модам {2}.",
        [MenuText.OthersNeedItCount] = "Мод {1} нужен ещё {0} моду.|Мод {1} нужен ещё {0} модам.|Мод {1} нужен ещё {0} модам.",
        [MenuText.TurnOffAll] = "Выключить их вместе?",
        [MenuText.ChoiceLasts] = "Выбор действует до закрытия игры.",
        [MenuText.Refused] = "Изменения не приняты",
        [MenuText.RefusedInPart] = "Приняты не все изменения",
        [MenuText.AlreadyOff] = "Уже выключен: {1}|Уже выключены: {1}|Уже выключены: {1}",
        [MenuText.AlreadyOffCount] = "Уже выключен {0} мод|Уже выключены {0} мода|Уже выключено {0} модов",
        [MenuText.RefusedAdvice] = "Выключите моды с отказом и примените снова или нажмите Esc, чтобы вернуться в игру.",

        // The steps of a commit, with the name of the mod.
        [MenuText.StepUnloading] = "Выключаем {0}",
        [MenuText.StepMemory] = "Ждём, пока {0} уйдёт из памяти",
        [MenuText.StepLoading] = "Загружаем {0}",
        [MenuText.StepChecking] = "Проверяем, подходят ли моды друг к другу",
        [MenuText.StepStarting] = "Запускаем {0}",
        [MenuText.StepScheduling] = "Подключаем моды к игре",
        [MenuText.StepSeeding] = "{0} добавляет своё в мир",
        [MenuText.DoneOf] = "{0} из {1}",

        // The facts about a mod.
        [MenuText.Author] = "Автор",
        [MenuText.AuthorUnknown] = "не указан",
        [MenuText.ForEngine] = "Для движка",
        [MenuText.Needs] = "Нужны моды",
        [MenuText.NeededBy] = "Нужен модам",
        [MenuText.None] = "нет",
        [MenuText.Absent] = "{0} (его нет)",
        [MenuText.Optional] = "{0} (не обязательно)",
        [MenuText.Kind] = "Вид",
        [MenuText.Library] = "библиотека для других модов",
        [MenuText.Faults] = "Ошибок",
        [MenuText.FaultsLast] = "{0}, последняя на тике {1}",
        [MenuText.Folder] = "Папка",
        [MenuText.Folders] = "Папки",
        [MenuText.Or] = "{0} или новее ({1}.x)",
        [MenuText.And] = "{0} и {1}",

        // Why a mod cannot be switched, and what the player can do.
        [MenuText.WhyNotOn] = "Почему его нельзя включить",
        [MenuText.WhyNotOff] = "Почему его нельзя выключить",
        [MenuText.AndMore] = "и ещё {0}",
        [MenuText.PartOfTheGame] = "Это часть игры, её нельзя выключить.",
        [MenuText.SharedBase] = "Это библиотека для других модов: загруженная, она остаётся до закрытия игры. После перезапуска она будет выключена.",
        [MenuText.NeedsRestart] = "Его нельзя выключить, пока игра идёт. После перезапуска игры он будет выключен.",
        [MenuText.BackAfterRestart] = "После ошибки он снова заработает, только когда вы перезапустите игру.",
        [MenuText.OnAfterRestart] = "После ошибки его нельзя запустить, пока вы не перезапустите игру. Потом включите его здесь снова.",
        [MenuText.LeavesAtFault] = "Он сломался, и «Применить» его выключит.",
        [MenuText.NeedsAbsentMod] = "Ему нужен мод {0}, а его нет. Положите его в папку mods и откройте это окно снова.",
        [MenuText.NeedsAbsentMods] = "Ему нужны моды, которых нет. Положите их в папку mods и откройте это окно снова: {0}.",
        [MenuText.NeedsLockedMod] = "Ему нужен мод {0}, а его нельзя включить. Причина указана у того мода.",
        [MenuText.NeedsOtherVersion] = "Ему нужен мод {0} версии {1}, а здесь {2}. Поставьте подходящую версию.",
        [MenuText.ForOtherEngine] = "Он сделан для другой версии игры. Поставьте подходящую версию мода.",
        [MenuText.IsOtherVersion] = "Моду {0} нужна другая версия этого мода: {1}. Поставьте подходящую версию или выключите тот мод.",
        [MenuText.IsInACircle] = "Он и мод {0} нужны друг другу по кругу, и начать не с чего. Выключите тот мод.",
        [MenuText.ChangesTheSame] = "Он меняет ту же часть игры, что и мод {0}. Включён может быть только один из них.",
        [MenuText.AsksTooMuch] = "Ему нужно то, чего не дают ни игра, ни моды, от которых он зависит. Сообщите автору мода.",
        [MenuText.LibraryThatRuns] = "Его описание неверно: это библиотека, а она хочет работать сама. Сообщите автору мода.",
        [MenuText.NeededByLocked] = "Он нужен моду {0}, а тот нельзя выключить, пока игра идёт.",
        [MenuText.IsRepeated] = "Этот мод лежит в папке mods несколько раз. Оставьте одну папку, а остальные удалите.",
        [MenuText.IsGone] = "Его папки больше нет, поэтому включить его снова не получится. Верните папку на место и откройте это окно снова.",

        // The fault of a mod.
        [MenuText.StoppedAt] = "Мод остановлен на тике {0}",
        [MenuText.WasStoppedAt] = "Был остановлен на тике {0}",
        [MenuText.BrokeInUpdate] = "Система {0} сломалась во время обычной работы.",
        [MenuText.BrokeInHandler] = "Система {0} сломалась, когда узнала о событии {1}.",
        [MenuText.BrokeElsewhere] = "Система {0} сломалась.",
        [MenuText.BrokeOutside] = "Мод сломался вне своих систем.",
        [MenuText.GoesOnWithout] = "Игра продолжается без этого мода.",
        [MenuText.OthersMayFail] = "Он нужен другим, и они могут не работать: {0}.",
        [MenuText.StartAnew] = "«Применить» его выключит. Чтобы запустить его заново, включите его.",

        // Why a mod was refused, and what the player can do.
        [MenuText.NotTurnedOn] = "Мод не включён",
        [MenuText.RefusedForAnother] = "Причина в моде {0}.",
        [MenuText.RefusedVersion] = "Версии не подходят друг к другу. Найдите подходящую версию мода.",
        [MenuText.RefusedFile] = "Не хватает его файла, или файл повреждён. Поставьте мод заново.",
        [MenuText.RefusedThrew] = "Он сломался при запуске. Сообщите об этом его автору.",
        [MenuText.RefusedConflict] = "Он меняет то же, что и мод {0}. Оставьте включённым только один из них.",
        [MenuText.RefusedConflictWithGame] = "Он меняет то, что меняет сама игра. Сообщите об этом его автору.",
        [MenuText.RefusedCycle] = "Моды нужны друг другу по кругу, и начать не с чего. Выключите один из них.",
        [MenuText.RefusedData] = "Его данные не подходят к тем, что уже есть в игре. Перезапустите игру и попробуйте снова.",
        [MenuText.RefusedMod] = "Мод собран с ошибкой. Сообщите об этом его автору.",

        // Remarks about a mod that did not stop it.
        [MenuText.Notes] = "Замечания",
        [MenuText.NoteOptional] = "Он может работать вместе с модом {0}, но того нет.",
        [MenuText.NoteTypes] = "Он работает не полностью: часть мода не загрузилась.",
        [MenuText.NoteUnload] = "Когда его выключали, что-то от него могло остаться. Перезапуск игры это уберёт.",
        [MenuText.NoteMemory] = "Его память освободится только при перезапуске игры.",

        // A folder that holds no mod the game can load.
        [MenuText.CannotBeRead] = "Мод не удалось прочитать",
        [MenuText.CannotBeReadAdvice] = "Его описание mod.manifest.json повреждено. Поставьте мод заново, удалите его папку или сообщите автору мода.",
        [MenuText.SeveralTimes] = "Один мод лежит несколько раз",
        [MenuText.SeveralTimesAdvice] = "Ни один из них не загрузится. Оставьте одну папку, а остальные удалите.",

        // Over the running game: what a commit has done, and that a mod broke.
        [MenuText.DoneOn] = "Включён: {1}|Включены: {1}|Включены: {1}",
        [MenuText.DoneOff] = "Выключен: {1}|Выключены: {1}|Выключены: {1}",
        [MenuText.DoneOffBroken] = "Выключен из-за ошибки: {1}|Выключены из-за ошибки: {1}|Выключены из-за ошибки: {1}",
        [MenuText.DoneReload] = "Перезапущен: {1}|Перезапущены: {1}|Перезапущены: {1}",
        [MenuText.HasStopped] = "остановлен",
        [MenuText.ModsHaveStopped] = "Остановлен {0} мод|Остановлены {0} мода|Остановлено {0} модов",
        [MenuText.ShowsWhy] = "почему",
    };
}
