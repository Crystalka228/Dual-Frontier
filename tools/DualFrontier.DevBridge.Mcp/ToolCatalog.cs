using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Verdicts;
using ModelContextProtocol.Protocol;

namespace DualFrontier.DevBridge.Mcp;

/// <summary>The tools as the protocol lists them: when to use each, what comes back, and its parameters.</summary>
internal static class ToolCatalog
{
    /// <summary>The width a picture may be scaled down to.</summary>
    public static WholeNumber PictureWidth { get; } = new(1);

    private static readonly (string Name, JsonObject Schema) Session =
        ("session", Text("The session that game_start returned."));

    public static IList<Tool> Tools { get; } =
    [
        Define(
            "game_start",
            "Start the game on a virtual display and attach to it. Use this first; the other tools need the " +
            "session it returns. Returns a verdict, the session, the engine's process and contract version and " +
            "the tick. One engine at a time: end it with game_stop before the next start.",
            [],
            ("paused", Flag("Start paused at tick 0, so that nothing moves until sim_step or sim_pause. Default true.")),
            ("menu", Flag(
                "Start in the main menu, where no scene runs: pictures, keys, the mouse, status and the log work, and " +
                "what asks the simulation is refused. paused then holds the first scene. Default false: straight into " +
                "a scene.")),
            ("gpu", Flag("Draw on the real graphics card. Default false: the software driver, which gives equal pictures.")),
            ("build", Text(
                "debug or release: start that build of the Launcher only. Default: release, and debug where there " +
                $"is no release build. {LauncherLocator.RestartNote}")),
            ("expect_failure", Text(
                "Announce the one failure the run is meant to show, as code or code:text (the text must occur in " +
                "what is seen of it: the mod and its message, the picture's name, for a crash the exit code or the " +
                $"last word in the log). Codes: {string.Join(", ", FailureCodes.All)}. The verdict is then EXPECTED " +
                "FAILURE, and BREAKAGE if it does not happen or a second failure comes."))),
        Define(
            "game_stop",
            "Ask the engine to quit and judge the whole run. Use when done, also after a crash. Returns the " +
            "final verdict with where and why, the last picture's path, the end of the log, the exit code and " +
            "how the engine ended.",
            [Session.Name],
            Session),
        Define(
            "screenshot",
            "See the game: the picture of the current frame as a PNG image, with its tick, frame number and size. " +
            "Use after game_start, sim_step or camera.",
            [Session.Name],
            Session,
            ("max_width", Number(
                "Scale the picture down by a whole factor until it is at most this wide, keeping pixels sharp; " +
                "the answer says so. Small details of one or two pixels can vanish. Default: full size.", PictureWidth))),
        Define(
            "sim_pause",
            "Pause the simulation (paused=true) or release the pause this bridge holds (paused=false). Returns " +
            "the tick reached and who still pauses it. The pause is answered after the running tick.",
            [Session.Name, "paused"],
            Session,
            ("paused", Flag("true to pause, false to release."))),
        Define(
            "sim_step",
            "Run this many ticks while paused and stop again; a step that ran fewer is a BREAKAGE. Use it to see what changes over time, " +
            "with screenshot or component_read before and after. Returns the tick before and after.",
            [Session.Name, "ticks"],
            Session,
            ("ticks", Number($"Ticks to run, {Range(Limits.StepTicks)}.", Limits.StepTicks))),
        Define(
            "camera",
            "Read the camera, or move and zoom it before a screenshot. Without x, y and zoom it only reads. " +
            "Returns position, zoom and window size.",
            [Session.Name],
            Session,
            ("x", Number("Horizontal position; unchanged when left out.")),
            ("y", Number("Vertical position; unchanged when left out.")),
            ("zoom", Number("Zoom above 0; unchanged when left out."))),
        Define(
            "key_send",
            "Press a key of the game, as a player would, and take a screenshot to see what it did. Returns how many " +
            "events the game got and how many something open on its screen took. Works while the simulation is paused.",
            [Session.Name, "key"],
            Session,
            ("key", Text(
                "The key by its place on an English keyboard: A to Z, Digit0 to Digit9, F1 to F12, Left, Right, Up, " +
                "Down, Enter, Escape, Space, Tab, Backspace, Delete, Home, End, PageUp, PageDown, Shift, Control, Alt.")),
            ("action", Text("tap (a press and a release, the default), press or release.")),
            ("modifiers", Text("Keys held beside it: control, shift, alt, joined by a plus. Default none.")),
            ("count", Number(
                $"How often, {Range(Limits.InputCount)}. Default 1. A press with a count is a held key that repeats.",
                Limits.InputCount))),
        Define(
            "mouse_send",
            "Move the mouse of the game to a place in its window, and click or turn the wheel there. The place is in " +
            "pixels of a screenshot in full size. Returns what key_send returns.",
            [Session.Name, "action", "x", "y"],
            Session,
            ("action", Text("move, click or wheel. A click and the wheel move to the place first.")),
            ("x", Number("Pixels from the left edge of the window.", Limits.Pixel)),
            ("y", Number("Pixels from the upper edge of the window.", Limits.Pixel)),
            ("button", Text("For a click: left (the default), right or middle.")),
            ("count", Number($"For a click: how often, {Range(Limits.InputCount)}. Default 1.", Limits.InputCount)),
            ("notches", Number(
                $"For the wheel: {Range(Limits.WheelNotches)} and not 0, positive for up.", Limits.WheelNotches))),
        Define(
            "entities_query",
            "Find entities. With component: the entities that hold it, as index:version, with the total. " +
            "Without: the number of entities and the list of component types with their row counts, which is " +
            "where the component names come from.",
            [Session.Name],
            Session,
            ("component", Text("A component type name, as the list without it shows.")),
            ("limit", Number($"Entities to return, {Range(Limits.Entities)}. Default {Limits.DefaultEntities}.", Limits.Entities)),
            ("offset", Number("Entities to skip. Default 0.", Limits.Offset))),
        Define(
            "component_read",
            "Read one component of one entity, field by field. Use entities_query to find the entity and the " +
            "component name.",
            [Session.Name, "entity", "component"],
            Session,
            ("entity", Text("The entity as index:version, as entities_query returns it.")),
            ("component", Text("The component type name."))),
        Define(
            "status",
            "Health of the engine: whether a scene runs and how many have started, tick, paused or running, faults " +
            "with advice, mods and systems. Use when something looks wrong, or to check a mod loaded.",
            [Session.Name],
            Session),
        Define(
            "log_tail",
            "The last lines the game logged, also after it died. Use to find the cause of a breakage or a mod's " +
            "messages.",
            [Session.Name],
            Session,
            ("lines", Number($"Lines to return, {Range(Limits.LogLines)}. Default {Limits.DefaultLogLines}.", Limits.LogLines)),
            ("contains", Text("Only lines that contain this text (case matters)."))),
        Define(
            "frame_compare",
            "Compare the current picture with a saved reference PNG, or save the current picture as one. Use to " +
            "check that a change did or did not alter the picture. Returns a verdict, how many pixels differ, " +
            "and a PNG that marks them in magenta when they do.",
            [Session.Name, "reference"],
            Session,
            ("reference", Text("The reference's file name, with or without .png; files live in the server's references directory.")),
            ("save_reference", Flag("Save the current picture under that name, replacing one, and compare nothing.")),
            ("tolerance", Number($"How far apart a channel may be, {Range(Limits.Tolerance)}. Default 0.", Limits.Tolerance)),
            ("max_different", Number("How many pixels may differ by more than the tolerance. Default 0.", Limits.DifferentPixels)),
            ("expect_difference", Flag("The pictures are meant to differ: a difference is then AS INTENDED, equality BREAKAGE."))),
    ];

    /// <summary>The names of a tool's parameters, or null when there is no such tool.</summary>
    public static IReadOnlyCollection<string>? ParametersOf(string tool)
        => Tools.FirstOrDefault(t => t.Name == tool) is Tool found
            ? found.InputSchema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList()
            : null;

    private static Tool Define(
        string name, string description, string[] required, params (string Name, JsonObject Schema)[] parameters)
    {
        JsonObject properties = new();
        foreach ((string parameter, JsonObject schema) in parameters)
        {
            properties[parameter] = schema.DeepClone();
        }

        JsonObject input = new()
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray(required.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray()),
            ["additionalProperties"] = false,
        };
        return new Tool
        {
            Name = name,
            Description = description,
            InputSchema = JsonSerializer.SerializeToElement(input),
        };
    }

    private static JsonObject Text(string description) => new() { ["type"] = "string", ["description"] = description };

    private static JsonObject Flag(string description) => new() { ["type"] = "boolean", ["description"] = description };

    private static JsonObject Number(string description) => new() { ["type"] = "number", ["description"] = description };

    private static JsonObject Number(string description, WholeNumber range)
    {
        JsonObject schema = new() { ["type"] = "integer", ["description"] = description, ["minimum"] = range.Minimum };
        if (range.Maximum != int.MaxValue)
        {
            schema["maximum"] = range.Maximum;
        }

        return schema;
    }

    private static string Range(WholeNumber range) => $"{range.Minimum} to {range.Maximum}";
}
