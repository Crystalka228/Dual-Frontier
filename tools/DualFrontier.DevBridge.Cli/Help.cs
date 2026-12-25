using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Cli;

internal static class Help
{
    public static string Text =>
        $"""
        df-devbridge: start the game on a virtual display, look at it, step it and read it, from a shell.
        df-devbridge stands for: dotnet tools/DualFrontier.DevBridge.Cli/bin/Release/net10.0/DualFrontier.DevBridge.Cli.dll

        COMMANDS
          start [--paused] [--menu] [--gpu] [--build debug|release] [--launcher PATH]
                [--expect-failure CODE[:TEXT]] [--start-timeout SECONDS]
                                   start the game and keep it running between calls; with --menu it starts in its
                                   main menu, where no scene runs, and --paused then holds the first scene
          status                   the scene, tick, pause, health, mods, systems
          shot [--out FILE.png]    a picture of the window
          pause | resume           the bridge's hold on the pause
          step [N]                 run exactly N ticks ({Range(Limits.StepTicks)}, default 1) while paused
          camera [--x X] [--y Y] [--zoom Z]
                                   read the camera, or change the values given
          key NAME [--action tap|press|release] [--with control+shift+alt] [--count N]
                                   send a key: A to Z, Digit0 to Digit9, F1 to F12, Left, Right, Up, Down,
                                   Enter, Escape, Space, Tab, Backspace, Delete, Home, End, PageUp, PageDown,
                                   Shift, Control, Alt; tap, the default, is a press and a release; a press
                                   with a count is a held key that repeats; N {Range(Limits.InputCount)}, default 1
          move X Y                 move the mouse, in pixels from the upper left corner of the window
          click X Y [--button left|right|middle] [--count N]
                                   move there and click; N {Range(Limits.InputCount)}, default 1
          wheel X Y N              move there and turn the wheel N notches, {Range(Limits.WheelNotches)}, up is positive
          components               the component types with their names
          entities NAME [--offset N] [--limit N]
                                   the entities that hold a component; N {Range(Limits.Entities)}, default {Limits.DefaultEntities}
          read NAME ENTITY         one component of one entity; ENTITY is index:version
          log [--lines N] [--filter TEXT]
                                   the last lines the engine logged; works after it died;
                                   N {Range(Limits.LogLines)}, default {Limits.DefaultLogLines}
          compare REFERENCE.png [ACTUAL.png] [--tolerance 0..255] [--max-different N]
                  [--diff FILE.png] [--expect-difference]
                                   compare with a picture of now, or two files; with --expect-difference
                           a difference is as intended and equality a breakage
          stop [--force] [--quit-timeout SECONDS]
                                   end the game and judge the run

        EVERY COMMAND
          --json                   one JSON object, the verdict first
          --state DIR              where the run is kept (default $XDG_RUNTIME_DIR/df-devbridge)
          --wait SECONDS           how long to wait for the engine to take and answer a request

        The Launcher is looked for in src/DualFrontier.Launcher/bin of the repository around the current
        directory, the Release build first; --build takes the one build it names. --launcher or DF_LAUNCHER
        names another Launcher and cannot stand beside --build. It must be built with the bridge
        (-p:DevBridge=true). DF_DEVBRIDGE_STATE names the state directory.
        {LauncherLocator.RestartNote}

        VERDICT, always the first line, and the exit code
          AS INTENDED        0
          BREAKAGE           1     with what happened, where, why, the last picture and the end of the log
          WRONG USE          2     also a file you named that cannot be used, and a run that another command is
                                   ending; the run is as it was
          EXPECTED FAILURE   3     the failure you announced, and it was that one
        An announcement excuses one failure: a second one of the same kind is a BREAKAGE, and so is an announced
        failure that does not come. A line NOT WRITTEN below the verdict names a file that is missing. Failure codes:
        """ + "\n  " + string.Join(", ", FailureCodes.All) + "\n" +
        """

        EXAMPLES
          df-devbridge start --paused            # tick 0, nothing moves
          df-devbridge shot --out before.png
          df-devbridge step 30
          df-devbridge shot --out after.png
          df-devbridge compare before.png after.png --expect-difference
          df-devbridge components
          df-devbridge entities PositionComponent --limit 5
          df-devbridge read PositionComponent 3:1
          df-devbridge camera --zoom 2
          df-devbridge key F10
          df-devbridge click 1100 640
          df-devbridge stop

          # a test of a failure: the text must be in what is seen of it, for a crash also in its last log line
          df-devbridge start --expect-failure engine-crashed:OutOfMemory
          df-devbridge start --expect-failure degraded:the.id.of.a.mod
        """ + "\n";

    private static string Range(WholeNumber range) => $"{range.Minimum} to {range.Maximum}";
}
