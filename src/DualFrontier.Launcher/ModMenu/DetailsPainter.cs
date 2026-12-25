using System;
using System.Collections.Generic;
using DualFrontier.Runtime.Ui;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>
/// Draws the <see cref="MenuDetails"/> beside the list. Where they have no room, something is left out, in the order of
/// <see cref="ShareTheRoom"/>, and never the weightiest reason why a mod cannot be switched. Like
/// <see cref="ModMenuPainter"/> it takes no memory for a drawing.
/// </summary>
internal sealed class DetailsPainter
{
    private const float LineStep = 20f;
    private const float SentenceGap = 4f;
    private const float TitleHeight = 18f;
    private const float VerbatimStep = 18f;
    private const float VerbatimGap = 10f;
    private const float BoxPadding = 12f;
    private const float BoxBar = 4f;
    private const float TextFromTheBar = 14f;
    private const float BoxGap = 12f;
    private const float FactStep = 25f;
    private const float FactLineStep = 18f;
    private const float FactLabelWidth = 112f;
    private const int FactLines = 2;

    private const float DescriptionGap = 6f;
    private const float GapAboveTheButton = 12f;

    // A description gives way before anything else, down to this, and at last down to one line.
    private const int MostDescriptionLines = 8;
    private const int LeastDescriptionLines = 3;

    // The step of a fact holds some air below its text, and the last one can do without.
    private const float AirBelowAFact = 4f;

    private const int SentenceLines = 4;

    // A reason can name many mods, and the player has to find them all.
    private const int MostReasonLines = 8;
    private const int MostVerbatimLines = 8;
    private const int LeastVerbatimLines = 4;

    // The longest list of boxes that is still read; what is beyond it stays in the log.
    private const int MostBoxes = 8;

    private readonly Share[] _shares = new Share[MostBoxes];
    private int _facts;
    private int _descriptionLines;

    private static float WidthInABox => MenuLayout.Details.Width - BoxBar - TextFromTheBar - BoxPadding;

    public void Draw(IUiCanvas canvas, MenuDetails details)
    {
        UiRect area = MenuLayout.Details;
        float y = area.Top;
        y += 25f * canvas.WrappedText(
            details.Name, area.Left, y + 18f, 25f, area.Width, maxLines: 2, MenuStyle.DetailsName, MenuStyle.High);
        if (details.Id.Length > 0)
        {
            canvas.Text(details.Id, area.Left, y + 11f, MenuStyle.DetailsId, MenuStyle.Low, area.Width);
            y += 18f;
        }

        int boxes = Math.Min(details.Boxes.Count, MostBoxes);
        float bottom = details.HasRestart ? MenuLayout.Restart.Top - GapAboveTheButton : area.Bottom;
        ShareTheRoom(canvas, details, boxes, bottom - y - BoxGap);
        if (_descriptionLines > 0)
        {
            y += DescriptionGap;
            y += LineStep * canvas.WrappedText(
                details.Description, area.Left, y + 15f, LineStep, area.Width, _descriptionLines, MenuStyle.Sentence, MenuStyle.Body);
        }
        y += BoxGap;
        for (int i = 0; i < boxes; i++)
        {
            if (_shares[i].IsLeftOut)
                continue;
            float height = HeightOf(canvas, details.Boxes[i], _shares[i]);
            DrawBox(canvas, details.Boxes[i], new UiRect(area.Left, y, area.Width, height), _shares[i]);
            y += height + BoxGap;
        }
        for (int n = 0; n < _facts; n++)
        {
            DetailsFact fact = details.Facts[n];
            canvas.Text(fact.Label, area.Left, y + 15f, MenuStyle.Fact, MenuStyle.Low, FactLabelWidth - 8f);
            canvas.WrappedText(
                fact.Value, area.Left + FactLabelWidth, y + 15f, FactLineStep, area.Width - FactLabelWidth, FactLines, MenuStyle.Fact,
                MenuStyle.Body);
            y += HeightOf(canvas, fact);
        }
    }

    /// <summary>
    /// Leaves out as little as there is no room for: first the description, down to a few lines, then the texts of
    /// others in the same way, then the facts, then the rest of those texts, the remarks, and the reasons but for the
    /// first, which then say how many more there are. What has happened to the mod gives way last, and after it only
    /// the description, down to one line.
    /// </summary>
    private void ShareTheRoom(IUiCanvas canvas, MenuDetails details, int boxes, float room)
    {
        for (int i = 0; i < boxes; i++)
            _shares[i].IsLeftOut = false;

        // A box that goes leaves more than was missing, so the others get another chance.
        while (!TryToShare(canvas, details, boxes, room))
        {
        }
    }

    /// <summary>Shares the room among the boxes that are not left out. False when it has left out one more.</summary>
    private bool TryToShare(IUiCanvas canvas, MenuDetails details, int boxes, float room)
    {
        room = GiveAll(canvas, details, boxes, room);
        _facts = details.Facts.Count;
        for (int n = 0; n < _facts; n++)
            room -= HeightOf(canvas, details.Facts[n]);
        _descriptionLines = details.Description.Length == 0
            ? 0
            : Math.Min(MostDescriptionLines, canvas.Fonts.CountLines(details.Description, MenuStyle.Sentence, MenuLayout.Details.Width));
        if (_descriptionLines > 0)
            room -= DescriptionGap + LineStep * _descriptionLines;

        ShortenTheDescription(LeastDescriptionLines, ref room);
        ShortenTheTextsOfOthers(boxes, LeastVerbatimLines, ref room);
        while (_facts > 0 && room < -AirBelowAFact)
            room += HeightOf(canvas, details.Facts[--_facts]);
        if (_facts > 0)
            return true;

        // Nothing follows the last box any more.
        room += BoxGap;
        ShortenTheTextsOfOthers(boxes, 1, ref room);
        Shorten(canvas, details, boxes, DetailsWeight.Remarks, ref room);
        if (room < 0f && LeaveOutTheLast(details, boxes, DetailsWeight.Remarks))
            return false;
        Shorten(canvas, details, boxes, DetailsWeight.Reasons, ref room);
        Shorten(canvas, details, boxes, DetailsWeight.News, ref room);
        if (room < 0f && LeaveOutTheLast(details, boxes, DetailsWeight.News))
            return false;

        ShortenTheDescription(1, ref room);

        // What was shortened last can have left more than was missing, too.
        for (int i = 0; i < boxes; i++)
        {
            if (details.Boxes[i].Weight == DetailsWeight.Reasons)
                BringReasonsBack(canvas, details.Boxes[i], ref _shares[i], ref room);
        }
        return true;
    }

    /// <summary>Gives every box that is not left out all it asks for, and returns the room that is left, or missing.</summary>
    private float GiveAll(IUiCanvas canvas, MenuDetails details, int boxes, float room)
    {
        for (int i = 0; i < boxes; i++)
        {
            DetailsBox box = details.Boxes[i];
            if (_shares[i].IsLeftOut)
            {
                _shares[i].VerbatimLines = 0;
                continue;
            }
            _shares[i] = new Share
            {
                Sentences = box.Sentences.Count,
                LinesOfASentence = box.Weight == DetailsWeight.Reasons ? MostReasonLines : SentenceLines,
                VerbatimLines = box.Verbatim is { Length: > 0 } text
                    ? Math.Min(MostVerbatimLines, canvas.Fonts.CountLines(text, MenuStyle.Verbatim, WidthInABox))
                    : 0,
                HasKind = box.VerbatimKind is not null,
            };
            room -= HeightOf(canvas, box, _shares[i]) + BoxGap;
        }
        return room;
    }

    private bool LeaveOutTheLast(MenuDetails details, int boxes, DetailsWeight weight)
    {
        for (int i = boxes - 1; i >= 0; i--)
        {
            if (details.Boxes[i].Weight != weight || _shares[i].IsLeftOut)
                continue;
            _shares[i].IsLeftOut = true;
            return true;
        }
        return false;
    }

    private void ShortenTheDescription(int least, ref float room)
    {
        while (room < 0f && _descriptionLines > least)
        {
            _descriptionLines--;
            room += LineStep;
        }
    }

    // The longest gives way first.
    private void ShortenTheTextsOfOthers(int boxes, int least, ref float room)
    {
        while (room < 0f && boxes > 0)
        {
            int longest = 0;
            for (int i = 1; i < boxes; i++)
            {
                if (_shares[i].VerbatimLines > _shares[longest].VerbatimLines)
                    longest = i;
            }
            if (_shares[longest].VerbatimLines <= least)
                return;
            _shares[longest].VerbatimLines--;
            room += VerbatimStep;
        }
    }

    private void Shorten(IUiCanvas canvas, MenuDetails details, int boxes, DetailsWeight weight, ref float room)
    {
        for (int i = boxes - 1; i >= 0; i--)
        {
            DetailsBox box = details.Boxes[i];
            if (box.Weight != weight || _shares[i].IsLeftOut)
                continue;
            float before = HeightOf(canvas, box, _shares[i]);
            while (room < 0f && Shorten(ref _shares[i]))
            {
                float after = HeightOf(canvas, box, _shares[i]);
                room += before - after;
                before = after;
            }
        }
    }

    // One step. False when nothing is left but the title and the first sentence.
    private static bool Shorten(ref Share share)
    {
        if (share.LinesOfASentence > SentenceLines)
            share.LinesOfASentence--;
        else if (share.Sentences > 1)
            share.Sentences--;
        else if (share.VerbatimLines > 0)
            share.VerbatimLines = 0;
        else if (share.HasKind)
            share.HasKind = false;
        else
            return false;
        return true;
    }

    private static void BringReasonsBack(IUiCanvas canvas, DetailsBox box, ref Share share, ref float room)
    {
        float before = HeightOf(canvas, box, share);
        while (share.Sentences < box.Sentences.Count)
        {
            Share longer = share with { Sentences = share.Sentences + 1 };
            float after = HeightOf(canvas, box, longer);
            if (after - before > room)
                return;
            room -= after - before;
            before = after;
            share = longer;
        }
    }

    private static float HeightOf(IUiCanvas canvas, DetailsFact fact)
        => FactStep + FactLineStep * (Math.Min(
            FactLines, canvas.Fonts.CountLines(fact.Value, MenuStyle.Fact, MenuLayout.Details.Width - FactLabelWidth)) - 1);

    private static float HeightOf(IUiCanvas canvas, DetailsBox box, in Share share)
    {
        float height = 2f * BoxPadding + TitleHeight;
        for (int n = 0; n < share.Sentences; n++)
        {
            int lines = canvas.Fonts.CountLines(box.Sentences[n], MenuStyle.Sentence, WidthInABox);
            height += SentenceGap + LineStep * Math.Min(share.LinesOfASentence, lines);
        }
        if (MoreIn(box, share) is not null)
            height += SentenceGap + LineStep;
        if (share.VerbatimLines > 0)
            height += VerbatimGap + VerbatimStep * share.VerbatimLines;
        if (share.HasKind)
            height += VerbatimStep;
        return height;
    }

    private static string? MoreIn(DetailsBox box, in Share share)
    {
        int leftOut = box.Sentences.Count - share.Sentences;
        return leftOut > 0 && leftOut <= box.More.Count ? box.More[leftOut - 1] : null;
    }

    private static void DrawBox(IUiCanvas canvas, DetailsBox box, in UiRect area, in Share share)
    {
        UiColour colour = MenuStyle.Of(box.Tone);
        canvas.Fill(area, MenuStyle.GroundOf(box.Tone));
        canvas.Fill(new UiRect(area.Left, area.Top, BoxBar, area.Height), colour);

        float left = area.Left + BoxBar + TextFromTheBar;
        float y = area.Top + BoxPadding;
        canvas.Text(box.Title, left, y + 13f, MenuStyle.BoxTitle, colour, WidthInABox);
        y += TitleHeight;
        for (int n = 0; n < share.Sentences; n++)
        {
            y += SentenceGap;
            y += LineStep * canvas.WrappedText(
                box.Sentences[n], left, y + 15f, LineStep, WidthInABox, share.LinesOfASentence, MenuStyle.Sentence, MenuStyle.High);
        }
        if (MoreIn(box, share) is { } more)
        {
            canvas.Text(more, left, y + SentenceGap + 15f, MenuStyle.Sentence, MenuStyle.Middle, WidthInABox);
            y += SentenceGap + LineStep;
        }
        if (share.VerbatimLines > 0)
        {
            y += VerbatimGap;
            y += VerbatimStep * canvas.WrappedText(
                box.Verbatim, left, y + 13f, VerbatimStep, WidthInABox, share.VerbatimLines, MenuStyle.Verbatim, MenuStyle.Middle);
        }
        if (share.HasKind)
            canvas.Text(box.VerbatimKind, left, y + 13f, MenuStyle.VerbatimKind, MenuStyle.Low, WidthInABox);
    }

    /// <summary>How much of a box is drawn.</summary>
    private struct Share
    {
        public bool IsLeftOut;
        public int Sentences;
        public int LinesOfASentence;
        public int VerbatimLines;
        public bool HasKind;
    }
}
