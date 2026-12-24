using System;
using System.Collections.Generic;
using DualFrontier.Runtime.Ui;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>
/// Draws a <see cref="MenuPicture"/>: the places are those of <see cref="MenuLayout"/>, the colours those of
/// <see cref="MenuStyle"/>. It changes nothing and makes no texts, and it goes through every list by number, because an
/// enumerator of an interface lies on the heap: a drawing takes no memory.
/// </summary>
internal sealed class ModMenuPainter
{
    private const float LineStep = 20f;
    private const float VerbatimStep = 18f;
    private const int AdviceLines = 4;
    private const int MostVerbatimLines = 8;

    // Between two texts of the footer in one line.
    private const float Gap = 18f;

    private static readonly UiCut PanelCut = new(20f, 20f);
    private static readonly UiCut ButtonCut = new(9f, 9f);

    private readonly MenuTexts _texts;
    private readonly DetailsPainter _details = new();
    private readonly FadedCanvas _faded = new();

    public ModMenuPainter(MenuTexts texts) => _texts = texts;

    public void Draw(IUiCanvas canvas, MenuPicture picture, double now)
    {
        float entry = picture.Entry.At(now);
        canvas.Fill(canvas.Window, MenuStyle.Dim.Fade(entry));
        if (entry < 1f)
            canvas = _faded.Over(canvas, entry, (1f - entry) * 14f);

        DrawSurroundings(canvas, picture);
        canvas.Fill(MenuLayout.Panel, MenuStyle.Panel, PanelCut);
        DrawHeader(canvas, picture);
        if (picture.List.Items.Count > 0)
        {
            DrawList(canvas, picture, now);
            if (picture.Details is { } details)
                _details.Draw(canvas, details);
            if (picture.Restart is { } restart)
                DrawRestart(canvas, picture, restart);
        }
        else
        {
            DrawMessage(canvas, picture);
        }
        DrawFooter(canvas, picture);
        canvas.Border(MenuLayout.Panel, 1f, MenuStyle.Edge, PanelCut);
    }

    private void DrawSurroundings(IUiCanvas canvas, MenuPicture picture)
    {
        if (picture.Tick is { } tick)
            canvas.Text(tick, MenuLayout.Panel.Left, 31f, MenuStyle.DetailsId, MenuStyle.Middle);

        if (picture.Phase == MenuPhase.Changing)
        {
            string wait = _texts[MenuText.PleaseWait];
            float left = MenuLayout.Panel.Right - canvas.Fonts.Measure(wait, MenuStyle.Summary);
            canvas.Text(wait, left, 33f, MenuStyle.Summary, MenuStyle.Middle);
            return;
        }
        bool isAsking = picture.Phase == MenuPhase.Asking;
        string back = _texts[isAsking ? MenuText.KeyKeep : MenuText.BackToGame];
        float x = MenuLayout.Panel.Right - canvas.Fonts.Measure(back, MenuStyle.Summary);
        canvas.Text(back, x, 33f, MenuStyle.Summary, MenuStyle.Middle);
        canvas.Text("Esc", x - 26f, 33f, MenuStyle.HintKey, MenuStyle.Accent);

        if (picture.List.Items.Count == 0)
            return;
        float pen = MenuLayout.Panel.Left;
        if (!isAsking)
        {
            pen = DrawHint(canvas, pen, "↑ ↓", MenuText.KeyChoose);
            pen = DrawHint(canvas, pen, _texts[MenuText.KeySpace], MenuText.KeySwitch);
            pen = DrawHint(canvas, pen, "R", MenuText.KeyReload);
        }
        pen = DrawHint(canvas, pen, "Tab", MenuText.KeyTab);
        MenuText enter = !isAsking ? MenuText.KeyApply : picture.AsksForRestart ? MenuText.KeyReload : MenuText.KeyTurnOffTogether;
        pen = DrawHint(canvas, pen, "Enter", enter);
        DrawHint(canvas, pen, "F10", MenuText.KeyClose);
    }

    private float DrawHint(IUiCanvas canvas, float x, string key, MenuText does)
    {
        const float Baseline = 704f;
        x = canvas.Text(key, x, Baseline, MenuStyle.HintKey, MenuStyle.Accent);
        return canvas.Text(_texts[does], x + 8f, Baseline, MenuStyle.Hint, MenuStyle.Low) + 24f;
    }

    private void DrawHeader(IUiCanvas canvas, MenuPicture picture)
    {
        UiRect header = MenuLayout.Header;
        float middle = header.Top + 42f;
        float pen = canvas.Text(
            _texts[MenuText.Title], MenuLayout.NameLeft, OnMiddle(canvas, middle, MenuStyle.Title), MenuStyle.Title, MenuStyle.High);

        float right = header.Right - 1f - MenuLayout.Margin;
        if (picture.Tick is not null)
        {
            string paused = _texts[MenuText.GamePaused];
            float width = canvas.Fonts.Measure(paused, MenuStyle.Pill) + 30f;
            var pill = new UiRect(right - width, middle - 16f, width, 32f);
            canvas.Border(pill, 1f, MenuStyle.Accent);
            canvas.Text(paused, pill.Left + 15f, OnMiddle(canvas, middle, MenuStyle.Pill), MenuStyle.Pill, MenuStyle.Accent);
            right = pill.Left;
        }
        canvas.Text(
            picture.Summary, pen + 22f, middle + 10.5f, MenuStyle.Summary, MenuStyle.Middle, right - pen - 42f);
        canvas.Line(header.Left, header.Bottom, header.Right, header.Bottom, 1f, MenuStyle.Line);
    }

    private void DrawList(IUiCanvas canvas, MenuPicture picture, double now)
    {
        UiRect list = MenuLayout.List;
        canvas.Line(list.Right, MenuLayout.Middle.Top, list.Right, MenuLayout.Middle.Bottom, 1f, MenuStyle.Line);
        float headings = OnMiddle(canvas, list.Top - 16f, MenuStyle.Column);
        canvas.Text(_texts[MenuText.ColumnMod], MenuLayout.NameLeft, headings, MenuStyle.Column, MenuStyle.Low);
        canvas.Text(_texts[MenuText.ColumnVersion], MenuLayout.VersionLeft, headings, MenuStyle.Column, MenuStyle.Low);
        canvas.Text(_texts[MenuText.ColumnState], MenuLayout.StateLeft, headings, MenuStyle.Column, MenuStyle.Low);

        IReadOnlyList<MenuItem> items = picture.List.Items;
        int count = items.Count;
        int group = picture.List.Group;
        float origin = list.Top - picture.Scroll;
        canvas.Clip(list);

        // The grounds first, then the highlight, which can lie between two rows, then what stands on both.
        for (int i = 0; i < count; i++)
        {
            float top = origin + MenuLayout.RowTop(i, count, group);
            if (IsHidden(top))
                continue;
            var area = new UiRect(list.Left, top, list.Width, MenuLayout.RowHeight);
            if (items[i].Tag is not null)
                canvas.Fill(area, MenuStyle.GroundOf(items[i].TagTone));
            else if (picture.Hovered.Row == i && picture.Hovered.Part is MenuPart.Row or MenuPart.Switch)
                canvas.Fill(area, MenuStyle.Hovered);
        }
        if (picture.Selected >= 0)
        {
            bool hasTheKeys = picture.Focus == MenuFocus.List;
            float top = origin + picture.Highlight.At(now);
            canvas.Fill(new UiRect(list.Left, top, list.Width, MenuLayout.RowHeight), MenuStyle.Raised);
            canvas.Fill(new UiRect(list.Left, top, 4f, MenuLayout.RowHeight), hasTheKeys ? MenuStyle.Accent : MenuStyle.Edge);
        }
        for (int i = 0; i < count; i++)
        {
            float top = origin + MenuLayout.RowTop(i, count, group);
            if (i == group && MenuLayout.HasGroup(count, group))
                DrawGroup(canvas, top - MenuLayout.GroupHeight);
            if (!IsHidden(top))
                DrawRow(canvas, picture, i, top, now);
        }
        DrawScrollBar(canvas, picture, count, group);
        canvas.Unclip();
    }

    private static bool IsHidden(float top) => top >= MenuLayout.List.Bottom || top + MenuLayout.RowHeight <= MenuLayout.List.Top;

    private void DrawGroup(IUiCanvas canvas, float top)
    {
        UiRect list = MenuLayout.List;
        canvas.Line(list.Left, top, list.Right, top, 1f, MenuStyle.Line);
        canvas.Text(
            _texts[MenuText.PartsOfTheGame], MenuLayout.NameLeft, OnMiddle(canvas, top + MenuLayout.GroupHeight / 2f, MenuStyle.Group),
            MenuStyle.Group, MenuStyle.Low);
    }

    private static void DrawRow(IUiCanvas canvas, MenuPicture picture, int number, float top, double now)
    {
        const float TagPadding = 7f;
        MenuItem item = picture.List.Items[number];
        canvas.Line(MenuLayout.List.Left, top, MenuLayout.List.Right, top, 1f, MenuStyle.RowLine);

        float tagWidth = item.Tag is { } tag ? canvas.Fonts.Measure(tag, MenuStyle.Tag) + 2f * TagPadding : 0f;
        bool canSwitch = item.Mod is { CanToggle: true };
        float pen = canvas.Text(
            item.Name, MenuLayout.NameLeft, top + 19f, MenuStyle.RowName, canSwitch || item.IsBroken ? MenuStyle.High : MenuStyle.Body,
            MenuLayout.NameWidth - (tagWidth > 0f ? tagWidth + 10f : 0f));
        if (tagWidth > 0f)
        {
            var area = new UiRect(pen + 10f, top + 5f, tagWidth, 17f);
            canvas.Fill(area, MenuStyle.Of(item.TagTone));
            canvas.Text(item.Tag, area.Left + TagPadding, OnMiddle(canvas, area.Top + 8.5f, MenuStyle.Tag), MenuStyle.Tag, MenuStyle.OnAccent);
        }
        canvas.Text(item.Id, MenuLayout.NameLeft, top + 36f, MenuStyle.RowId, MenuStyle.Low, MenuLayout.NameWidth);

        float middle = top + MenuLayout.RowHeight / 2f;
        canvas.Text(
            item.Version, MenuLayout.VersionLeft, OnMiddle(canvas, middle, MenuStyle.RowVersion), MenuStyle.RowVersion, MenuStyle.Middle,
            MenuLayout.VersionWidth);
        canvas.Text(
            item.State, MenuLayout.StateLeft, OnMiddle(canvas, middle, MenuStyle.RowState), MenuStyle.RowState,
            MenuStyle.Of(item.StateTone), MenuLayout.StateWidth);

        if (item.Mod is not null)
        {
            bool isHovered = picture.Hovered == new MenuTarget(MenuPart.Switch, number);
            DrawSwitch(
                canvas, MenuLayout.SwitchAt(top), item.Handle.At(now), canSwitch && picture.Phase != MenuPhase.Changing, isHovered);
        }
    }

    private static void DrawSwitch(IUiCanvas canvas, in UiRect area, float on, bool works, bool isHovered)
    {
        const float HandleWidth = 18f;
        const float Around = 4f;
        var handle = new UiRect(
            area.Left + Around + on * (area.Width - HandleWidth - 2f * Around), area.Top + Around, HandleWidth, area.Height - 2f * Around);
        if (!works)
        {
            canvas.Border(area, 1f, MenuStyle.Line);
            canvas.Fill(handle, MenuStyle.Off);
            return;
        }

        bool isOn = on > 0.5f;
        if (on > 0f)
            canvas.Fill(area, MenuStyle.SwitchedOn.Fade(on));
        UiColour colour = (isOn, isHovered) switch
        {
            (true, false) => MenuStyle.Accent,
            (true, true) => MenuStyle.AccentHovered,
            (false, true) => MenuStyle.High,
            _ => MenuStyle.Middle,
        };
        canvas.Border(area, 1f, isOn || isHovered ? colour : MenuStyle.Edge);
        canvas.Fill(handle, colour);
    }

    private static void DrawScrollBar(IUiCanvas canvas, MenuPicture picture, int count, int group)
    {
        UiRect list = MenuLayout.List;
        float content = MenuLayout.ContentHeight(count, group);
        if (content <= list.Height)
            return;
        float height = Math.Max(24f, list.Height * list.Height / content);
        float top = list.Top + (list.Height - height) * picture.Scroll / (content - list.Height);
        canvas.Fill(new UiRect(list.Right - 7f, top, 4f, height), MenuStyle.Edge);
    }

    private void DrawMessage(IUiCanvas canvas, MenuPicture picture)
    {
        (MenuText title, MenuText? advice) = picture.Phase switch
        {
            MenuPhase.Waiting => (MenuText.Waiting, (MenuText?)null),
            MenuPhase.DiskFailure => (MenuText.DiskFailure, MenuText.DiskFailureAdvice),
            _ => (MenuText.NoMods, MenuText.NoModsAdvice),
        };
        const float Width = 620f;
        float left = MenuLayout.Middle.Left + (MenuLayout.Middle.Width - Width) / 2f;
        float baseline = MenuLayout.Middle.Top + 170f;
        canvas.Text(
            _texts[title], left, baseline, MenuStyle.MessageTitle, picture.Phase == MenuPhase.DiskFailure ? MenuStyle.Bad : MenuStyle.High);
        if (advice is not { } text)
            return;
        baseline += 32f;
        baseline += LineStep * canvas.WrappedText(
            _texts[text], left, baseline, LineStep, Width, AdviceLines, MenuStyle.Sentence, MenuStyle.Body);
        if (picture.Failure is { } failure)
        {
            canvas.WrappedText(
                failure, left, baseline + 12f, VerbatimStep, Width, MostVerbatimLines, MenuStyle.Verbatim, MenuStyle.Middle);
        }
    }

    private static void DrawFooter(IUiCanvas canvas, MenuPicture picture)
    {
        UiRect footer = MenuLayout.Footer;
        canvas.Line(footer.Left, footer.Top, footer.Right, footer.Top, 1f, MenuStyle.Line);
        if (picture.Phase == MenuPhase.Changing)
            canvas.Fill(new UiRect(footer.Left + 1f, footer.Top - 1f, (footer.Width - 2f) * picture.Progress, 3f), MenuStyle.Accent);

        string? secondLine = picture.FooterSecond ?? picture.FooterNote;
        bool isRefused = picture.Refusal.Count > 0;
        float first = (isRefused, secondLine) switch
        {
            (true, _) => MenuLayout.Primary.Top + 6f,
            (false, null) => OnMiddle(canvas, MenuLayout.Primary.Top + 21f, MenuStyle.Footer),
            _ => MenuLayout.Primary.Top + 16f,
        };
        if (isRefused)
        {
            DrawClauses(canvas, picture.Refusal, first);
            first += LineStep;
        }
        if (picture.FooterLine is { } line)
        {
            canvas.Text(line, MenuLayout.NameLeft, first, MenuStyle.Footer, MenuStyle.Of(picture.FooterTone), MenuLayout.FooterTextWidth);
        }
        else
        {
            DrawClauses(canvas, picture.Plan, first);
        }
        if (secondLine is { } second)
        {
            float pen = canvas.Text(
                second, MenuLayout.NameLeft, first + LineStep, MenuStyle.FooterSecond, MenuStyle.Middle, MenuLayout.FooterTextWidth);
            float room = MenuLayout.NameLeft + MenuLayout.FooterTextWidth - pen - Gap;
            if (picture.FooterSecond is not null && picture.FooterNote is { } note
                && canvas.Fonts.Measure(note, MenuStyle.FooterSecond) <= room)
            {
                canvas.Text(note, pen + Gap, first + LineStep, MenuStyle.FooterSecond, MenuStyle.Low, room);
            }
        }

        DrawButton(canvas, picture, MenuLayout.Secondary, MenuPart.Secondary, picture.SecondaryLabel, picture.SecondaryWorks);
        DrawButton(canvas, picture, MenuLayout.Primary, MenuPart.Primary, picture.PrimaryLabel, picture.PrimaryWorks);
    }

    // With the names of the mods where they fit, and with their number otherwise.
    private static void DrawClauses(IUiCanvas canvas, IReadOnlyList<ChangeClause> clauses, float baseline)
    {
        float width = -Gap;
        for (int n = 0; n < clauses.Count; n++)
            width += Gap + canvas.Fonts.Measure(clauses[n].Text, MenuStyle.Footer);
        bool isShort = width > MenuLayout.FooterTextWidth;

        float pen = MenuLayout.NameLeft;
        float right = pen + MenuLayout.FooterTextWidth;
        for (int n = 0; n < clauses.Count; n++)
        {
            ChangeClause clause = clauses[n];
            string text = isShort ? clause.Short : clause.Text;
            pen = Gap + canvas.Text(text, pen, baseline, MenuStyle.Footer, MenuStyle.Of(clause.Tone), right - pen);
        }
    }

    private static void DrawRestart(IUiCanvas canvas, MenuPicture picture, string label)
    {
        const float KeyFromTheLeft = 16f;
        const float LabelFromTheLeft = 36f;
        const float Around = 8f;
        UiRect area = MenuLayout.Restart;
        bool works = picture.RestartWorks;
        if (works)
        {
            bool isHovered = picture.Hovered.Part == MenuPart.Restart;
            bool isPressed = isHovered && picture.Pressed.Part == MenuPart.Restart;
            canvas.Fill(area, isPressed ? MenuStyle.Edge : isHovered ? MenuStyle.LineHovered : MenuStyle.Line, ButtonCut);
        }
        else
        {
            canvas.Border(area, 1f, MenuStyle.Line, ButtonCut);
        }
        if (picture.Focus == MenuFocus.Restart)
            DrawRing(canvas, area);

        float middle = area.Top + area.Height / 2f;
        canvas.Text(
            "R", area.Left + KeyFromTheLeft, OnMiddle(canvas, middle, MenuStyle.HintKey), MenuStyle.HintKey,
            works ? MenuStyle.Accent : MenuStyle.Off);
        canvas.Text(
            label, area.Left + LabelFromTheLeft, OnMiddle(canvas, middle, MenuStyle.Button), MenuStyle.Button,
            works ? MenuStyle.Body : MenuStyle.Off, area.Width - LabelFromTheLeft - Around);
    }

    private static void DrawRing(IUiCanvas canvas, in UiRect area)
    {
        var ring = new UiRect(area.Left - 4f, area.Top - 4f, area.Width + 8f, area.Height + 8f);
        canvas.Border(ring, 2f, MenuStyle.High, new UiCut(11f, 11f));
    }

    private static void DrawButton(
        IUiCanvas canvas, MenuPicture picture, in UiRect area, MenuPart part, string label, bool works)
    {
        bool isPrimary = part == MenuPart.Primary;
        bool isHovered = works && picture.Hovered.Part == part;
        bool isPressed = isHovered && picture.Pressed.Part == part;
        UiColour text;
        if (!works)
        {
            canvas.Border(area, 1f, MenuStyle.Line, ButtonCut);
            text = MenuStyle.Off;
        }
        else if (isPrimary)
        {
            canvas.Fill(
                area, isPressed ? MenuStyle.AccentPressed : isHovered ? MenuStyle.AccentHovered : MenuStyle.Accent, ButtonCut);
            text = MenuStyle.OnAccent;
        }
        else
        {
            canvas.Fill(area, isPressed ? MenuStyle.Edge : isHovered ? MenuStyle.LineHovered : MenuStyle.Line, ButtonCut);
            text = MenuStyle.Body;
        }

        MenuFocus focus = isPrimary ? MenuFocus.Primary : MenuFocus.Secondary;
        if (works && picture.Focus == focus)
            DrawRing(canvas, area);
        float left = area.Left + (area.Width - canvas.Fonts.Measure(label, MenuStyle.Button)) / 2f;
        canvas.Text(label, left, OnMiddle(canvas, area.Top + area.Height / 2f, MenuStyle.Button), MenuStyle.Button, text);
    }

    private static float OnMiddle(IUiCanvas canvas, float middle, in UiTextStyle style) => middle + canvas.Fonts.CapitalHeight(style) / 2f;
}
