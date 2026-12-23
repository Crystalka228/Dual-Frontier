using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.Core.Interop.Tests.DevBridge;

/// <summary>
/// Compares <c>df_devbridge.h</c> with its managed mirror, in both directions, and
/// returns every difference as a line of text.
/// </summary>
internal static class MirrorComparison
{
    private const string OpPrefix = "DF_DEVBRIDGE_OP_";
    private const string ContractPrefix = "DF_DEVBRIDGE_";
    private const string StructPrefix = "df_devbridge_";

    private static readonly Dictionary<string, (int Size, Type[] Mirrors)> CTypes = new()
    {
        ["uint32_t"] = (4, [typeof(uint), typeof(DevBridgeOp)]),
        ["int32_t"] = (4, [typeof(int), typeof(DevBridgeStatus)]),
        ["df_status"] = (4, [typeof(int)]),
        ["uint64_t"] = (8, [typeof(ulong)]),
        ["int64_t"] = (8, [typeof(long)]),
        ["float"] = (4, [typeof(float)]),
        ["void*"] = (8, [typeof(void*)]),
        ["uint32_t*"] = (8, [typeof(uint*)]),
        ["df_world_handle"] = (8, [typeof(IntPtr)]),
        ["df_devbridge_table*"] = (8, [typeof(DevBridgeTable*)]),
    };

    public static IReadOnlyList<string> Differences(string bridgeHeader, string capiHeader)
    {
        CHeader bridge = CHeader.Parse(bridgeHeader);
        var differences = new List<string>();
        CompareConstants(bridge, CapiStatuses(capiHeader), differences);
        CompareStructs(bridge, differences);
        CompareExports(bridge, differences);
        return differences;
    }

    // Only the status lines: the rest of df_capi.h is not written for the parser.
    private static Dictionary<string, long> CapiStatuses(string capiHeader)
    {
        IEnumerable<string> lines = capiHeader.Split('\n').Where(line =>
            line.StartsWith("#define DF_OK", StringComparison.Ordinal) ||
            line.StartsWith("#define DF_ERR_", StringComparison.Ordinal) ||
            line.StartsWith("#define DF_COND_", StringComparison.Ordinal) ||
            line.StartsWith("#define DF_FAIL_", StringComparison.Ordinal));
        return CHeader.Parse(string.Join('\n', lines)).Constants;
    }

    private static void CompareConstants(
        CHeader bridge, Dictionary<string, long> capi, List<string> differences)
    {
        var ops = new Dictionary<string, long>();
        var contract = new Dictionary<string, long>();
        var statuses = new Dictionary<string, long>();
        foreach ((string name, long value) in bridge.Constants)
        {
            if (name.StartsWith(OpPrefix, StringComparison.Ordinal)) ops.Add(Pascal(name[OpPrefix.Length..]), value);
            else if (name.StartsWith(ContractPrefix, StringComparison.Ordinal)) contract.Add(Pascal(name[ContractPrefix.Length..]), value);
            else statuses.Add(Pascal(name["DF_".Length..]), value);
        }

        Dictionary<string, long> mirrorStatuses = EnumValues<DevBridgeStatus>();
        foreach ((string name, long value) in capi)
        {
            string mirror = Pascal(name["DF_".Length..]);
            if (statuses.TryGetValue(mirror, out long here) && here != value)
            {
                differences.Add($"{name}: {value} in df_capi.h, {here} in df_devbridge.h");
            }
            // df_capi.h has statuses that no bridge operation returns.
            if (mirrorStatuses.ContainsKey(mirror)) statuses.TryAdd(mirror, value);
        }

        CompareSets("operation", ops, EnumValues<DevBridgeOp>(), differences);
        CompareSets("status", statuses, mirrorStatuses, differences);
        CompareSets("constant", contract, ContractValues(), differences);
    }

    private static void CompareStructs(CHeader bridge, List<string> differences)
    {
        Dictionary<string, Type> mirrors = typeof(DevBridgeTable).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(DevBridgeTable).Namespace && type.IsValueType && !type.IsEnum)
            .ToDictionary(type => type.Name);

        foreach ((string name, IReadOnlyList<CHeader.Field> fields) in bridge.Structs)
        {
            string mirrorName = "DevBridge" + Pascal(name[StructPrefix.Length..]);
            if (!mirrors.Remove(mirrorName, out Type? mirror))
            {
                differences.Add($"struct {name}: no {mirrorName}");
                continue;
            }
            CompareFields(bridge, name, fields, mirror, differences);
        }

        differences.AddRange(mirrors.Keys.Select(name => $"struct {name}: not in the header"));
    }

    private static void CompareFields(
        CHeader bridge, string name, IReadOnlyList<CHeader.Field> fields, Type mirror, List<string> differences)
    {
        if (!mirror.IsLayoutSequential) differences.Add($"{mirror.Name}: layout is not sequential");

        FieldInfo[] mirrorFields = mirror
            .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .OrderBy(field => (long)Marshal.OffsetOf(mirror, field.Name))
            .ToArray();
        if (fields.Count != mirrorFields.Length)
        {
            differences.Add($"{name}: {fields.Count} fields in the header, {mirrorFields.Length} in the mirror");
        }

        long offset = 0;
        long alignment = 1;
        for (int i = 0; i < fields.Count; i++)
        {
            CHeader.Field field = fields[i];
            bool isFunction = bridge.FunctionTypes.ContainsKey(field.Type);
            if (!isFunction && !CTypes.ContainsKey(field.Type))
            {
                differences.Add($"{name}.{field.Name}: type {field.Type} is not one the contract uses");
                return;
            }

            int size = isFunction ? 8 : CTypes[field.Type].Size;
            if (offset % size != 0) differences.Add($"{name}.{field.Name}: hidden padding before it");
            offset = (offset + size - 1) / size * size;
            alignment = System.Math.Max(alignment, size);

            if (i < mirrorFields.Length)
            {
                FieldInfo other = mirrorFields[i];
                long otherOffset = (long)Marshal.OffsetOf(mirror, other.Name);
                if (other.Name != Pascal(field.Name))
                {
                    differences.Add($"{name}.{field.Name}: the mirror has {other.Name} in its place");
                }
                if (otherOffset != offset)
                {
                    differences.Add($"{name}.{field.Name}: offset {offset}, {otherOffset} in the mirror");
                }
                bool sameType = isFunction
                    ? SameSignature(bridge.FunctionTypes[field.Type], other.FieldType)
                    : CTypes[field.Type].Mirrors.Contains(other.FieldType);
                if (!sameType) differences.Add($"{name}.{field.Name}: {field.Type}, {other.FieldType} in the mirror");
            }
            offset += size;
        }

        if (offset % alignment != 0) differences.Add($"{name}: hidden padding at its end");
        long total = (offset + alignment - 1) / alignment * alignment;
        if (total != Marshal.SizeOf(mirror))
        {
            differences.Add($"{name}: {total} bytes, {Marshal.SizeOf(mirror)} in the mirror");
        }
    }

    private static void CompareExports(CHeader bridge, List<string> differences)
    {
        Dictionary<string, MethodInfo> bound = typeof(DevBridgeNativeMethods)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .ToDictionary(method => method.Name);

        foreach ((string name, IReadOnlyList<string> signature) in bridge.Exports)
        {
            if (!bound.Remove(name, out MethodInfo? method))
            {
                differences.Add($"export {name}: not bound");
                continue;
            }
            Type[] types = [method.ReturnType, .. method.GetParameters().Select(parameter => parameter.ParameterType)];
            if (!SameTypes(signature, types)) differences.Add($"export {name}: another signature in the binding");
        }

        differences.AddRange(bound.Keys.Select(name => $"export {name}: not in the header"));
    }

    private static bool SameSignature(IReadOnlyList<string> signature, Type pointer)
        => pointer.IsUnmanagedFunctionPointer &&
           SameTypes(signature, [pointer.GetFunctionPointerReturnType(), .. pointer.GetFunctionPointerParameterTypes()]);

    private static bool SameTypes(IReadOnlyList<string> signature, Type[] types)
        => signature.Count == types.Length &&
           signature.Zip(types).All(pair =>
               CTypes.TryGetValue(pair.First, out (int Size, Type[] Mirrors) type) && type.Mirrors.Contains(pair.Second));

    private static void CompareSets(
        string kind, Dictionary<string, long> header, Dictionary<string, long> mirror, List<string> differences)
    {
        foreach ((string name, long value) in header)
        {
            if (!mirror.TryGetValue(name, out long other)) differences.Add($"{kind} {name}: not in the mirror");
            else if (other != value) differences.Add($"{kind} {name}: {value} in the header, {other} in the mirror");
        }
        differences.AddRange(mirror.Keys.Except(header.Keys).Select(name => $"{kind} {name}: not in the header"));
    }

    private static Dictionary<string, long> EnumValues<T>() where T : struct, Enum
        => Enum.GetNames<T>().ToDictionary(
            name => name, name => Convert.ToInt64(Enum.Parse<T>(name), CultureInfo.InvariantCulture));

    private static Dictionary<string, long> ContractValues()
        => typeof(DevBridgeContract)
            .GetFields(BindingFlags.Static | BindingFlags.Public)
            .Where(field => field.IsLiteral)
            .ToDictionary(
                field => field.Name,
                field => Convert.ToInt64(field.GetRawConstantValue(), CultureInfo.InvariantCulture));

    // SIM_STEP and sim_step both become SimStep.
    private static string Pascal(string name)
    {
        var result = new StringBuilder();
        foreach (string word in name.Split('_'))
        {
            result.Append(char.ToUpperInvariant(word[0])).Append(word[1..].ToLowerInvariant());
        }
        return result.ToString();
    }
}
