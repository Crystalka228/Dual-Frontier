using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Ui;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>What the menu costs a frame: nothing when nothing moves, and no memory for a drawing.</summary>
[Collection("GameLoopSerial")]
public sealed class ModMenuAtRestTests
{
    [Fact]
    public void AMenuAtRest_KeepsItsDrawing_AndTakesNoMemory()
    {
        foreach (string scene in new[]
        {
            "mockup", "many-mods", "no-mods", "disk-failure", "refused", "mark-of-a-fault", "shipped-game", "marked-for-restart",
            "new-version", "refused-reload",
        })
        {
            using ScreenHarness screen = Scenes.All[scene](Language.Russian);
            screen.Frame();
            IUiView view = screen.Screen.View!;
            ulong before = view.Revision;

            LeastOf(() => screen.Frame()).Should().Be(0, scene);

            screen.Screen.View.Should().BeSameAs(view);
            view.Revision.Should().Be(before, scene);
        }
    }

    [Fact]
    public void AClosedMenu_TakesNoMemory()
    {
        using var screen = new ScreenHarness(Scenes.Game());

        LeastOf(() => screen.Frame()).Should().Be(0);
        screen.Screen.View.Should().BeNull();
    }

    /// <summary>During a transition the menu is drawn in every frame.</summary>
    [Fact]
    public void ADrawing_TakesNoMemory()
    {
        foreach (string scene in Scenes.All.Keys)
        {
            using ScreenHarness screen = Scenes.All[scene](Language.Russian);
            var canvas = new MeasuringCanvas(ScreenHarness.Fonts);
            if (screen.Screen.View is not { } view)
                continue;

            LeastOf(() => view.Draw(canvas)).Should().Be(0, scene);
        }
    }

    [Fact]
    public void ATransition_IsDrawnInEveryFrameToItsEnd_AndThenNoMore()
    {
        using var screen = new ScreenHarness(Scenes.Game(), transitions: 0.1);
        screen.Press(Key.F10);
        float first = screen.Picture.Entry.At(0d);
        first.Should().BeGreaterThan(0.3f, "the first picture shows the panel already");
        Moves(screen, frames: 6);

        screen.Press(Key.Down);
        screen.Picture.Selected.Should().Be(1, "the input does not wait");
        Moves(screen, frames: 6);
        screen.Press(Key.Space);
        screen.Picture.Plan.Should().NotBeEmpty();
        Moves(screen, frames: 6);

        string end = screen.Draw().ToString();
        screen.Frame().Draw().ToString().Should().Be(end);
    }

    /// <summary>The highlight, the handle and the panel are somewhere between while they are on their way.</summary>
    [Fact]
    public void WhatMoves_IsSeenOnItsWay()
    {
        using var screen = new ScreenHarness(Scenes.Game(), transitions: 0.1);
        var pictures = new HashSet<string>();
        screen.Press(Key.F10).GoTo(Scenes.Broken).Press(Key.Space);
        for (int i = 0; i < 5; i++)
            pictures.Add(screen.Frame().Draw().ToString());

        pictures.Count.Should().Be(5);
        using var off = new ScreenHarness(Scenes.Game());
        off.Press(Key.F10).GoTo(Scenes.Broken).Press(Key.Space);
        string at = off.Draw().ToString();
        off.Frame().Draw().ToString().Should().Be(at, "without transitions the first picture is the last");
        screen.Frame(1f).Draw().ToString().Should().Be(at, "both end alike");
    }

    private static void Moves(ScreenHarness screen, int frames)
    {
        ulong revision = screen.Screen.Revision;
        for (int i = 0; i < frames; i++)
        {
            screen.Frame().Screen.Revision.Should().NotBe(revision, $"frame {i} moves");
            revision = screen.Screen.Revision;
        }
        screen.Frame(0.05f).Frame();
        revision = screen.Screen.Revision;
        screen.Frame().Screen.Revision.Should().Be(revision, "it has arrived");
    }

    // The first run initializes, and a collection of another test adds the rest of a buffer to a later one.
    private static long LeastOf(Action action)
    {
        long least = long.MaxValue;
        for (int i = 0; i < 50 && least > 0; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return least;
    }

    /// <summary>Measures as the canvas of the card does and keeps nothing.</summary>
    private sealed class MeasuringCanvas(UiFonts fonts) : IUiCanvas
    {
        public UiRect Window { get; } = UiViewport.Fit(1280, 720).Window;

        public UiFonts Fonts => fonts;

        public void Fill(in UiRect area, UiColour colour, UiCut cut = default)
        {
        }

        public void Border(in UiRect area, float thickness, UiColour colour, UiCut cut = default)
        {
        }

        public void Line(float fromX, float fromY, float toX, float toY, float thickness, UiColour colour)
        {
        }

        public float Text(
            ReadOnlySpan<char> text, float x, float baseline, in UiTextStyle style, UiColour colour,
            float maxWidth = float.PositiveInfinity)
            => x + fonts.Measure(text[..fonts.Fit(text, style, maxWidth)], style);

        public void Clip(in UiRect area)
        {
        }

        public void Unclip()
        {
        }
    }
}
