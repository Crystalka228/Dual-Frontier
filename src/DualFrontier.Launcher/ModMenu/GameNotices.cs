using System;
using System.Collections.Generic;
using DualFrontier.Application.Modding;
using DualFrontier.Runtime.Ui;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>
/// What stands over the running game while the mod menu is closed, in the upper right corner of the window: for
/// some seconds what the commits have done, and, until the menu has shown it, that a mod is at fault. Mostly it is
/// nothing, and then nothing is drawn.
/// </summary>
internal sealed class GameNotices : IUiView
{
    /// <summary>How long the result of a commit stays, in seconds.</summary>
    internal const double ResultStays = 6d;

    /// <summary>The same for one with a remark, which takes longer to read.</summary>
    internal const double RemarkStays = 14d;

    private const long NotLooked = -1;

    private const float Width = 372f;
    private const float FromTheEdge = 24f;
    private const float Inside = 16f;
    private const float LineStep = 20f;
    private const float MarkHeight = 38f;
    private const float KeyWidth = 34f;

    private static readonly UiCut Cut = new(9f, 9f);

    private readonly MenuEngine _engine;
    private readonly MenuTexts _texts;

    // The faults the menu has shown: the mod and the tick, because a mod can come back and fault again.
    private readonly HashSet<(string ModId, long Tick)> _seen = new();

    private IReadOnlyList<ChangeClause> _done = [];
    private IReadOnlyList<string> _remarks = [];
    private double _goesAt = double.NegativeInfinity;
    private string? _stopped;
    private int _stoppedCount;
    private string _stoppedText = "";
    private long _faultRevision;
    private double _now;
    private double _movesUntil;
    private Transition _entry;

    public GameNotices(MenuEngine engine, MenuTexts texts, double transitionLength)
    {
        _engine = engine;
        _texts = texts;
        _entry = new Transition(1f, transitionLength);
        TransitionLength = transitionLength;
    }

    /// <summary>Whether there is anything to draw.</summary>
    public bool IsShown => HasResult || _stoppedCount > 0;

    /// <inheritdoc/>
    public ulong Revision { get; private set; }

    /// <summary>The name of the mod at fault that the player has not seen; null when there is none, or more than one.</summary>
    internal string? Stopped => _stopped;

    /// <summary>How many mods are at fault that the player has not seen.</summary>
    internal int StoppedCount => _stoppedCount;

    /// <summary>What the last commit has done, as long as it is shown.</summary>
    internal IReadOnlyList<ChangeClause> Done => _done;

    /// <summary>What it has to remark, as long as it is shown.</summary>
    internal IReadOnlyList<string> Remarks => _remarks;

    private bool HasResult => _done.Count > 0 || _remarks.Count > 0;

    private double TransitionLength { get; }

    /// <summary>Goes on with the time and looks for new faults.</summary>
    public void Update(double now)
    {
        bool moved = _now < _movesUntil;
        _now = now;
        if (moved)
            Revision++;
        if (HasResult && now >= _goesAt)
        {
            _done = [];
            _remarks = [];
            Revision++;
        }

        long faults = _engine.FaultRevision();
        if (faults == _faultRevision)
            return;
        _faultRevision = faults;
        LookForFaults();
    }

    /// <summary>Shows for some seconds what the commits of a session have done.</summary>
    public void Tell(IReadOnlyList<ChangeClause> done, IReadOnlyList<string> remarks, double now)
    {
        _done = done;
        _remarks = remarks;
        _goesAt = now + (remarks.Count > 0 ? RemarkStays : ResultStays);
        ComeIn(now);
    }

    /// <summary>The menu was opened, and what was done before is no news any more.</summary>
    public void DropTheResult()
    {
        _done = [];
        _remarks = [];
        Revision++;
    }

    /// <summary>
    /// The list was drawn, so the player has seen which of its mods are at fault. The press of the key that opens the
    /// menu does not say so: the list comes when the tick in progress has ended, and it may never come.
    /// </summary>
    public void HaveBeenSeen(MenuList list)
    {
        for (int i = 0; i < list.Items.Count; i++)
        {
            if (list.Items[i] is not { IsBroken: true, Mod.Fault: { } fault } || !_seen.Add((fault.First.ModId, fault.FirstTick)))
                continue;

            // The next look counts anew.
            _faultRevision = NotLooked;
        }
    }

    /// <inheritdoc/>
    public void Draw(IUiCanvas canvas)
    {
        float part = _entry.At(_now);
        float left = canvas.Window.Right - FromTheEdge - Width;
        float top = canvas.Window.Top + FromTheEdge;
        if (HasResult)
            top += DrawResult(canvas, left, top, part) + 10f;
        if (_stoppedCount > 0)
            DrawMark(canvas, left, top, part);
    }

    private void LookForFaults()
    {
        string? stopped = null;
        int count = 0;
        foreach (ModFault fault in _engine.ReadFaults())
        {
            if (!fault.IsCounted || _seen.Contains((fault.First.ModId, fault.FirstTick)))
                continue;
            stopped = _engine.Mods.NameOf(fault.First.ModId);
            count++;
        }

        bool isNew = count > _stoppedCount;
        _stopped = count == 1 ? stopped : null;
        _stoppedCount = count;
        _stoppedText = count == 1 ? _texts[MenuText.HasStopped] : _texts.Counted(MenuText.ModsHaveStopped, count);
        Revision++;
        if (isNew)
            ComeIn(_now);
    }

    private void ComeIn(double now)
    {
        _now = now;
        _entry.Go(0f, 1f, now);
        _movesUntil = now + TransitionLength;
        Revision++;
    }

    private float DrawResult(IUiCanvas canvas, float left, float top, float part)
    {
        const float TextWidth = Width - 2f * Inside;
        const int MostLines = 3;

        int lines = 0;
        for (int n = 0; n < _done.Count; n++)
            lines += Math.Min(MostLines, canvas.Fonts.CountLines(_done[n].Text, MenuStyle.Sentence, TextWidth));
        for (int n = 0; n < _remarks.Count; n++)
            lines += Math.Min(MostLines, canvas.Fonts.CountLines(_remarks[n], MenuStyle.Sentence, TextWidth));

        if (_done.Count > 0)
            lines++;

        float height = lines * LineStep + 22f;
        DrawCard(canvas, new UiRect(left, top, Width, height), MenuStyle.Edge, part);
        float baseline = top + 26f;
        for (int n = 0; n < _done.Count; n++)
            Paragraph(_done[n].Text, MenuStyle.Of(_done[n].Tone));
        for (int n = 0; n < _remarks.Count; n++)
            Paragraph(_remarks[n], MenuStyle.Warning);
        if (_done.Count > 0)
        {
            canvas.Text(
                _texts[MenuText.ChoiceLasts], left + Inside, baseline, MenuStyle.FooterSecond, MenuStyle.Middle.Fade(part), TextWidth);
        }
        return height;

        void Paragraph(string text, UiColour colour) => baseline += LineStep * canvas.WrappedText(
            text, left + Inside, baseline, LineStep, TextWidth, MostLines, MenuStyle.Sentence, colour.Fade(part));
    }

    private void DrawMark(IUiCanvas canvas, float left, float top, float part)
    {
        UiFonts fonts = canvas.Fonts;
        string why = _texts[MenuText.ShowsWhy];
        float stoppedWidth = fonts.Measure(_stoppedText, MenuStyle.Sentence);
        float whyWidth = fonts.Measure(why, MenuStyle.Hint);
        float nameWidth = 0f;
        if (_stopped is not null)
        {
            float room = Width - 2f * Inside - 6f - stoppedWidth - 20f - KeyWidth - whyWidth;
            nameWidth = Math.Min(room, fonts.Measure(_stopped, MenuStyle.BoxTitle)) + 6f;
        }

        // As narrow as what it says, and at the right edge like the card above it.
        float width = 2f * Inside + nameWidth + stoppedWidth + 20f + KeyWidth + whyWidth;
        float from = left + Width - width;
        DrawCard(canvas, new UiRect(from, top, width, MarkHeight), MenuStyle.Bad, part);
        float baseline = top + MarkHeight / 2f + fonts.CapitalHeight(MenuStyle.Sentence) / 2f;
        float pen = from + Inside;
        if (_stopped is not null)
        {
            canvas.Text(_stopped, pen, baseline, MenuStyle.BoxTitle, MenuStyle.High.Fade(part), nameWidth - 6f);
            pen += nameWidth;
        }
        canvas.Text(_stoppedText, pen, baseline, MenuStyle.Sentence, MenuStyle.Bad.Fade(part));
        pen += stoppedWidth + 20f;
        canvas.Text("F10", pen, baseline, MenuStyle.HintKey, MenuStyle.Accent.Fade(part));
        canvas.Text(why, pen + KeyWidth, baseline, MenuStyle.Hint, MenuStyle.Middle.Fade(part));
    }

    private static void DrawCard(IUiCanvas canvas, in UiRect area, UiColour edge, float part)
    {
        canvas.Fill(area, MenuStyle.Panel.Fade(0.94f * part), Cut);
        canvas.Border(area, 1f, edge.Fade(part), Cut);
    }
}
