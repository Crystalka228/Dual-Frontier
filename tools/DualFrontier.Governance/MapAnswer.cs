using System.Collections;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DualFrontier.Governance;

/// <summary>
/// The answer to one question about the module map. The exit code is 0 for an
/// answer, 1 when nothing was found and 2 for wrong use. The fields are texts,
/// lists and mappings in reading order; an empty one is not printed.
/// </summary>
public sealed record MapAnswer(int ExitCode, IReadOnlyDictionary<string, object?> Fields)
{
    /// <summary>A field the text leaves out, because it is long and the same in every answer.</summary>
    public const string SilentModules = "modules_without_a_block";

    private const int LineWidth = 110;

    private static readonly JsonSerializerOptions Options =
        new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string ToJson() => JsonSerializer.Serialize(Fields, Options);

    /// <summary>The fields as indented lines without the quoting a data format needs.</summary>
    public string ToText()
    {
        var text = new StringBuilder();
        Write(text, Fields.Where(f => f.Key != SilentModules).ToDictionary(f => f.Key, f => f.Value), string.Empty);
        return text.ToString();
    }

    private static void Write(StringBuilder text, object? value, string indent)
    {
        if (value is IDictionary or IReadOnlyDictionary<string, object?>)
        {
            foreach (DictionaryEntry entry in (IDictionary)value)
            {
                WriteEntry(text, indent + entry.Key, entry.Value, indent + "  ");
            }
        }
        else if (value is IEnumerable list and not string)
        {
            foreach (object? item in list)
            {
                if (item is not IDictionary)
                {
                    text.Append(indent).Append("- ").Append(item).Append('\n');
                    continue;
                }

                int start = text.Length;
                Write(text, item, indent + "  ");
                if (text.Length > start)
                {
                    text[start + indent.Length] = '-';
                }
            }
        }
    }

    private static void WriteEntry(StringBuilder text, string label, object? value, string indent)
    {
        if (value is null or ICollection { Count: 0 })
        {
            return;
        }

        string? line = value switch
        {
            string words => words,
            bool known => known ? "true" : "false",
            // Items that hold a comma or a colon themselves could not be told apart on one line.
            IEnumerable<string> list when list.Sum(w => w.Length + 2) + label.Length < LineWidth
                && (list.Count() == 1 || !list.Any(w => w.Contains(',') || w.Contains(':'))) => string.Join(", ", list),
            _ => null,
        };
        text.Append(label).Append(':').Append(line is null ? string.Empty : " " + line).Append('\n');
        if (line is null)
        {
            Write(text, value, indent);
        }
    }
}
