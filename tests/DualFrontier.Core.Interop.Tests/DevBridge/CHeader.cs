using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace DualFrontier.Core.Interop.Tests.DevBridge;

/// <summary>
/// Reads the part of C that the bridge header is written in: plain numeric
/// constants, structs of plain fields, one function type and the exported
/// functions. A constant or type it cannot read is an error, so nothing in the
/// header drops out of the comparison unseen.
/// </summary>
internal sealed class CHeader
{
    public sealed record Field(string Type, string Name);

    private static readonly Regex Comments = new(@"/\*.*?\*/|//[^\n]*", RegexOptions.Singleline);
    private static readonly Regex Define = new(@"^[ \t]*#[ \t]*define[ \t]+(DF_\w+)(\S*)[ \t]*(.*?)[ \t]*$", RegexOptions.Multiline);
    private static readonly Regex Struct = new(@"typedef\s+struct\s*\{(.*?)\}\s*(\w+)\s*;", RegexOptions.Singleline);
    private static readonly Regex StructField = new(@"^\s*(\w+(?:\s*\*)?)\s*(\w+)\s*$");
    private static readonly Regex FunctionType = new(@"typedef\s+(\w+)\s*\(\s*\*\s*(\w+)\s*\)\s*\((.*?)\)\s*;", RegexOptions.Singleline);
    private static readonly Regex Export = new(@"DF_API\s+(\w+)\s+(\w+)\s*\((.*?)\)\s*;", RegexOptions.Singleline);

    public Dictionary<string, long> Constants { get; } = new();

    public Dictionary<string, IReadOnlyList<Field>> Structs { get; } = new();

    /// <summary>Return type first, then the parameter types.</summary>
    public Dictionary<string, IReadOnlyList<string>> FunctionTypes { get; } = new();

    public Dictionary<string, IReadOnlyList<string>> Exports { get; } = new();

    public static string ReadText(string name)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DualFrontier.sln")))
        {
            dir = dir.Parent;
        }

        string root = dir?.FullName
            ?? throw new InvalidOperationException("repository root (DualFrontier.sln) not found");
        return File.ReadAllText(Path.Combine(root, "native", "DualFrontier.Core.Native", "include", name));
    }

    public static CHeader Parse(string text)
    {
        var header = new CHeader();
        string code = Comments.Replace(text, " ");

        foreach (Match match in Define.Matches(code))
        {
            string name = match.Groups[1].Value;
            string value = match.Groups[3].Value;
            bool includeGuard = value.Length == 0 && name.EndsWith("_H", StringComparison.Ordinal);
            if (includeGuard || name == "DF_API") continue;
            if (match.Groups[2].Length > 0 || !TryNumber(value, out long number))
            {
                throw new FormatException($"{name} is not one plain number: '{value}'");
            }
            if (!header.Constants.TryAdd(name, number))
            {
                throw new FormatException($"{name} is defined twice");
            }
        }

        foreach (Match match in Struct.Matches(code))
        {
            var fields = new List<Field>();
            foreach (string line in match.Groups[1].Value.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                Match field = StructField.Match(line);
                if (!field.Success)
                {
                    throw new FormatException($"{match.Groups[2].Value}: cannot read '{line.Trim()}'");
                }
                fields.Add(new Field(NoSpaces(field.Groups[1].Value), field.Groups[2].Value));
            }
            header.Structs.Add(match.Groups[2].Value, fields);
        }

        if (Regex.Count(code, @"\b(struct|union|enum)\b") != header.Structs.Count)
        {
            throw new FormatException("a struct, union or enum is written in a form this parser does not read");
        }

        foreach (Match match in FunctionType.Matches(code))
        {
            header.FunctionTypes.Add(match.Groups[2].Value, Signature(match, returnGroup: 1));
        }
        foreach (Match match in Export.Matches(code))
        {
            header.Exports.Add(match.Groups[2].Value, Signature(match, returnGroup: 1));
        }

        return header;
    }

    private static List<string> Signature(Match match, int returnGroup)
    {
        var types = new List<string> { match.Groups[returnGroup].Value };
        foreach (string parameter in match.Groups[3].Value.Split(','))
        {
            string text = parameter.Replace("const ", "", StringComparison.Ordinal).Trim();
            if (text == "void") continue;
            types.Add(NoSpaces(Regex.Replace(text, @"\w+$", "")));
        }
        return types;
    }

    private static string NoSpaces(string text) => Regex.Replace(text, @"\s+", "");

    private static bool TryNumber(string text, out long value)
        => text.StartsWith("0x", StringComparison.Ordinal)
            ? long.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)
            : long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
}
