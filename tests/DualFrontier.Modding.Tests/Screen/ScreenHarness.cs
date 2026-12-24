using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Ui;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>
/// The mod menu of the game over a real controller, without a window and a graphics card: a test presses keys and
/// clicks, lets frames pass, and reads what is drawn.
/// </summary>
internal sealed class ScreenHarness : IDisposable
{
    internal const float FrameTime = 1f / 60f;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly StringWriter _log = new();
    private readonly EngineLog _engineLog;
    private DiskMenu? _disk;

    /// <param name="mods">The mods and the disk; the harness disposes them.</param>
    /// <param name="language">What the menu speaks.</param>
    /// <param name="warnings">What the start has warned about.</param>
    /// <param name="transitions">How long a transition lasts; none by default, so that a frame shows its end.</param>
    /// <param name="controller">A controller over the engine of the mods, for a test that needs its own.</param>
    internal ScreenHarness(
        MenuHarness mods, Language language = Language.English, ValidationWarning[]? warnings = null, double transitions = 0d,
        ModMenuController? controller = null)
    {
        Mods = mods;
        Controller = controller ?? mods.Controller;
        _engineLog = new EngineLog(() => TextWriter.Null, () => _log);
        Texts = MenuTexts.In(language);
        Screen = new ModMenuScreen(
            new MenuEngine(
                Controller, () => Tick, () => mods.Engine.Faults.Revision, mods.Engine.Faults.ReadFaults,
                warnings ?? [], _engineLog),
            Texts, () => UiViewport.Fit(Window.Width, Window.Height), transitions);
    }

    /// <summary>The menu over real folders; the harness disposes them.</summary>
    internal static ScreenHarness Over(DiskMenu disk, Language language = Language.English)
        => new(new MenuHarness(), language, controller: disk.Controller) { _disk = disk };

    internal static UiFonts Fonts { get; } = UiFonts.Load(Path.Combine(Repository.Root, "assets", "fonts", "ui.dfatlas"));

    internal static IReadOnlyList<Language> Languages { get; } = Enum.GetValues<Language>();

    internal MenuHarness Mods { get; }

    /// <summary>The controller the menu is over: that of the mods, unless a test brought its own.</summary>
    internal ModMenuController Controller { get; }
    internal ModMenuScreen Screen { get; }
    internal MenuTexts Texts { get; }
    internal long Tick { get; set; } = 3000;
    internal (uint Width, uint Height) Window { get; set; } = (1280, 720);

    internal MenuPicture Picture => Screen.Picture;

    internal string Log
    {
        get
        {
            _engineLog.Flush();
            return _log.ToString();
        }
    }

    /// <summary>The selected row.</summary>
    internal MenuItem Selected => Picture.List.Items[Picture.Selected];

    internal ScreenHarness Press(Key key, KeyModifiers modifiers = KeyModifiers.None, bool repeat = false)
    {
        Screen.Take(new KeyPressedEvent(key, modifiers, repeat));
        return this;
    }

    internal ScreenHarness Frame(float seconds = FrameTime)
    {
        Controller.Update();
        Screen.Update(seconds);
        return this;
    }

    /// <summary>Frames until the commit has ended.</summary>
    internal ScreenHarness FinishCommit()
    {
        SpinWait.SpinUntil(() =>
        {
            Frame();
            return Controller.State != ModMenuState.Committing;
        }, Patience).Should().BeTrue();
        return this;
    }

    internal ScreenHarness Move(float x, float y)
    {
        (int pixelX, int pixelY) = Pixel(x, y);
        Screen.Take(new MouseMovedEvent(pixelX, pixelY));
        return this;
    }

    /// <summary>A press or a release of the left button at a place of the design.</summary>
    internal ScreenHarness Button(bool pressed, float x, float y, MouseButton button = MouseButton.Left)
    {
        (int pixelX, int pixelY) = Pixel(x, y);
        Screen.Take(new MouseButtonEvent(button, pressed, pixelX, pixelY));
        return this;
    }

    internal ScreenHarness Click(UiRect area)
    {
        (float x, float y) = MiddleOf(area);
        return Move(x, y).Button(true, x, y).Button(false, x, y);
    }

    internal ScreenHarness Wheel(int notches, UiRect over)
    {
        (float x, float y) = MiddleOf(over);
        (int pixelX, int pixelY) = Pixel(x, y);
        Screen.Take(new MouseWheelEvent(notches, pixelX, pixelY));
        return this;
    }

    /// <summary>Selects the row of a mod with the keys.</summary>
    internal ScreenHarness GoTo(string modId)
    {
        int row = Picture.List.IndexOf(modId);
        row.Should().BeGreaterThanOrEqualTo(0, $"there has to be a row of {modId}");
        while (Picture.Selected != row)
            Press(Picture.Selected < row ? Key.Down : Key.Up);
        return this;
    }

    /// <summary>Where a row lies in the design, whether it is in sight or not.</summary>
    internal UiRect RowOf(string modId)
    {
        MenuList list = Picture.List;
        float top = MenuLayout.List.Top - Picture.Scroll
            + MenuLayout.RowTop(list.IndexOf(modId), list.Items.Count, list.Group);
        return new UiRect(MenuLayout.List.Left, top, 300f, MenuLayout.RowHeight);
    }

    internal UiRect SwitchOf(string modId) => MenuLayout.SwitchAt(RowOf(modId).Top);

    internal RecordingCanvas Draw()
        => RecordingCanvas.Of(Screen.View ?? throw new InvalidOperationException("nothing is shown"), Fonts, Window.Width, Window.Height);

    /// <summary>What a player reads. The lines of a paragraph stand in one, as he reads them.</summary>
    internal string Read() => string.Join(' ', Draw().Texts);

    public void Dispose()
    {
        Mods.Dispose();
        _disk?.Dispose();
    }

    private static (float X, float Y) MiddleOf(UiRect area) => (area.Left + area.Width / 2f, area.Top + area.Height / 2f);

    private (int X, int Y) Pixel(float x, float y)
    {
        UiViewport viewport = UiViewport.Fit(Window.Width, Window.Height);
        return ((int)(viewport.OffsetX + x * viewport.Scale), (int)(viewport.OffsetY + y * viewport.Scale));
    }
}
