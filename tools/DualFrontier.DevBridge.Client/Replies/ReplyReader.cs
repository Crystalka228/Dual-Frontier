using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Imaging;
namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>
/// Reads the reply of each operation, as <c>df_devbridge.h</c> lays it out. A reply whose length
/// or content does not fit is an <see cref="InvalidDataException"/>: a short read must never turn
/// into a value.
/// </summary>
internal static class ReplyReader
{
    public static EngineHello Hello(byte[] payload)
    {
        DevBridgeHello hello = Exactly<DevBridgeHello>(payload);
        return new EngineHello(hello.ContractVersion, hello.AbiVersion, hello.ProcessId, hello.HasNativeProvider != 0);
    }

    public static SimState Sim(byte[] payload)
    {
        DevBridgeSimState state = Exactly<DevBridgeSimState>(payload);
        return new SimState(state.Tick, state.PauseOwners, state.TicksRun);
    }

    public static CameraView Camera(byte[] payload)
    {
        DevBridgeCamera camera = Exactly<DevBridgeCamera>(payload);
        return new CameraView(camera.X, camera.Y, camera.Zoom, camera.ViewportWidth, camera.ViewportHeight);
    }

    public static InputSent InputSent(byte[] payload)
    {
        DevBridgeInputSent sent = Exactly<DevBridgeInputSent>(payload);
        return new InputSent(sent.Events, sent.Taken);
    }

    public static uint EntityCount(byte[] payload) => Exactly<DevBridgeEntityCount>(payload).Alive;

    public static bool Nothing(byte[] payload)
    {
        if (payload.Length != 0)
        {
            throw new InvalidDataException($"an empty reply was expected and {payload.Length} bytes came");
        }

        return true;
    }

    public static byte[] Bytes(byte[] payload) => payload;

    public static IReadOnlyList<ComponentTypeRow> ComponentTypes(byte[] payload)
    {
        DevBridgeComponentType[] items = ListOf<DevBridgeComponentType>(payload, out _);
        List<ComponentTypeRow> rows = new(items.Length);
        foreach (DevBridgeComponentType item in items)
        {
            rows.Add(new ComponentTypeRow(item.TypeId, item.ComponentSize, item.RowCount));
        }

        return rows;
    }

    public static EntityPage Entities(byte[] payload)
    {
        ulong[] items = ListOf<ulong>(payload, out uint total);
        List<EntityRef> entities = new(items.Length);
        foreach (ulong item in items)
        {
            entities.Add(EntityRef.FromPacked(item));
        }

        return new EntityPage(total, entities);
    }

    public static IReadOnlyList<GridField> Fields(byte[] payload)
    {
        DevBridgeList list = Prefix<DevBridgeList>(payload);
        int offset = Unsafe.SizeOf<DevBridgeList>();
        int head = Unsafe.SizeOf<DevBridgeField>();
        List<GridField> fields = new();
        for (uint i = 0; i < list.Count; i++)
        {
            DevBridgeField field = Prefix<DevBridgeField>(payload.AsSpan(offset));
            if (field.RecordSize < head + (long)field.NameLength || field.RecordSize > payload.Length - offset)
            {
                throw new InvalidDataException($"field record {i} is {field.RecordSize} bytes long and does not fit");
            }

            string name = Encoding.UTF8.GetString(payload, offset + head, (int)field.NameLength);
            fields.Add(new GridField(name, field.Width, field.Height, field.CellSize));
            offset += (int)field.RecordSize;
        }

        if (offset != payload.Length)
        {
            throw new InvalidDataException($"{payload.Length - offset} bytes follow the last field record");
        }

        return fields;
    }

    public static string Text(byte[] payload) => Encoding.UTF8.GetString(payload);

    public static IReadOnlyList<string> Lines(byte[] payload)
    {
        string text = Encoding.UTF8.GetString(payload);
        if (text.Length == 0)
        {
            return Array.Empty<string>();
        }

        return (text.EndsWith('\n') ? text[..^1] : text).Split('\n');
    }

    public static EngineStatus Status(byte[] payload)
    {
        using JsonDocument document = Parse(payload);
        JsonElement root = Object(document.RootElement);
        List<HealthReason> reasons = new();
        foreach (JsonElement item in Array_(root, "reasons"))
        {
            reasons.Add(new HealthReason(
                Str(item, "source"), OptionalStr(item, "mod"), Str(item, "fault"), Long(item, "tick"), Str(item, "advice")));
        }

        List<ModState> mods = new();
        foreach (JsonElement item in Array_(root, "mods"))
        {
            mods.Add(new ModState(Str(item, "id"), Str(item, "version"), Str(item, "state"), OptionalStr(item, "fault")));
        }

        List<SystemState> systems = new();
        foreach (JsonElement item in Array_(root, "systems"))
        {
            systems.Add(new SystemState(Str(item, "name"), (int)Long(item, "phase"), Str(item, "owner")));
        }

        // An engine whose contract does not know the key yet runs one scene from its start to its end.
        SceneState scene = root.TryGetProperty("scene", out JsonElement running)
            ? new SceneState(Bool(running, "running"), (int)Long(running, "started"))
            : new SceneState(true, 1);
        return new EngineStatus(
            Long(root, "tick"), Bool(root, "paused"), Str(root, "health"), reasons, mods, systems, scene);
    }

    public static ComponentValue Component(byte[] payload)
    {
        using JsonDocument document = Parse(payload);
        JsonElement root = Object(document.RootElement);
        JsonElement entity = Object(Property(root, "entity"));
        return new ComponentValue(
            new EntityRef((uint)Long(entity, "index"), (uint)Long(entity, "version")),
            Str(root, "component"),
            Str(root, "owner"),
            Object(Property(root, "fields")).Clone());
    }

    public static IReadOnlyList<ComponentInfo> ComponentList(byte[] payload)
    {
        using JsonDocument document = Parse(payload);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("the component list is not an array");
        }

        List<ComponentInfo> list = new();
        foreach (JsonElement item in document.RootElement.EnumerateArray())
        {
            list.Add(new ComponentInfo(
                (uint)Long(item, "id"), Str(item, "name"), Str(item, "owner"), (uint)Long(item, "size"), (uint)Long(item, "rows")));
        }

        return list;
    }

    public static FrameImage Frame(byte[] payload)
    {
        DevBridgeFrame head = Prefix<DevBridgeFrame>(payload);
        return FrameImage.FromContract(head, payload.AsSpan(Unsafe.SizeOf<DevBridgeFrame>()));
    }

    private static T Exactly<T>(byte[] payload) where T : unmanaged
    {
        if (payload.Length != Unsafe.SizeOf<T>())
        {
            throw new InvalidDataException(
                $"a {typeof(T).Name} is {Unsafe.SizeOf<T>()} bytes and {payload.Length} came");
        }

        return MemoryMarshal.Read<T>(payload);
    }

    private static T Prefix<T>(ReadOnlySpan<byte> payload) where T : unmanaged
    {
        if (payload.Length < Unsafe.SizeOf<T>())
        {
            throw new InvalidDataException($"the reply ends inside a {typeof(T).Name}");
        }

        return MemoryMarshal.Read<T>(payload);
    }

    private static T[] ListOf<T>(byte[] payload, out uint total) where T : unmanaged
    {
        DevBridgeList list = Prefix<DevBridgeList>(payload);
        long expected = Unsafe.SizeOf<DevBridgeList>() + (long)list.Count * Unsafe.SizeOf<T>();
        if (payload.Length != expected)
        {
            throw new InvalidDataException($"a list of {list.Count} items is {expected} bytes and {payload.Length} came");
        }

        total = list.Total;
        return MemoryMarshal.Cast<byte, T>(payload.AsSpan(Unsafe.SizeOf<DevBridgeList>())).ToArray();
    }

    private static JsonDocument Parse(byte[] payload)
    {
        try
        {
            return JsonDocument.Parse(payload);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"the reply is not JSON: {ex.Message}");
        }
    }

    private static JsonElement Object(JsonElement element)
        => element.ValueKind == JsonValueKind.Object
            ? element
            : throw new InvalidDataException($"a JSON object was expected, not {element.ValueKind}");

    private static JsonElement Property(JsonElement element, string name)
        => Object(element).TryGetProperty(name, out JsonElement value)
            ? value
            : throw new InvalidDataException($"the reply has no \"{name}\"");

    private static IEnumerable<JsonElement> Array_(JsonElement element, string name)
    {
        JsonElement value = Property(element, name);
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"\"{name}\" is not an array");
        }

        foreach (JsonElement item in value.EnumerateArray())
        {
            yield return item;
        }
    }

    private static bool Bool(JsonElement element, string name)
        => Property(element, name).ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new InvalidDataException($"\"{name}\" is not true or false"),
        };

    private static string Str(JsonElement element, string name)
        => OptionalStr(element, name) ?? throw new InvalidDataException($"\"{name}\" is not a string");

    private static string? OptionalStr(JsonElement element, string name)
    {
        JsonElement value = Property(element, name);
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null => null,
            _ => throw new InvalidDataException($"\"{name}\" is not a string"),
        };
    }

    private static long Long(JsonElement element, string name)
        => Property(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out long number)
            ? number
            : throw new InvalidDataException($"\"{name}\" is not a whole number");
}
