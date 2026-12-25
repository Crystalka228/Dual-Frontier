using System;
using System.Collections.Generic;
using System.Globalization;
using DualFrontier.DevBridge.Client;

namespace DualFrontier.DevBridge.Cli;

/// <summary>A command, its positional words and its options, <c>--name value</c> or <c>--name=value</c>.</summary>
internal sealed class CliArguments
{
    private static readonly HashSet<string> Flags = new(StringComparer.Ordinal)
    {
        "json", "help", "paused", "menu", "gpu", "force", "expect-difference",
    };

    private static readonly HashSet<string> Valued = new(StringComparer.Ordinal)
    {
        "state", "wait", "launcher", "build", "expect-failure", "start-timeout", "quit-timeout", "out", "x", "y", "zoom",
        "action", "with", "button", "count", "offset", "limit", "lines", "filter", "tolerance", "max-different", "diff",
    };

    private readonly Dictionary<string, string> _options = new(StringComparer.Ordinal);

    private CliArguments()
    {
    }

    public string? Command { get; private set; }

    public List<string> Words { get; } = new();

    public bool Json => Has("json");

    public static CliArguments Parse(IReadOnlyList<string> args)
    {
        CliArguments parsed = new();
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (arg == "-h")
            {
                arg = "--help";
            }

            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (parsed.Command is null)
                {
                    parsed.Command = arg;
                }
                else
                {
                    parsed.Words.Add(arg);
                }

                continue;
            }

            int equals = arg.IndexOf('=');
            string name = equals < 0 ? arg[2..] : arg[2..equals];
            if (Flags.Contains(name))
            {
                if (equals >= 0)
                {
                    throw new UsageException($"--{name} takes no value");
                }

                parsed._options[name] = string.Empty;
            }
            else if (Valued.Contains(name))
            {
                if (equals < 0 && i + 1 >= args.Count)
                {
                    throw new UsageException($"--{name} needs a value");
                }

                parsed._options[name] = equals < 0 ? args[++i] : arg[(equals + 1)..];
            }
            else
            {
                throw new UsageException($"there is no option --{name}; see --help");
            }
        }

        return parsed;
    }

    /// <summary>Refuses words and options the command does not take, so that a mistyped one is not ignored.</summary>
    public void Allow(int minWords, int maxWords, params string[] options)
    {
        if (Words.Count < minWords || Words.Count > maxWords)
        {
            throw new UsageException(
                $"`{Command}` takes {(minWords == maxWords ? minWords.ToString(CultureInfo.InvariantCulture) : $"{minWords} to {maxWords}")} " +
                $"words and got {Words.Count}; see --help");
        }

        foreach (string name in _options.Keys)
        {
            if (name is not ("json" or "help" or "state" or "wait") && Array.IndexOf(options, name) < 0)
            {
                throw new UsageException($"`{Command}` does not take --{name}; see --help");
            }
        }
    }

    public bool Has(string name) => _options.ContainsKey(name);

    public string? Value(string name) => _options.GetValueOrDefault(name);

    public int? Int(string name, WholeNumber range)
        => Value(name) is string text ? ParseInt("--" + name, text, range) : null;

    public float? Float(string name)
    {
        if (Value(name) is not string text)
        {
            return null;
        }

        return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
            && float.IsFinite(number)
            ? number
            : throw new UsageException($"--{name} needs a number, not \"{text}\"");
    }

    public static int ParseInt(string what, string text, WholeNumber range)
        => range.Require(
            what,
            int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number) ? number : null,
            $"\"{text}\"");
}
