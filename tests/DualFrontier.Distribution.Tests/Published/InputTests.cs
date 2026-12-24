using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Replies;
using Xunit;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>A tool that presses keys of the published game and uses its mouse, on a virtual display.</summary>
public sealed class InputTests
{
    [PublishedFact(PublishedKind.WithTheBridge, starts: true)]
    public async Task WhatAToolSends_ReachesTheGame_AndIsMarkedInItsLog()
    {
        using var copy = new GameCopy(PublishedKind.WithTheBridge);
        EngineStart start = await EngineProcess.StartAsync(new EngineProcessOptions
        {
            RunDirectory = copy.Elsewhere,
            // Given as a command, because the client starts a Launcher that it is given in the folder of the game.
            EngineCommand = [DotnetHost.Path, Path.Combine(copy.Folder, LauncherLocator.LauncherDll)],
            StartTimeout = TimeSpan.FromMinutes(1),
        });
        start.Started.Should().BeTrue(start.Refusal ?? $"{start.Failure}");
        await using EngineRun run = start.Run!;
        await using DevBridgeClient client = start.Client!;

        InputSent key = Value(await client.SendKeyAsync(KeyInput.Read("F10", action: null, modifiers: null, count: null)));
        InputSent click = Value(await client.SendMouseAsync(MouseInput.Click(1100, 640, button: null, count: null)));
        BridgeResult<InputSent> outside = await client.SendMouseAsync(MouseInput.Move(1280, 0));
        IReadOnlyList<string> log = Value(await client.LogTailAsync(10, "[DEVBRIDGE] input: "));
        Value(await client.QuitAsync());
        int? exitCode = await run.WaitForExitAsync(TimeSpan.FromMinutes(1));

        exitCode.Should().Be(0, "it was asked to end");
        // F10 opens the mod menu, which has the keyboard and the mouse from then on.
        key.Should().Match<InputSent>(sent => sent.Events == 2 && sent.Taken == 2);
        click.Should().Match<InputSent>(sent => sent.Events == 3 && sent.Taken == 3);
        outside.IsOk.Should().BeFalse();
        outside.Message.Should().Contain("1280 by 720");
        log.Should().HaveCount(2);
        log[0].Should().StartWith("[DEVBRIDGE] input: key F10, press and release, count 1; 2 events");
        log[1].Should().StartWith("[DEVBRIDGE] input: mouse at 1100, 640, click left, count 1; 3 events");
    }

    private static T Value<T>(BridgeResult<T> answer)
    {
        answer.IsOk.Should().BeTrue(answer.Message);
        return answer.Value!;
    }
}
