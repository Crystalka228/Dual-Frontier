using System;
using System.Collections.Generic;
using DualFrontier.Application.Modding;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Ui;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>
/// The mod menu (MOD_OS_ARCHITECTURE section 9.2, hot reload through the menu): turns the keys and the mouse into
/// calls of <see cref="ModMenuController"/>, and what the controller says into a <see cref="MenuPicture"/>. It
/// decides nothing about mods. It belongs to the engine and is no mod, because it has to work when no mod does.
///
/// <para>
/// All of it runs on the main thread between two frames. Nothing here waits; what the controller has to wait
/// for shows as a state of the picture. A picture at rest costs a frame a few comparisons and no memory.
/// </para>
/// </summary>
internal sealed class ModMenuScreen : IInputScreen, IUiView
{
    // The first picture shows the panel already, so that a press of the key is seen at once.
    private const float EntryStart = 0.4f;

    // A notch of the wheel.
    private const float WheelStep = 2f * MenuLayout.RowHeight;

    // A question changes what the buttons mean, and the second half of a double click must not press what stands
    // there when it has gone. Longer than a hand needs for it, shorter than a player needs to read the new labels.
    private const double ButtonsRest = 0.3d;

    private readonly MenuEngine _engine;
    private readonly ModMenuController _mods;
    private readonly MenuTexts _texts;
    private readonly Func<UiViewport> _viewport;
    private readonly double _transitionLength;
    private readonly GameNotices _notices;
    private readonly MenuPicture _picture;
    private readonly ModMenuPainter _painter;

    // What the start and the commits have warned about, for the details of the mods.
    private readonly List<ValidationWarning> _warnings;

    // The commits since the menu was opened: a refused one has done something all the same.
    private readonly List<CommitResult> _commits = new();

    private double _now;
    private double _movesUntil;
    private ulong _revision;
    private bool _isOpen;
    private long _seenRevision = -1;
    private bool _wasChanging;

    // The mod that others need and that the player wants to turn off, or to restart, and the others that go with it.
    private string? _asked;
    private IReadOnlyList<string> _askedOthers = [];

    // Until then neither the buttons nor the keys that stand for them do anything.
    private double _buttonsWorkFrom;

    // What the last action has to say, until the next one.
    private string? _remark;

    // What stood in the way of the load of the selected mod when the footer was last made.
    private string? _inTheWay;

    // Until the player does something after it, the footer speaks of the refusal and not of the plan.
    private bool _speaksOfRefusal;

    // The row to come back to, when the menu opens again too.
    private string? _selectedKey;
    private bool _picksARow;

    // Where the pointer is, in pixels; null when it is outside or has not moved yet.
    private (int X, int Y)? _pointer;

    /// <param name="engine">What the menu asks of the engine.</param>
    /// <param name="texts">The language.</param>
    /// <param name="viewport">Where the design lies in the window now, to find what the pointer is at.</param>
    /// <param name="transitionLength">How long a transition lasts, in seconds; 0 for none.</param>
    public ModMenuScreen(
        MenuEngine engine, MenuTexts texts, Func<UiViewport> viewport, double transitionLength = Transition.Seconds)
    {
        _engine = engine;
        _mods = engine.Mods;
        _texts = texts;
        _viewport = viewport;
        _transitionLength = transitionLength;
        _warnings = [.. engine.StartWarnings];
        _notices = new GameNotices(engine, texts, transitionLength);
        _picture = new MenuPicture
        {
            SecondaryLabel = texts[MenuText.Close],
            PrimaryLabel = texts[MenuText.Apply],
            Entry = new Transition(1f, transitionLength),
            Highlight = new Transition(0f, transitionLength),
        };
        _painter = new ModMenuPainter(texts);
    }

    /// <inheritdoc/>
    public bool IsOpen => _isOpen;

    /// <summary>What is to be drawn over the game: the menu, or a notice, or null for nothing.</summary>
    public IUiView? View => _isOpen ? this : _notices.IsShown ? _notices : null;

    /// <inheritdoc/>
    public ulong Revision => _revision;

    /// <summary>What the menu shows now.</summary>
    internal MenuPicture Picture => _picture;

    /// <summary>What stands over the game while the menu is closed.</summary>
    internal GameNotices Notices => _notices;

    /// <summary>
    /// Goes on with the time and takes over what the controller has done since. Call it once in each frame,
    /// after the controller.
    /// </summary>
    /// <param name="deltaSeconds">The time since the last call.</param>
    public void Update(float deltaSeconds)
    {
        bool moved = _now < _movesUntil;
        _now += deltaSeconds;
        Follow();
        if (!_isOpen)
            _notices.Update(_now);

        // The frame after the last one on the way draws the end of it.
        if (_isOpen && moved)
            _revision++;
    }

    /// <inheritdoc/>
    public void Draw(IUiCanvas canvas)
    {
        _painter.Draw(canvas, _picture, _now);
        _notices.HaveBeenSeen(_picture.List);
    }

    /// <inheritdoc/>
    public void Take(IInputEvent input)
    {
        if (!_isOpen)
        {
            if (input is KeyPressedEvent { Key: Key.F10, Repeat: false })
                Open();
            return;
        }

        switch (input)
        {
            case KeyPressedEvent key:
                Press(key);
                break;
            case MouseMovedEvent move:
                _pointer = (move.X, move.Y);
                Point();
                break;
            case MouseButtonEvent { Button: MouseButton.Left } button:
                _pointer = (button.X, button.Y);
                Point();
                Click(button.Pressed);
                break;
            case MouseWheelEvent wheel:
                _pointer = (wheel.X, wheel.Y);
                Turn(wheel.Delta);
                break;
            case PointerLeftEvent:
                _pointer = null;
                LetGoOfTheMouse();
                break;
            case WindowFocusEvent { Focused: false }:
                // Neither the end of a click nor that of a held key arrives any more.
                LetGoOfTheMouse();
                break;
            case WindowResizeEvent:
                Point();
                break;
        }
        Follow();
    }

    private void Open()
    {
        _isOpen = true;
        _pointer = null;
        _picksARow = true;
        _speaksOfRefusal = false;
        _commits.Clear();
        _buttonsWorkFrom = 0d;
        _picture.Hovered = default;
        _picture.Pressed = default;
        _picture.Focus = MenuFocus.List;
        _picture.Entry.Go(EntryStart, 1f, _now);
        Moves();
        _notices.DropTheResult();
        Begin();
    }

    private void Begin()
    {
        _mods.BeginEditing();
        if (_mods.OpenFailure is { } failure)
            Log(EngineLogLevel.Warning, $"the folder of the mods cannot be read: {failure}");
        _seenRevision = -1;
        Follow();
    }

    // A commit goes on to its end, and what it does would be out of sight. What a refused one has unloaded stays so.
    private void Leave()
    {
        if (_mods.State == ModMenuState.Committing)
            return;
        IReadOnlyList<ChangeClause> done = ChangeWords.Done(_commits, _picture.List, _texts);
        _mods.Cancel();
        Close();
        if (done.Count > 0)
            _notices.Tell(done, [], _now);
    }

    private void Close()
    {
        _isOpen = false;
        _asked = null;
        _remark = null;
        _wasChanging = false;
        _picture.List = MenuList.Empty;
        _picture.Details = null;
        _seenRevision = -1;
    }

    private void Press(KeyPressedEvent key)
    {
        switch (key.Key)
        {
            case Key.Up:
                Step(-1);
                return;
            case Key.Down:
                Step(1);
                return;
            case Key.PageUp:
                Step(-MenuLayout.RowsOfAPage);
                return;
            case Key.PageDown:
                Step(MenuLayout.RowsOfAPage);
                return;
            case Key.Home:
                Step(-_picture.List.Items.Count);
                return;
            case Key.End:
                Step(_picture.List.Items.Count);
                return;
        }

        // The rest acts once for each press, however long the key is held.
        if (key.Repeat)
            return;
        switch (key.Key)
        {
            case Key.F10 when ButtonsWork:
                Leave();
                break;
            case Key.Escape when ButtonsWork:
                if (_asked is not null)
                    Answer(yes: false);
                else
                    Leave();
                break;
            case Key.Tab:
                MoveFocus((key.Modifiers & KeyModifiers.Shift) != 0 ? -1 : 1);
                break;
            case Key.Left when _picture.Focus == MenuFocus.Primary:
                MoveFocus(-1);
                break;
            case Key.Right when _picture.Focus == MenuFocus.Secondary:
                MoveFocus(1);
                break;
            case Key.R:
                Restart();
                break;
            case Key.Enter:
                if (_picture.Focus == MenuFocus.Secondary)
                    PressSecondary();
                else if (_picture.Focus == MenuFocus.Restart)
                    Restart();
                else
                    PressPrimary();
                break;
            case Key.Space:
                if (_picture.Focus == MenuFocus.Secondary)
                    PressSecondary();
                else if (_picture.Focus == MenuFocus.Primary)
                    PressPrimary();
                else if (_picture.Focus == MenuFocus.Restart)
                    Restart();
                else
                    Switch();
                break;
        }
    }

    // A move in the list takes the keys back to it.
    private void Step(int rows)
    {
        int count = _picture.List.Items.Count;
        if (count == 0)
            return;
        if (_picture.Focus != MenuFocus.List)
        {
            _picture.Focus = MenuFocus.List;
            _revision++;
        }
        Select(Math.Clamp(_picture.Selected + rows, 0, count - 1));
    }

    private void MoveFocus(int step)
    {
        const int Places = 4;
        var focus = (int)_picture.Focus;
        do
            focus = (focus + step + Places) % Places;
        while (!CanFocus((MenuFocus)focus));
        if ((MenuFocus)focus == _picture.Focus)
            return;
        _picture.Focus = (MenuFocus)focus;
        _revision++;
    }

    private bool CanFocus(MenuFocus focus) => focus switch
    {
        // Also in the off colour, because a press of it says why.
        MenuFocus.Restart => _picture.Restart is not null && _picture.Phase == MenuPhase.Choosing,
        MenuFocus.Secondary => _picture.SecondaryWorks,
        MenuFocus.Primary => _picture.PrimaryWorks,
        _ => true,
    };

    private void Click(bool pressed)
    {
        MenuTarget target = _picture.Hovered;
        if (pressed)
        {
            // It could end when the buttons work again, so it does not begin.
            bool isTooEarly = target.Part is (MenuPart.Primary or MenuPart.Secondary) && !ButtonsWork;
            SetPressed(isTooEarly ? default : target);
            return;
        }

        bool isTheSame = target == _picture.Pressed;
        SetPressed(default);
        if (!isTheSame)
            return;
        switch (target.Part)
        {
            case MenuPart.Row:
                _picture.Focus = MenuFocus.List;
                Select(target.Row);
                break;
            case MenuPart.Switch:
                _picture.Focus = MenuFocus.List;
                Select(target.Row);
                Switch();
                break;
            case MenuPart.Restart:
                Restart();
                break;
            case MenuPart.Secondary:
                PressSecondary();
                break;
            case MenuPart.Primary:
                PressPrimary();
                break;
        }
    }

    // Space acts on the selected row, so that row must not leave the sight of the player.
    private void Turn(int notches)
    {
        MenuList list = _picture.List;
        float scroll = MenuLayout.ClampScroll(_picture.Scroll - notches * WheelStep, list.Items.Count, list.Group);
        if (IsOverTheList() && scroll != _picture.Scroll)
        {
            _picture.Scroll = scroll;
            _revision++;
            int shown = MenuLayout.NearestShown(_picture.Selected, scroll, list.Items.Count, list.Group);
            if (shown != _picture.Selected)
                Select(shown);
        }
        Point();
    }

    private bool IsOverTheList()
    {
        if (_pointer is not { } pointer)
            return false;
        System.Numerics.Vector2 at = _viewport().ToDesign(pointer.X, pointer.Y);
        return MenuLayout.List.Contains(at.X, at.Y);
    }

    private void Point()
    {
        MenuTarget target = default;
        if (_pointer is { } pointer)
        {
            System.Numerics.Vector2 at = _viewport().ToDesign(pointer.X, pointer.Y);
            target = MenuLayout.At(
                at.X, at.Y, _picture.Scroll, _picture.List.Items.Count, _picture.List.Group, _picture.Restart is not null);
        }
        if (target == _picture.Hovered)
            return;
        _picture.Hovered = target;
        _revision++;
    }

    private void LetGoOfTheMouse()
    {
        SetPressed(default);
        Point();
    }

    private void SetPressed(MenuTarget target)
    {
        if (target == _picture.Pressed)
            return;
        _picture.Pressed = target;
        _revision++;
    }

    private bool ButtonsWork => _now >= _buttonsWorkFrom;

    private void PressSecondary()
    {
        if (!_picture.SecondaryWorks || !ButtonsWork)
            return;
        if (_asked is not null)
            Answer(yes: false);
        else
            Leave();
    }

    private void PressPrimary()
    {
        if (!_picture.PrimaryWorks || !ButtonsWork)
            return;
        if (_picture.Phase == MenuPhase.DiskFailure)
            Begin();
        else if (_asked is not null)
            Answer(yes: true);
        else
            Apply();
    }

    private void Apply()
    {
        _remark = null;
        _speaksOfRefusal = false;
        _picture.Focus = MenuFocus.List;
        _wasChanging = _mods.BeginCommit();
    }

    private void Switch()
    {
        if (_picture.Phase != MenuPhase.Choosing || _picture.Selected < 0)
            return;

        MenuItem item = _picture.List.Items[_picture.Selected];
        if (item.Mod is not { } mod)
        {
            Say(_texts[MenuText.SeeTheReason]);
            return;
        }

        ToggleResult result = _mods.Toggle(mod.ModId);
        if (result == ToggleResult.NeedsOthers && mod.IsPendingActive)
        {
            Ask(mod.ModId, mod.Switch.Others, forRestart: false);
        }
        else if (result == ToggleResult.NeedsOthers)
        {
            _mods.Toggle(mod.ModId, withOthers: true);
            Changed(WhatComesWith(item, mod.Switch.Others));
        }
        else if (result == ToggleResult.Toggled)
        {
            Changed(null);
        }
        else
        {
            Say(_texts[MenuText.SeeTheReason]);
        }
    }

    // A running mod among the others restarts and does not turn on. The plan above names it, so this line says it only
    // when no mod turns on beside.
    private string WhatComesWith(MenuItem item, IReadOnlyList<string> others)
    {
        (List<string> turnOn, List<string> restart) = PartsOf(others);
        return turnOn.Count > 0
            ? SentenceOf(WhyTheyTurnOn(restart), item, turnOn)
            : SentenceOf(MenuText.ReloadTogether, item, restart);
    }

    // Beside mods that restart nobody can say whether the mod itself needs them or the new version of one of those.
    private static MenuText WhyTheyTurnOn(List<string> restart)
        => restart.Count > 0 ? MenuText.OnForTheChange : MenuText.OnTogether;

    // Of the mods that come with another one, those that run restart, and those that are off turn on.
    private (List<string> TurnOn, List<string> Restart) PartsOf(IReadOnlyList<string> others)
    {
        var turnOn = new List<string>();
        var restart = new List<string>();
        foreach (string modId in others)
        {
            int row = _picture.List.IndexOf(modId);
            bool runs = row >= 0 && _picture.List.Items[row].Mod is { IsPendingActive: true };
            (runs ? restart : turnOn).Add(modId);
        }
        return (turnOn, restart);
    }

    private string SentenceOf(MenuText text, MenuItem item, List<string> along)
        => _texts.Counted(text, along.Count, item.Name, _texts.List(_picture.List.NamesOf(along)));

    // The key R and the button below the details. It marks, and Apply is what restarts.
    private void Restart()
    {
        if (_picture.Phase != MenuPhase.Choosing || _picture.Selected < 0)
            return;

        MenuItem item = _picture.List.Items[_picture.Selected];
        if (item.Mod is not { } mod)
        {
            Say(_texts[MenuText.SeeTheReason]);
            return;
        }

        var words = new ModWords(_picture.List, _texts);
        if (mod.Reload is not { } restart)
        {
            if (words.NoRestartOf(item) is { } why)
                Say(why);
            return;
        }

        ToggleResult result = _mods.Reload(mod.ModId);
        if (result == ToggleResult.NeedsOthers && mod.Change != ModChange.Reload)
        {
            Ask(mod.ModId, restart.Others, forRestart: true);
        }
        else if (result == ToggleResult.NeedsOthers)
        {
            // What goes with a mark that is taken away needs no question: nothing happens before Apply.
            _mods.Reload(mod.ModId, withOthers: true);
            Changed(null);
        }
        else if (result == ToggleResult.Toggled)
        {
            Changed(null);
        }
        else
        {
            Say(words.SentenceOfRestart(restart.Obstacles[0], mod));
        }
    }

    private void Ask(string modId, IReadOnlyList<string> others, bool forRestart)
    {
        _asked = modId;
        _askedOthers = others;
        _picture.AsksForRestart = forRestart;
        _picture.Focus = MenuFocus.List;
        SetPressed(default);
        Refresh();
    }

    private void Answer(bool yes)
    {
        string? modId = _asked;
        EndTheQuestion();
        if (yes && modId is not null)
        {
            if (_picture.AsksForRestart)
                _mods.Reload(modId, withOthers: true);
            else
                _mods.Toggle(modId, withOthers: true);
        }
        if (_picture.Focus == MenuFocus.Primary)
            _picture.Focus = MenuFocus.List;
        Changed(null);
    }

    // A click that began on a button of the question ends with it.
    private void EndTheQuestion()
    {
        if (_asked is null)
            return;
        _asked = null;
        _buttonsWorkFrom = _now + ButtonsRest;
        SetPressed(default);
    }

    // The disk can change while the menu asks. What was asked is then no longer what the answer would do, or cannot be
    // done, and the row shows what is so now.
    private void EndAQuestionThatHasChanged()
    {
        if (_asked is null)
            return;
        int row = _picture.List.IndexOf(_asked);
        EditableModInfo? mod = row < 0 ? null : _picture.List.Items[row].Mod;
        ModSwitch? now = _picture.AsksForRestart
            ? mod is { Change: ModChange.None } ? mod.Reload : null
            : mod is { IsPendingActive: true } ? mod.Switch : null;
        if (now is { IsPossible: true } && AreTheSame(now.Others, _askedOthers))
            return;
        EndTheQuestion();
        _picture.Focus = MenuFocus.List;
    }

    private static bool AreTheSame(IReadOnlyList<string> some, IReadOnlyList<string> others)
    {
        if (some.Count != others.Count)
            return false;
        var known = new HashSet<string>(others, StringComparer.Ordinal);
        foreach (string modId in some)
        {
            if (!known.Contains(modId))
                return false;
        }
        return true;
    }

    private void Changed(string? remark)
    {
        _speaksOfRefusal = false;
        Say(remark);
    }

    private void Say(string? remark)
    {
        _remark = remark;
        Refresh();
    }

    private void Select(int row)
    {
        MenuList list = _picture.List;
        if (row == _picture.Selected)
            return;
        EndTheQuestion();
        _remark = null;
        _picture.Selected = row;
        _selectedKey = list.Items[row].Key;
        _picture.Scroll = MenuLayout.ScrollToShow(row, _picture.Scroll, list.Items.Count, list.Group);
        _picture.Highlight.GoTo(MenuLayout.RowTop(row, list.Items.Count, list.Group), _now);
        Moves();
        Refresh();
    }

    /// <summary>Takes over what the controller has done since the last look.</summary>
    private void Follow()
    {
        if (!_isOpen || _mods.Revision == _seenRevision)
            return;
        _seenRevision = _mods.Revision;

        if (_wasChanging && _mods.State != ModMenuState.Committing)
        {
            _wasChanging = false;
            if (EndOfACommit())
                return;
        }

        // The end of the game has taken the session away.
        if (_mods.State == ModMenuState.Closed && _mods.OpenFailure is null)
        {
            Close();
            return;
        }
        Refresh();
    }

    // True when the menu is closed with it.
    private bool EndOfACommit()
    {
        CommitResult? result = _mods.LastCommit;
        if (result is null)
            return false;

        Log(result.Success ? EngineLogLevel.Info : EngineLogLevel.Warning, ChangeWords.LineOf(result));
        foreach (ValidationError error in result.Errors)
            Log(EngineLogLevel.Warning, $"{error.ModId} ({error.Kind}): {error.Message}");
        foreach (ValidationWarning warning in result.Warnings)
            Log(EngineLogLevel.Warning, $"{warning.ModId}: {warning.Message}");
        _warnings.AddRange(result.Warnings);
        _commits.Add(result);

        if (!result.Success)
        {
            _speaksOfRefusal = true;
            _picksARow = true;
            return false;
        }

        var words = new ModWords(_picture.List, _texts);
        var remarks = new List<string>();
        foreach (ValidationWarning warning in result.Warnings)
            remarks.Add($"{_picture.List.NameOf(warning.ModId)}. {words.SentenceOf(warning) ?? warning.Message}");
        IReadOnlyList<ChangeClause> done = ChangeWords.Done(_commits, _picture.List, _texts);
        Close();
        _notices.Tell(done, remarks, _now);
        return true;
    }

    /// <summary>Makes the picture anew from the controller and the state of the menu.</summary>
    private void Refresh()
    {
        _revision++;
        CommitResult? refusal = _mods.LastCommit is { Success: false } refused ? refused : null;
        TakeRows(refusal);
        EndAQuestionThatHasChanged();
        _picture.Phase = _mods.State switch
        {
            ModMenuState.WaitingForTick => MenuPhase.Waiting,
            ModMenuState.Committing => MenuPhase.Changing,
            ModMenuState.Closed => MenuPhase.DiskFailure,
            _ => _asked is null ? MenuPhase.Choosing : MenuPhase.Asking,
        };
        _picture.Failure = _mods.OpenFailure;
        PickARow();
        _picture.Tick = _mods.IsEditing ? _texts.With(MenuText.Tick, _engine.Tick()) : null;
        _picture.Summary = _picture.List.Items.Count > 0 ? SummaryOf(_picture.List) : "";
        _picture.Details = _picture.Selected < 0
            ? null
            : new ModWords(_picture.List, _texts).DetailsOf(_picture.List.Items[_picture.Selected], _warnings);
        SetRestartButton();
        SetFooter(refusal);
        Point();
    }

    private void TakeRows(CommitResult? refusal)
    {
        MenuList before = _picture.List;
        _picture.List = _mods.IsEditing
            ? MenuList.Of(_mods.GetEditableState(), _mods.DiscoveryProblems, refusal, _texts)
            : MenuList.Empty;
        foreach (MenuItem item in _picture.List.Items)
        {
            if (item.Mod is not { } mod)
                continue;
            float target = mod.IsPendingActive ? 1f : 0f;
            int was = before.IndexOf(item.Key);
            item.Handle = was < 0 ? new Transition(target, _transitionLength) : before.Items[was].Handle;
            if (item.Handle.Target == target)
                continue;
            item.Handle.GoTo(target, _now);
            Moves();
        }
    }

    // The row that needs a look comes first when the menu opens and after a refusal: one that was refused, one that
    // is at fault. Otherwise the player finds the row he left.
    private void PickARow()
    {
        MenuList list = _picture.List;
        int count = list.Items.Count;
        if (count == 0)
        {
            _picture.Selected = -1;
            _picture.Scroll = 0f;
            return;
        }

        int row = list.IndexOf(_selectedKey);
        if (_picksARow)
        {
            _picksARow = false;
            row = FirstRow(static item => item.IsRefused) ?? FirstRow(static item => item.IsBroken) ?? row;
        }
        row = Math.Max(row, 0);
        _selectedKey = list.Items[row].Key;

        float top = MenuLayout.RowTop(row, count, list.Group);
        if (row == _picture.Selected && top == _picture.Highlight.Target)
        {
            _picture.Scroll = MenuLayout.ClampScroll(_picture.Scroll, count, list.Group);
            return;
        }
        _picture.Selected = row;
        _picture.Highlight.Jump(top);
        _picture.Scroll = MenuLayout.ScrollToShow(row, _picture.Scroll, count, list.Group);
    }

    private int? FirstRow(Predicate<MenuItem> isIt)
    {
        IReadOnlyList<MenuItem> items = _picture.List.Items;
        for (int i = 0; i < items.Count; i++)
        {
            if (isIt(items[i]))
                return i;
        }
        return null;
    }

    private string SummaryOf(MenuList list)
    {
        int found = 0, running = 0, broken = 0, unusable = 0;
        foreach (MenuItem item in list.Items)
        {
            if (item.Mod is not { } mod)
            {
                unusable++;
                continue;
            }
            found++;
            if (item.IsBroken)
                broken++;
            else if (mod.IsCurrentlyActive)
                running++;
        }

        string summary = $"{_texts.Counted(MenuText.Found, found)}, {_texts.Counted(MenuText.Running, running)}";
        if (broken > 0)
            summary += $", {_texts.Counted(MenuText.Broken, broken)}";
        if (unusable > 0)
            summary += $", {_texts.Counted(MenuText.Unusable, unusable)}";
        return summary;
    }

    private void SetRestartButton()
    {
        EditableModInfo? mod = _picture.Selected < 0 ? null : _picture.List.Items[_picture.Selected].Mod;
        _picture.Restart = mod?.Reload is null
            ? null
            : _texts[mod.Change == ModChange.Reload ? MenuText.ReloadButtonUndo : MenuText.ReloadButton];
        _picture.RestartWorks = mod?.Reload is { IsPossible: true } && _picture.Phase == MenuPhase.Choosing;
    }

    private void SetFooter(CommitResult? refusal)
    {
        MenuPicture picture = _picture;
        picture.Refusal = [];
        picture.Plan = [];
        picture.FooterLine = null;
        picture.FooterSecond = null;
        picture.FooterNote = null;
        picture.FooterTone = Tone.Quiet;
        picture.SecondaryLabel = _texts[MenuText.Close];
        picture.PrimaryLabel = _texts[MenuText.Apply];
        picture.SecondaryWorks = true;
        picture.PrimaryWorks = false;
        switch (picture.Phase)
        {
            case MenuPhase.DiskFailure:
                picture.PrimaryLabel = _texts[MenuText.TryAgain];
                picture.PrimaryWorks = true;
                break;
            case MenuPhase.Choosing:
                SetPlan(refusal);
                break;
            case MenuPhase.Asking:
                SetQuestion();
                break;
            case MenuPhase.Changing:
                SetProgress();
                break;
        }

        // A button that no longer works gives the keys back to the list.
        if (!CanFocus(picture.Focus))
            picture.Focus = MenuFocus.List;
    }

    private void SetPlan(CommitResult? refusal)
    {
        _picture.Plan = ChangeWords.Planned(_picture.List, _texts);
        _picture.PrimaryWorks = _picture.Plan.Count > 0;

        // What the disk has put in the way since then goes before what the last action had to say.
        string? inTheWay = _picture.Selected >= 0 && _picture.List.Items[_picture.Selected].Mod is { } selected
            ? new ModWords(_picture.List, _texts).LoadObstacleOf(selected)
            : null;
        if (inTheWay is not null && inTheWay != _inTheWay)
            _remark = null;
        _inTheWay = inTheWay;
        _picture.FooterSecond = _remark;
        if (_speaksOfRefusal && refusal is not null)
        {
            _picture.Refusal = ChangeWords.Refused(refusal, _picture.List, _texts);
            // That the world holds what the refused version wrote goes before the advice: no new choice takes it back.
            _picture.FooterSecond ??= refusal.WorldMayHaveChanged
                ? ChangeWords.WorldWrittenAfter(_picture.List, _texts)
                : ChangeWords.AdviceAfter(refusal, _picture.List, _texts);
        }
        _picture.FooterSecond ??= inTheWay;
        if (_picture.PrimaryWorks)
        {
            if (RestartsOne(_picture.List))
                _picture.FooterSecond ??= _texts[MenuText.ReloadKeepsWorld];
            _picture.SecondaryLabel = _texts[MenuText.Cancel];
            _picture.FooterNote = _texts[MenuText.ChoiceLasts];
            return;
        }
        _picture.FooterLine = _texts[MenuText.NothingChanges];
        if (_picture.Refusal.Count == 0 && _picture.List.Items.Count > 0)
            _picture.FooterSecond ??= _texts[MenuText.HowToAdd];
    }

    private static bool RestartsOne(MenuList list)
    {
        foreach (MenuItem item in list.Items)
        {
            if (item.Mod is { Change: ModChange.Reload })
                return true;
        }
        return false;
    }

    private void SetQuestion()
    {
        // It has a row: the question ends with it.
        MenuItem item = _picture.List.Items[_picture.List.IndexOf(_asked)];
        if (_picture.AsksForRestart)
        {
            (List<string> turnOn, List<string> restart) = PartsOf(_askedOthers);
            var plan = new List<ChangeClause>();
            if (restart.Count > 0)
            {
                plan.Add(new ChangeClause(
                    Tone.Accent, SentenceOf(MenuText.ReloadTogether, item, restart),
                    _texts.Counted(MenuText.ReloadCount, restart.Count + 1)));
            }
            if (turnOn.Count > 0)
            {
                plan.Add(new ChangeClause(
                    Tone.Good, SentenceOf(WhyTheyTurnOn(restart), item, turnOn), _texts.Counted(MenuText.OnCount, turnOn.Count)));
            }
            _picture.Plan = plan;
            _picture.FooterSecond = _texts[MenuText.ReloadKeepsWorld];
            _picture.SecondaryLabel = _texts[MenuText.Keep];
            _picture.PrimaryLabel = _texts[MenuText.ReloadButton];
            _picture.PrimaryWorks = true;
            return;
        }

        IReadOnlyList<string> others = _picture.List.NamesOf(_askedOthers);
        _picture.Plan =
        [
            new ChangeClause(
                Tone.Warning,
                _texts.Counted(MenuText.OthersNeedIt, others.Count, item.Name, _texts.List(others)),
                _texts.Counted(MenuText.OthersNeedItCount, others.Count, item.Name)),
        ];
        _picture.FooterSecond = _texts[MenuText.TurnOffAll];
        _picture.SecondaryLabel = _texts[MenuText.Keep];
        _picture.PrimaryLabel = _texts[MenuText.TurnOffTogether];
        _picture.PrimaryWorks = true;
    }

    private void SetProgress()
    {
        _picture.SecondaryLabel = _texts[MenuText.Cancel];
        _picture.SecondaryWorks = false;
        if (_mods.Progress is not { } progress)
            return;
        _picture.FooterLine = ChangeWords.StepOf(progress.Step, _picture.List, _texts);
        _picture.FooterTone = Tone.Accent;
        if (progress.Total > 0)
        {
            _picture.FooterSecond = _texts.With(MenuText.DoneOf, progress.Done, progress.Total);
            _picture.Progress = Math.Clamp((float)progress.Done / progress.Total, 0f, 1f);
        }
        else
        {
            _picture.Progress = 0f;
        }
    }

    private void Moves() => _movesUntil = Math.Max(_movesUntil, _now + _transitionLength);

    private void Log(EngineLogLevel level, string text) => _engine.Log.Write(level, "mods", text);
}
