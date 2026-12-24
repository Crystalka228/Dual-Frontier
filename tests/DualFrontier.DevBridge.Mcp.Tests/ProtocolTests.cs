using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.DevBridge.Client.Tests;

namespace DualFrontier.DevBridge.Mcp.Tests;

/// <summary>The tools as the protocol lists them, and what they answer without an engine.</summary>
public sealed class ProtocolTests
{
    private static readonly string[] Names =
    [
        "game_start", "game_stop", "screenshot", "sim_pause", "sim_step", "camera", "key_send",
        "mouse_send", "entities_query", "component_read", "status", "log_tail", "frame_compare",
    ];

    [UnixFact]
    public async Task EveryTool_IsListedWithWhenToUseThemAndTheirParameters()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();

        JsonNode reply = await mcp.RequestAsync("tools/list", new JsonObject());

        JsonArray tools = reply["result"]!["tools"]!.AsArray();
        tools.Select(t => t!["name"]!.GetValue<string>()).Should().BeEquivalentTo(Names);
        foreach (JsonNode? tool in tools)
        {
            string name = tool!["name"]!.GetValue<string>();
            tool["description"]!.GetValue<string>().Length.Should().BeGreaterThan(60, name);
            tool["inputSchema"]!["type"]!.GetValue<string>().Should().Be("object", name);
            bool session = tool["inputSchema"]!["properties"]!.AsObject().ContainsKey("session");
            session.Should().Be(name != "game_start", name);
        }
    }

    [UnixFact]
    public async Task WithoutAnEngine_EveryToolSaysHowToStartOne()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();

        foreach ((string tool, object arguments) in new (string, object)[]
                 {
                     ("game_stop", new { session = "x" }),
                     ("screenshot", new { session = "x" }),
                     ("sim_pause", new { session = "x", paused = true }),
                     ("sim_step", new { session = "x", ticks = 1 }),
                     ("camera", new { session = "x" }),
                     ("key_send", new { session = "x", key = "F10" }),
                     ("mouse_send", new { session = "x", action = "move", x = 1, y = 1 }),
                     ("entities_query", new { session = "x" }),
                     ("component_read", new { session = "x", entity = "1:1", component = "A" }),
                     ("status", new { session = "x" }),
                     ("log_tail", new { session = "x" }),
                     ("frame_compare", new { session = "x", reference = "a" }),
                 })
        {
            ToolReply reply = await mcp.CallAsync(tool, arguments);

            reply.IsError.Should().BeTrue(tool);
            reply.Text.Should().Contain("no engine is running").And.Contain("game_start", tool);
        }

        (await mcp.CloseAsync()).Should().Be(0);
    }

    [UnixFact]
    public async Task AWrongParameter_IsAnsweredWithASentence()
    {
        using McpHarness mcp = new();
        await mcp.StartServerAsync();
        (string session, ToolReply started) = await mcp.StartGameAsync();
        started.IsError.Should().BeFalse(started.Text);

        foreach ((string tool, object arguments, string says) in new (string, object, string)[]
                 {
                     ("sim_step", new { session, ticks = 0 }, "`ticks` is a whole number from 1 to 1000"),
                     ("sim_step", new { session, ticks = 1001 }, "`ticks` is a whole number from 1 to 1000"),
                     ("sim_step", new { session, ticks = "many" }, "`ticks` is a whole number"),
                     ("sim_step", new { session, ticks = 1.5 }, "`ticks` is a whole number"),
                     ("sim_step", new { session }, "`ticks` is needed"),
                     ("sim_step", new { session, tick = 3 }, "no parameter `tick`"),
                     ("sim_step", new { ticks = 3 }, "`session` is needed"),
                     ("sim_step", new { session = "other", ticks = 3 }, $"the current one is {session}"),
                     ("sim_pause", new { session, paused = "yes" }, "`paused` is true or false"),
                     ("screenshot", new { session, max_width = 0 }, "`max_width` is a whole number"),
                     ("camera", new { session, zoom = 0 }, "`zoom` is a number above 0"),
                     ("camera", new { session, x = "left" }, "`x` is a number"),
                     ("key_send", new { session }, "`key` is needed"),
                     ("key_send", new { session, key = "F10", count = 101 }, "`count` is a whole number from 1 to 100"),
                     ("key_send", new { session, key = "F10", action = "hit" }, "tap, press or release"),
                     ("mouse_send", new { session, action = "click", x = -1, y = 2 }, "`x` is a whole number of 0 or more"),
                     ("mouse_send", new { session, action = "drag", x = 1, y = 2 }, "move, click or wheel"),
                     ("mouse_send", new { session, action = "move", x = 1, y = 2, count = 2 }, "belong to a click"),
                     ("mouse_send", new { session, action = "wheel", x = 1, y = 2 }, "the wheel needs `notches`"),
                     ("mouse_send", new { session, action = "wheel", x = 1, y = 2, notches = 0 }, "at least one notch"),
                     ("mouse_send", new { session, action = "click", x = 1, y = 2, notches = 1 }, "nothing else takes them"),
                     ("entities_query", new { session, limit = 0 }, "`limit` is a whole number from 1"),
                     ("component_read", new { session, entity = "first", component = "A" }, "index:version"),
                     ("component_read", new { session, entity = "1:1" }, "`component` is needed"),
                     ("log_tail", new { session, lines = 0 }, "`lines` is a whole number from 1"),
                     ("frame_compare", new { session, reference = "../out" }, "stays in the references directory"),
                     ("frame_compare", new { session, reference = "/etc/passwd" }, "stays in the references directory"),
                     ("frame_compare", new { session, reference = ".." }, "stays in the references directory"),
                     ("frame_compare", new { session, reference = "a.jpg" }, "stays in the references directory"),
                     ("frame_compare", new { session, reference = "a", tolerance = 256 }, "`tolerance` is a whole number from 0 to 255"),
                     ("nonsense", new { }, "there is no tool `nonsense`"),
                 })
        {
            ToolReply reply = await mcp.CallAsync(tool, arguments);

            reply.IsError.Should().BeTrue($"{tool} {says}");
            reply.Text.Should().StartWith("WRONG USE: ").And.Contain(says);
        }

        foreach ((string tool, object arguments, string says) in new (string, object, string)[]
                 {
                     ("game_start", new { paused = 1 }, "`paused` is true or false"),
                     ("game_start", new { expect_failure = "nothing" }, "names no failure"),
                     ("game_start", new { }, "an engine is already running"),
                 })
        {
            ToolReply reply = await mcp.CallAsync(tool, arguments);
            reply.Text.Should().StartWith("WRONG USE: ").And.Contain(says);
        }
    }
}
