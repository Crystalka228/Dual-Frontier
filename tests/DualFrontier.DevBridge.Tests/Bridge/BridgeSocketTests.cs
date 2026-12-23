using System;
using System.IO;
using System.Net.Sockets;
using System.Runtime.Versioning;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Bridge;

[UnsupportedOSPlatform("windows")]
public sealed class BridgeSocketTests : IDisposable
{
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("df-devbridge-tests-");

    private string SocketPath => Path.Combine(_directory.FullName, "engine.sock");

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public void AMissingDirectory_IsMadePrivate_AndTheSocketGoesWithItsListener()
    {
        string path = Path.Combine(_directory.FullName, "run", "engine.sock");

        using (BridgeSocket.Listen(path))
        {
            File.GetUnixFileMode(Path.GetDirectoryName(path)!).Should().Be(Private);
            File.Exists(path).Should().BeTrue();
        }

        File.Exists(path).Should().BeFalse();
    }

    [Theory]
    [InlineData(UnixFileMode.GroupRead)]
    [InlineData(UnixFileMode.OtherExecute)]
    [InlineData(UnixFileMode.OtherWrite | UnixFileMode.StickyBit)]
    public void ADirectoryOpenToOthers_IsRefused(UnixFileMode more)
    {
        File.SetUnixFileMode(_directory.FullName, Private | more);

        BridgeSocket.Refusal(SocketPath).Should().Contain("open to other users").And.Contain("chmod 700");
        Action listen = () => BridgeSocket.Listen(SocketPath);
        listen.Should().Throw<DevBridgeRefusedException>();
        File.Exists(SocketPath).Should().BeFalse();
    }

    [Fact]
    public void ASocketWithoutAnEngine_IsReplaced()
    {
        LeaveSocketOfADeadEngine();

        BridgeSocket.Refusal(SocketPath).Should().BeNull();
        using Socket listener = BridgeSocket.Listen(SocketPath);
        using var tool = new ToolClient(SocketPath);
    }

    [Fact]
    public void ASocketWithAnEngine_IsLeftToIt()
    {
        using Socket listener = BridgeSocket.Listen(SocketPath);

        BridgeSocket.Refusal(SocketPath).Should().Contain("another engine answers");
        using var tool = new ToolClient(SocketPath);
    }

    [Fact]
    public void APlainFile_IsRefusedAndStays()
    {
        File.WriteAllText(SocketPath, "notes");

        BridgeSocket.Refusal(SocketPath).Should().Contain("not a socket");
        File.ReadAllText(SocketPath).Should().Be("notes");
    }

    [Fact]
    public void APathTheSystemCannotHold_IsRefusedBeforeAnythingIsMade()
    {
        string directory = Path.Combine(_directory.FullName, new string('d', 100));

        BridgeSocket.Refusal(Path.Combine(directory, "engine.sock")).Should().Contain("longer than");
        Directory.Exists(directory).Should().BeFalse();
    }

    // A listener that is disposed takes its file along, so the file is moved away meanwhile.
    private void LeaveSocketOfADeadEngine()
    {
        string aside = SocketPath + ".aside";
        using (BridgeSocket.Listen(SocketPath))
            File.Move(SocketPath, aside);
        File.Move(aside, SocketPath);
        File.Exists(SocketPath).Should().BeTrue();
    }
}
