using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Tests;
using DualFrontier.DevBridge.Client.Tests.Fakes;

namespace DualFrontier.DevBridge.Mcp.Tests;

/// <summary>What one tool call answered.</summary>
internal sealed record ToolReply(bool IsError, string Text, IReadOnlyList<byte[]> Images)
{
    public string First => Text.Split('\n')[0];
}

/// <summary>
/// The built server as a process, spoken to in JSON-RPC over its pipes, with shell scripts in place of
/// the display and the engine and a fake engine on the socket the server names. Every line the server
/// writes to standard output must be a message of the protocol.
/// </summary>
internal sealed class McpHarness : IDisposable
{
    /// <summary>What the scripts print on their standard output; it must never reach the protocol.</summary>
    public const string Noise = "noise-from-the-engine";

    // Generous: the machine is shared and a start runs several processes.
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(3);

    private readonly TempDirectory _directory = new();
    private readonly CancellationTokenSource _end = new();
    private readonly Dictionary<int, JsonNode> _early = new();
    private Process? _server;
    private Task? _watch;
    private FakeEngine? _engine;
    private int _lastId;

    public McpHarness()
    {
        File.WriteAllText(
            At("display.sh"), $"echo '{Noise}'\nprintf '7\\n' >&4\nexec sleep 600\n");
        WriteEngine("");
    }

    public string State => At("state");

    public FakeEngine Engine => _engine!;

    public Action<FakeEngine>? Prepare { get; set; }

    /// <summary>With no fake engine behind the socket the start waits.</summary>
    public bool ServeSocket { get; set; } = true;

    public Process Server => _server!;

    /// <summary>False leaves the Launcher to the server, as when it is configured for real.</summary>
    public bool ScriptedEngine { get; set; } = true;

    public string At(string name) => _directory.File(name);

    /// <summary>The engine script; <paramref name="first"/> runs before it waits for its end.</summary>
    public void WriteEngine(string first) => File.WriteAllText(
        At("engine.sh"),
        "d=$(dirname \"$0\")\n" +
        $"echo '{Noise}'\n" +
        $"echo '{{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":\"{Noise}\"}}'\n" +
        "echo '[Mod:a] loaded'\n" +
        first +
        "printf '%s\\n' \"$@\" >\"$d/args.partial\"; mv \"$d/args.partial\" \"$d/args\"\n" +
        "while [[ ! -s $d/exit ]]; do sleep 0.05; done\n" +
        "read -r code <\"$d/exit\"; rm \"$d/exit\"\n" +
        "if [[ $code != 0 ]]; then echo '[FATAL] the main loop failed: boom' >&2; fi\n" +
        "exit \"$code\"\n");

    public void Exit(int code)
    {
        File.WriteAllText(At("exit.partial"), code + "\n");
        File.Move(At("exit.partial"), At("exit"), overwrite: true);
    }

    public async Task StartServerAsync(params string[] extra)
    {
        string root = Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? "";
        string dotnet = File.Exists(Path.Combine(root, "dotnet")) ? Path.Combine(root, "dotnet") : "dotnet";
        ProcessStartInfo start = new(dotnet)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = _directory.Path,
        };
        foreach (string word in (string[])
                 [
                     Path.Combine(AppContext.BaseDirectory, "DualFrontier.DevBridge.Mcp.dll"),
                     "--state", State, "--display-script", At("display.sh"),
                     .. ScriptedEngine ? ["--engine-script", At("engine.sh")] : Array.Empty<string>(), .. extra,
                 ])
        {
            start.ArgumentList.Add(word);
        }

        _server = Process.Start(start)!;
        _server.ErrorDataReceived += (_, _) => { };
        _server.BeginErrorReadLine();

        JsonNode reply = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" },
        });
        reply["result"]!["serverInfo"]!["name"]!.GetValue<string>().Should().Be("df-devbridge");
        await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" });
    }

    public async Task<JsonNode> RequestAsync(string method, JsonObject parameters)
        => await ReplyAsync(await SendRequestAsync(method, parameters));

    public async Task<ToolReply> CallAsync(string tool, object? arguments = null)
        => await AnswerAsync(await SendCallAsync(tool, arguments));

    /// <summary>Sends a call without waiting; its number goes to <see cref="AnswerAsync"/> or <see cref="CancelAsync"/>.</summary>
    public Task<int> SendCallAsync(string tool, object? arguments = null)
        => SendRequestAsync("tools/call", new JsonObject
        {
            ["name"] = tool,
            ["arguments"] = JsonSerializer.SerializeToNode(arguments ?? new { }),
        });

    /// <summary>What a client sends that no longer wants the answer.</summary>
    public Task CancelAsync(int id) => SendAsync(new JsonObject
    {
        ["jsonrpc"] = "2.0", ["method"] = "notifications/cancelled", ["params"] = new JsonObject { ["requestId"] = id },
    });

    public async Task<ToolReply> AnswerAsync(int id)
    {
        JsonNode message = await ReplyAsync(id);
        message["error"].Should().BeNull("a tool answers, it does not fail the protocol: {0}", message.ToJsonString());
        JsonNode result = message["result"]!;
        string text = string.Join('\n', result["content"]!.AsArray()
            .Where(c => c!["type"]!.GetValue<string>() == "text")
            .Select(c => c!["text"]!.GetValue<string>()));
        byte[][] images = result["content"]!.AsArray()
            .Where(c => c!["type"]!.GetValue<string>() == "image")
            .Select(c =>
            {
                c!["mimeType"]!.GetValue<string>().Should().Be("image/png");
                return Convert.FromBase64String(c["data"]!.GetValue<string>());
            })
            .ToArray();
        return new ToolReply(result["isError"]?.GetValue<bool>() ?? false, text, images);
    }

    private async Task<int> SendRequestAsync(string method, JsonObject parameters)
    {
        int id = ++_lastId;
        await SendAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters,
        });
        return id;
    }

    // Answers of calls that overlap come in any order; one that is not asked for yet is put aside.
    private async Task<JsonNode> ReplyAsync(int id)
    {
        while (true)
        {
            if (_early.Remove(id, out JsonNode? early))
            {
                return early;
            }

            string line = await _server!.StandardOutput.ReadLineAsync().WaitAsync(Patience)
                ?? throw new InvalidOperationException($"the server ended before it answered request {id}");
            JsonNode message = Message(line);
            if (message["id"] is JsonNode answered)
            {
                _early.Add(answered.GetValue<int>(), message);
            }
        }
    }

    /// <summary>Starts an engine and returns the session and the answer.</summary>
    public async Task<(string Session, ToolReply Reply)> StartGameAsync(object? arguments = null)
    {
        File.Delete(At("args"));
        _watch = ServeAsync();
        ToolReply reply = await CallAsync("game_start", arguments);
        string? line = reply.Text.Split('\n').FirstOrDefault(l => l.StartsWith("session: ", StringComparison.Ordinal));
        return (line?["session: ".Length..] ?? "", reply);
    }

    /// <summary>The processes of a session, from the record its keeper writes.</summary>
    public ProcessIdentity?[] Processes(string session)
    {
        EngineRun run = EngineRun.Open(Path.Combine(State, "runs", session), default);
        return [run.Engine, run.Display];
    }

    /// <summary>Closes the client's end and returns the server's exit code.</summary>
    public async Task<int> CloseAsync()
    {
        _server!.StandardInput.Close();
        while (await _server.StandardOutput.ReadLineAsync().WaitAsync(Patience) is string line)
        {
            Message(line);
        }

        await _server.WaitForExitAsync().WaitAsync(Patience);
        return _server.ExitCode;
    }

    public void Dispose()
    {
        _end.Cancel();
        if (_server is { HasExited: false })
        {
            // A server that a failed test left behind; its keeper ends the engine when it dies.
            _server.Kill();
            _server.WaitForExit();
        }

        _server?.Dispose();
        _engine?.Dispose();
        _directory.Dispose();
    }

    // A line the engine printed is not JSON, or it is the forged reply of the engine script, whose result is
    // the bare noise. Log lines quoted inside an answer are part of a message and lawful.
    private static JsonNode Message(string line)
    {
        line.Should().StartWith("{", "standard output carries the protocol and nothing else");
        JsonNode message = JsonNode.Parse(line)!;
        message["jsonrpc"]!.GetValue<string>().Should().Be("2.0");
        if (message["result"] is JsonNode result)
        {
            result.Should().BeOfType<JsonObject>("standard output carries the protocol and nothing else");
        }

        return message;
    }

    private async Task SendAsync(JsonObject message)
    {
        await _server!.StandardInput.WriteLineAsync(message.ToJsonString());
        await _server.StandardInput.FlushAsync();
    }

    private async Task ServeAsync()
    {
        while (!_end.IsCancellationRequested && !File.Exists(At("args")))
        {
            await Task.Delay(20);
        }

        if (_end.IsCancellationRequested || !ServeSocket)
        {
            return;
        }

        string socket = File.ReadAllLines(At("args"))
            .First(a => a.StartsWith("--dev-bridge=", StringComparison.Ordinal))["--dev-bridge=".Length..];
        _engine?.Dispose();
        _engine = new FakeEngine(socket)
        {
            Quit = () => Exit(0), Paused = File.ReadAllLines(At("args")).Contains("--dev-bridge-paused") ? 1 : 0,
        };
        Prepare?.Invoke(_engine);
    }
}
