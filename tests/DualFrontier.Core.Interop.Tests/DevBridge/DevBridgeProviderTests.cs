using System;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using Xunit;

namespace DualFrontier.Core.Interop.Tests.DevBridge;

/// <summary>
/// The managed wrapper over a table, driven through the function pointer of a
/// managed provider.
/// </summary>
public unsafe class DevBridgeProviderTests
{
    [Fact]
    public void Request_and_reply_pass_through_the_function_pointer()
    {
        uint unused = 0;
        var provider = new DevBridgeProvider(ManagedTable.Over(&unused));
        byte[] reply = new byte[8];

        DevBridgeStatus status = provider.Call(DevBridgeOp.Hello, [1, 2, 3], reply, out int length);

        status.Should().Be(DevBridgeStatus.Ok);
        length.Should().Be(3);
        reply.Should().Equal(1, 2, 3, 0, 0, 0, 0, 0);
    }

    [Fact]
    public void Empty_spans_are_a_lawful_call()
    {
        uint unused = 0;
        var provider = new DevBridgeProvider(ManagedTable.Over(&unused));

        provider.Call(DevBridgeOp.Hello, [], [], out int empty).Should().Be(DevBridgeStatus.Ok);
        provider.Call(DevBridgeOp.Hello, [1, 2], [], out int needed).Should().Be(DevBridgeStatus.CondBufferTooSmall);
        provider.Call(DevBridgeOp.Quit, [], [], out int none).Should().Be(DevBridgeStatus.ErrUnsupported);

        empty.Should().Be(0);
        needed.Should().Be(2);
        none.Should().Be(0);
    }

    [Fact]
    public void Growing_call_ends_with_a_buffer_that_holds_the_reply()
    {
        uint size = 5000;
        var provider = new DevBridgeProvider(ManagedTable.Over(&size));
        byte[] buffer = [];

        DevBridgeStatus status = provider.CallGrowing(DevBridgeOp.Status, [], ref buffer, out int length);

        status.Should().Be(DevBridgeStatus.Ok);
        length.Should().BeGreaterThan(5000, "the reply grew between two calls");
        buffer.Length.Should().BeGreaterThanOrEqualTo(length);
    }

    [Fact]
    public void Reply_beyond_the_limit_of_a_message_is_not_allocated()
    {
        uint size = DevBridgeContract.MaxPayloadBytes + 1;
        var provider = new DevBridgeProvider(ManagedTable.Over(&size));
        byte[] buffer = new byte[16];

        DevBridgeStatus status = provider.CallGrowing(DevBridgeOp.Status, [], ref buffer, out int length);

        status.Should().Be(DevBridgeStatus.CondBufferTooSmall);
        length.Should().Be((int)size);
        buffer.Length.Should().Be(16);
    }

    [Fact]
    public void Table_this_build_cannot_use_is_refused()
    {
        uint unused = 0;
        DevBridgeTable good = ManagedTable.Over(&unused);
        DevBridgeTable older = good;
        older.StructSize--;
        DevBridgeTable otherMajor = good;
        otherMajor.Version = (DevBridgeContract.VersionMajor + 1) << 16;
        DevBridgeTable newerMinor = good;
        newerMinor.Version++;
        DevBridgeTable empty = good;
        empty.Call = null;

        Open(older).Should().Throw<ArgumentException>().WithMessage("*bytes long*");
        Open(otherMajor).Should().Throw<ArgumentException>().WithMessage("*contract 2.0*");
        Open(empty).Should().Throw<ArgumentException>().WithMessage("*no function*");
        Open(newerMinor).Should().NotThrow();
    }

    private static Action Open(DevBridgeTable table) => () => _ = new DevBridgeProvider(table);
}
