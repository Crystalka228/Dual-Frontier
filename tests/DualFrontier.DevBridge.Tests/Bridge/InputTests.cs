using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.Runtime.Input;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>Keys and the mouse from the socket to a menu, through the queue and the router of the game.</summary>
public sealed class InputTests
{
    [Fact]
    public void TheNumbersOfTheModifiers_AreThoseOfTheContract()
    {
        ((uint)KeyModifiers.Shift).Should().Be(DevBridgeContract.ModifierShift);
        ((uint)KeyModifiers.Control).Should().Be(DevBridgeContract.ModifierControl);
        ((uint)KeyModifiers.Alt).Should().Be(DevBridgeContract.ModifierAlt);
    }

    [Fact]
    public void AKeyThatOpensTheMenu_IsTaken_AndSoIsAllThatFollows()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();

        Sent(Key(tool, "A")).Should().Be((2, 0), "the menu is closed");
        Sent(Key(tool, "f10")).Should().Be((2, 2));
        Sent(Key(tool, "Tab", DevBridgeContract.KeyPress, modifiers: 5, count: 3)).Should().Be((3, 3));
        Sent(Key(tool, "Tab", DevBridgeContract.KeyRelease)).Should().Be((1, 1));
        Sent(Key(tool, "Down", count: 2)).Should().Be((4, 4));

        const KeyModifiers Held = KeyModifiers.Shift | KeyModifiers.Alt;
        engine.Screen.Input.Seen.Should().Equal(
            new KeyPressedEvent(Runtime.Input.Key.A),
            new KeyPressedEvent(Runtime.Input.Key.F10), new KeyReleasedEvent(Runtime.Input.Key.F10),
            new KeyPressedEvent(Runtime.Input.Key.Tab, Held), new KeyPressedEvent(Runtime.Input.Key.Tab, Held, true),
            new KeyPressedEvent(Runtime.Input.Key.Tab, Held, true), new KeyReleasedEvent(Runtime.Input.Key.Tab),
            new KeyPressedEvent(Runtime.Input.Key.Down), new KeyReleasedEvent(Runtime.Input.Key.Down),
            new KeyPressedEvent(Runtime.Input.Key.Down), new KeyReleasedEvent(Runtime.Input.Key.Down));
    }

    [Fact]
    public void TheMouse_GoesToThePlaceFirst()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        Key(tool, "F10");
        engine.Screen.Input.Seen.Clear();

        Sent(Mouse(tool, 0, 0, DevBridgeContract.MouseMove)).Should().Be((1, 1));
        Sent(Mouse(tool, 1279, 719, DevBridgeContract.MouseClick, DevBridgeContract.ButtonRight, 2)).Should().Be((5, 5));
        Sent(Mouse(tool, 7, 8, DevBridgeContract.MouseWheel, count: -2)).Should().Be((3, 3));

        engine.Screen.Input.Seen.Should().Equal(
            new MouseMovedEvent(0, 0),
            new MouseMovedEvent(1279, 719),
            new MouseButtonEvent(MouseButton.Right, true, 1279, 719), new MouseButtonEvent(MouseButton.Right, false, 1279, 719),
            new MouseButtonEvent(MouseButton.Right, true, 1279, 719), new MouseButtonEvent(MouseButton.Right, false, 1279, 719),
            new MouseMovedEvent(7, 8), new MouseWheelEvent(-1, 7, 8), new MouseWheelEvent(-1, 7, 8));
    }

    [Fact]
    public void WhatIsOutsideOfTheContract_IsRefused_AndNothingIsSent()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();

        foreach (string name in new[] { "", "Unknown", "F13", "27", "A, B" })
            Key(tool, name).Status.Should().Be(DevBridgeStatus.CondNotFound, name);
        foreach (ToolClient.Reply reply in new[]
                 {
                     Key(tool, "A", action: 0), Key(tool, "A", action: 4), Key(tool, "A", modifiers: 8),
                     Key(tool, "A", count: 0), Key(tool, "A", count: 101),
                     Key(tool, "A", DevBridgeContract.KeyRelease, count: 2),
                     Key(tool, "A", DevBridgeContract.KeyRelease, modifiers: 1),
                     Mouse(tool, -1, 0, 1), Mouse(tool, 1280, 0, 1), Mouse(tool, 0, -1, 1), Mouse(tool, 0, 720, 1),
                     Mouse(tool, 0, 0, 0), Mouse(tool, 0, 0, 4), Mouse(tool, 0, 0, 1, count: 1), Mouse(tool, 0, 0, 1, button: 1),
                     Mouse(tool, 0, 0, 2, button: 0, count: 1), Mouse(tool, 0, 0, 2, button: 4, count: 1),
                     Mouse(tool, 0, 0, 2, button: 1, count: 0), Mouse(tool, 0, 0, 2, button: 1, count: 101),
                     Mouse(tool, 0, 0, 3, count: 0), Mouse(tool, 0, 0, 3, count: -101), Mouse(tool, 0, 0, 3, count: int.MinValue),
                     Mouse(tool, 0, 0, 3, button: 1, count: 1),
                 })
        {
            reply.Status.Should().Be(DevBridgeStatus.ErrInvalidArgument);
            reply.Text.Should().NotBe(BridgeText.For(DevBridgeStatus.ErrInvalidArgument), "the reason is said");
        }
        engine.Screen.Input.Seen.Should().BeEmpty();
    }

    /// <summary>The log of a run is all that is left of it, so a reader must see which input came from a tool.</summary>
    [Fact]
    public void EveryRequest_LeavesOneMarkedLineInTheLog()
    {
        TextWriter error = Console.Error;
        var written = new StringWriter();
        Console.SetError(TextWriter.Synchronized(written));
        try
        {
            using var engine = new EngineFixture();
            using ToolClient tool = engine.Attach();
            Key(tool, "F10", modifiers: DevBridgeContract.ModifierControl | DevBridgeContract.ModifierShift, count: 3);
            Mouse(tool, 5, 6, DevBridgeContract.MouseClick, DevBridgeContract.ButtonLeft, 1);
            Key(tool, "no key");
        }
        finally
        {
            Console.SetError(error);
        }

        List<string> lines = written.ToString().Split('\n').Where(line => line.StartsWith("[DEVBRIDGE] input: ")).ToList();
        lines.Select(line => line.TrimEnd('\r')).Should().Equal(
            "[DEVBRIDGE] input: key Control+Shift+F10, press and release, count 3; 6 events, 5 taken",
            "[DEVBRIDGE] input: mouse at 5, 6, click left, count 1; 3 events, 3 taken");
    }

    private static (uint Events, uint Taken) Sent(ToolClient.Reply reply)
    {
        reply.Status.Should().Be(DevBridgeStatus.Ok, reply.Text);
        var sent = reply.As<DevBridgeInputSent>();
        return (sent.Events, sent.Taken);
    }

    private static ToolClient.Reply Key(
        ToolClient tool, string name, uint action = DevBridgeContract.KeyPressAndRelease, uint modifiers = 0, uint count = 1)
    {
        byte[] text = Encoding.UTF8.GetBytes(name);
        return tool.Ask(
            DevBridgeOp.InputKey,
            ToolClient.Bytes(new DevBridgeInputKeyRequest
            {
                Action = action, Modifiers = modifiers, Count = count, NameLength = (uint)text.Length,
            }),
            text);
    }

    private static ToolClient.Reply Mouse(ToolClient tool, int x, int y, uint action, uint button = 0, int count = 0)
        => tool.Ask(DevBridgeOp.InputMouse, ToolClient.Bytes(new DevBridgeInputMouseRequest
        {
            X = x, Y = y, Action = action, Button = button, Count = count,
        }));
}
