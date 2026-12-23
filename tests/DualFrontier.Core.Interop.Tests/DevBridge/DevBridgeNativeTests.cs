using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using AwesomeAssertions;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.Core.Interop.Marshalling;
using Xunit;

namespace DualFrontier.Core.Interop.Tests.DevBridge;

/// <summary>
/// The native provider as managed code reaches it. What each operation refuses is
/// covered by the native self-test, which needs no managed side.
/// </summary>
public unsafe class DevBridgeNativeTests
{
    private struct Wide
    {
        public int A;
        public int B;
    }

    [Fact]
    public void Open_agrees_with_what_the_loaded_library_exports()
    {
        using var world = new NativeWorld();

        bool opened = DevBridgeNative.TryOpen(world, out DevBridgeProvider? provider);

        opened.Should().Be(BridgeLibraryFactAttribute.BuiltIn);
        (provider is not null).Should().Be(opened);
    }

    [Fact]
    public void Library_without_the_symbol_reads_as_not_built_in()
    {
        using var world = new NativeWorld();

        bool opened = DevBridgeNative.TryOpen(
            world,
            (_, _) => throw new EntryPointNotFoundException("df_devbridge_native_table"),
            out DevBridgeProvider? provider);

        opened.Should().BeFalse();
        provider.Should().BeNull();
    }

    [Fact]
    public void Missing_library_and_refused_table_are_failures()
    {
        using var world = new NativeWorld();

        Action noLibrary = () => DevBridgeNative.TryOpen(
            world, (_, _) => throw new DllNotFoundException(), out _);
        Action refused = () => DevBridgeNative.TryOpen(
            world, (_, _) => (int)DevBridgeStatus.ErrSizeMismatch, out _);

        noLibrary.Should().Throw<DllNotFoundException>();
        refused.Should().Throw<InvalidOperationException>().WithMessage("*ErrSizeMismatch*");
    }

    [Fact]
    public void Disposed_world_is_refused()
    {
        var world = new NativeWorld();
        world.Dispose();

        Action open = () => DevBridgeNative.TryOpen(world, out _);

        open.Should().Throw<ObjectDisposedException>();
    }

    [BridgeLibraryFact]
    public void Every_native_operation_answers_about_a_known_world()
    {
        using var world = new NativeWorld();
        DevBridgeNative.TryOpen(world, out DevBridgeProvider? provider).Should().BeTrue();
        provider!.Version.Should().Be(DevBridgeContract.PackedVersion);
        byte[] buffer = [];
        int length;

        EntityId first = world.CreateEntity();
        EntityId second = world.CreateEntity();
        const uint typeId = 41;
        AddRaw(world, second, typeId, new Wide { A = 3, B = 4 });
        AddRaw(world, first, typeId, new Wide { A = 1, B = 2 });
        fixed (byte* name = "bridge.heat\0"u8)
        {
            NativeMethods.df_world_register_field(world.HandleForInternalUse, name, 6, 5, 4).Should().Be(1);
        }

        provider.CallGrowing(DevBridgeOp.WorldEntityCount, [], ref buffer, out length).Should().Be(DevBridgeStatus.Ok);
        Read<DevBridgeEntityCount>(buffer, 0).Alive.Should().Be(2);

        provider.CallGrowing(DevBridgeOp.WorldComponentTypes, [], ref buffer, out length).Should().Be(DevBridgeStatus.Ok);
        length.Should().Be(sizeof(DevBridgeList) + sizeof(DevBridgeComponentType));
        Read<DevBridgeComponentType>(buffer, sizeof(DevBridgeList)).Should().Be(
            new DevBridgeComponentType { TypeId = typeId, ComponentSize = 8, RowCount = 2 });

        var with = new DevBridgeEntitiesWithRequest { TypeId = typeId, Offset = 0, Limit = 10 };
        provider.CallGrowing(DevBridgeOp.WorldEntitiesWith, Bytes(in with), ref buffer, out length).Should().Be(DevBridgeStatus.Ok);
        Read<DevBridgeList>(buffer, 0).Should().Be(new DevBridgeList { Count = 2, Total = 2 });
        new List<ulong> { Read<ulong>(buffer, 8), Read<ulong>(buffer, 16) }
            .Should().Equal(EntityIdPacking.Pack(first), EntityIdPacking.Pack(second));

        var bytes = new DevBridgeComponentBytesRequest { Entity = EntityIdPacking.Pack(second), TypeId = typeId };
        provider.CallGrowing(DevBridgeOp.WorldComponentBytes, Bytes(in bytes), ref buffer, out length).Should().Be(DevBridgeStatus.Ok);
        length.Should().Be(sizeof(Wide));
        Read<Wide>(buffer, 0).Should().Be(new Wide { A = 3, B = 4 });

        provider.CallGrowing(DevBridgeOp.WorldFields, [], ref buffer, out length).Should().Be(DevBridgeStatus.Ok);
        DevBridgeField field = Read<DevBridgeField>(buffer, sizeof(DevBridgeList));
        field.Should().Be(new DevBridgeField { RecordSize = 32, Width = 6, Height = 5, CellSize = 4, NameLength = 11 });
        Encoding.UTF8.GetString(buffer, sizeof(DevBridgeList) + sizeof(DevBridgeField), (int)field.NameLength)
            .Should().Be("bridge.heat");
    }

    [BridgeLibraryFact]
    public void Provider_refuses_once_its_world_is_disposed()
    {
        var world = new NativeWorld();
        DevBridgeNative.TryOpen(world, out DevBridgeProvider? provider).Should().BeTrue();
        world.Dispose();

        provider!.Call(DevBridgeOp.WorldEntityCount, [], new byte[4], out int length)
            .Should().Be(DevBridgeStatus.ErrInvalidHandle);
        length.Should().Be(0);
    }

    private static void AddRaw(NativeWorld world, EntityId entity, uint typeId, Wide value)
        => NativeMethods.df_world_add_component(
            world.HandleForInternalUse, EntityIdPacking.Pack(entity), typeId, &value, sizeof(Wide));

    private static ReadOnlySpan<byte> Bytes<T>(in T value) where T : unmanaged
        => MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value));

    private static T Read<T>(byte[] buffer, int offset) where T : unmanaged
        => MemoryMarshal.Read<T>(buffer.AsSpan(offset));
}
