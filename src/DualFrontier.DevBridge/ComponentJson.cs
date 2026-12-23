using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.Core.Interop.Marshalling;

namespace DualFrontier.DevBridge;

/// <summary>
/// Components as JSON. A value is read through its fields and never through its properties, because a
/// property is code of the game or of a mod.
/// </summary>
internal static class ComponentJson
{
    // The collections a component only points at, with the property that is their number.
    private static readonly Dictionary<Type, string> Handles = new()
    {
        [typeof(NativeMap<,>)] = nameof(NativeMap<int, int>.MapId),
        [typeof(NativeSet<>)] = nameof(NativeSet<int>.SetId),
        [typeof(NativeComposite<>)] = nameof(NativeComposite<int>.CompositeId),
        [typeof(CompositeHandle<>)] = nameof(CompositeHandle<int>.CompositeId),
    };

    /// <summary>The reply of the component-read operation.</summary>
    public static ReadOnlySpan<byte> WriteComponent(
        NativeWorld world, EntityId entity, NamedComponent component, object value) => BridgeJson.Write(json =>
    {
        json.WriteStartObject();
        json.WritePropertyName("entity");
        WriteEntity(json, entity);
        json.WriteString("component", component.Name);
        json.WriteString("owner", component.Owner);
        json.WritePropertyName("fields");
        WriteFields(json, world, value);
        json.WriteEndObject();
    });

    /// <summary>
    /// The reply of the component-list operation. The type of an unloaded mod is gone while its rows
    /// remain; only the native provider can still count them, so without it such a type is left out.
    /// </summary>
    public static ReadOnlySpan<byte> WriteList(NativeWorld world) => BridgeJson.Write(json =>
    {
        ComponentTypeRegistry registry = world.Registry!;
        Dictionary<uint, DevBridgeComponentType>? stored = null;

        json.WriteStartArray();
        foreach (NamedComponent component in ComponentTypes.All(registry))
        {
            (int Size, int Rows) measured;
            if (ComponentTypes.TryFindLoaded(registry, component, out Type? type))
                measured = ComponentAccess.Measure(type, world);
            else if ((stored ??= ReadStoredTypes(world)).TryGetValue(component.Id, out DevBridgeComponentType row))
                measured = ((int)row.ComponentSize, (int)row.RowCount);
            else
                continue;

            json.WriteStartObject();
            json.WriteNumber("id", component.Id);
            json.WriteString("name", component.Name);
            json.WriteString("owner", component.Owner);
            json.WriteNumber("size", measured.Size);
            json.WriteNumber("rows", measured.Rows);
            json.WriteEndObject();
        }
        json.WriteEndArray();
    });

    private static unsafe Dictionary<uint, DevBridgeComponentType> ReadStoredTypes(NativeWorld world)
    {
        var types = new Dictionary<uint, DevBridgeComponentType>();
        byte[] reply = [];
        if (!DevBridgeNative.TryOpen(world, out DevBridgeProvider? native)
            || native.CallGrowing(DevBridgeOp.WorldComponentTypes, default, ref reply, out int length)
                != DevBridgeStatus.Ok)
        {
            return types;
        }

        ReadOnlySpan<byte> rows = reply.AsSpan(sizeof(DevBridgeList), length - sizeof(DevBridgeList));
        foreach (DevBridgeComponentType row in
                 System.Runtime.InteropServices.MemoryMarshal.Cast<byte, DevBridgeComponentType>(rows))
        {
            types[row.TypeId] = row;
        }
        return types;
    }

    private static void WriteFields(Utf8JsonWriter json, NativeWorld world, object owner)
    {
        json.WriteStartObject();
        foreach (FieldInfo field in owner.GetType().GetFields(
                     BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            json.WritePropertyName(NameOf(field));
            object? value = field.GetValue(owner);
            if (field.GetCustomAttribute<FixedBufferAttribute>() is { } fixedBuffer)
                WriteElements(json, world, value!, fixedBuffer.ElementType, fixedBuffer.Length);
            else
                WriteValue(json, world, value);
        }
        json.WriteEndObject();
    }

    private static unsafe void WriteValue(Utf8JsonWriter json, NativeWorld world, object? value)
    {
        switch (value)
        {
            // A Nullable<T> without a value.
            case null: json.WriteNullValue(); return;
            case bool flag: json.WriteBooleanValue(flag); return;
            case Enum named: json.WriteStringValue(named.ToString()); return;
            case char letter:
                json.WriteStringValue(Rune.TryCreate(letter, out Rune rune) ? rune.ToString() : "\uFFFD");
                return;
            case sbyte or short or int or long: json.WriteNumberValue(Convert.ToInt64(value)); return;
            case byte or ushort or uint or ulong: json.WriteNumberValue(Convert.ToUInt64(value)); return;
            case nint number: json.WriteNumberValue((long)number); return;
            case nuint number: json.WriteNumberValue((ulong)number); return;
            case Pointer pointer: json.WriteNumberValue((ulong)Pointer.Unbox(pointer)); return;
            case float number when float.IsFinite(number): json.WriteNumberValue(number); return;
            case double number when double.IsFinite(number): json.WriteNumberValue(number); return;
            case float number: json.WriteStringValue(NotFinite(number)); return;
            case double number: json.WriteStringValue(NotFinite(number)); return;
            case decimal number: json.WriteNumberValue(number); return;
            case EntityId entity: WriteEntity(json, entity); return;
            case StringHandle text: WriteText(json, text.IsEmpty, world.Resolve(text)); return;
            case InternedString text: WriteText(json, text.IsEmpty, world.ResolveInternedString(text)); return;
        }

        Type type = value.GetType();
        if (type.IsConstructedGenericType && Handles.TryGetValue(type.GetGenericTypeDefinition(), out string? id))
        {
            json.WriteStartObject();
            json.WriteNumber("handle", (uint)type.GetProperty(id)!.GetValue(value)!);
            json.WriteEndObject();
        }
        else if (type.GetCustomAttribute<InlineArrayAttribute>() is { } inline)
        {
            Type element = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)[0].FieldType;
            WriteElements(json, world, value, element, inline.Length);
        }
        else
        {
            WriteFields(json, world, value);
        }
    }

    private static void WriteElements(
        Utf8JsonWriter json, NativeWorld world, object buffer, Type elementType, int count)
    {
        json.WriteStartArray();
        foreach (object? element in ComponentAccess.Elements(buffer, elementType, count))
            WriteValue(json, world, element);
        json.WriteEndArray();
    }

    private static void WriteEntity(Utf8JsonWriter json, EntityId entity)
    {
        json.WriteStartObject();
        json.WriteNumber("index", entity.Index);
        json.WriteNumber("version", entity.Version);
        json.WriteEndObject();
    }

    // Null marks a handle whose text the pool has given up, which an empty text must not hide.
    private static void WriteText(Utf8JsonWriter json, bool isEmpty, string? text)
        => json.WriteStringValue(isEmpty ? string.Empty : text);

    private static string NotFinite(double number)
        => double.IsNaN(number) ? "NaN" : number > 0 ? "Infinity" : "-Infinity";

    /// <summary>The name in the source: the compiler wraps the one of a property as "&lt;Name&gt;k__BackingField".</summary>
    private static string NameOf(FieldInfo field)
    {
        int end = field.Name.IndexOf('>');
        return field.Name[0] == '<' && end > 1 ? field.Name[1..end] : field.Name;
    }
}
