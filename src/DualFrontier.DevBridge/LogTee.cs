using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;

namespace DualFrontier.DevBridge;

/// <summary>
/// Copies what goes to <see cref="Console.Out"/> and <see cref="Console.Error"/> into
/// <see cref="LogLines"/>. Every call reaches the console unchanged. What does not pass through
/// <see cref="Console"/> is missing: the messages of native code, and the last words of the runtime
/// about an exception nobody caught.
/// </summary>
internal sealed class LogTee : IDisposable
{
    private readonly TextWriter _output;
    private readonly TextWriter _error;

    private LogTee(LogLines lines)
    {
        _output = Console.Out;
        _error = Console.Error;
        Console.SetOut(new Copy(_output, lines));
        Console.SetError(new Copy(_error, lines));
    }

    /// <summary>Starts to copy, until the result is disposed.</summary>
    public static LogTee Install(LogLines lines) => new(lines);

    public void Dispose()
    {
        Console.SetOut(_output);
        Console.SetError(_error);
    }

    // Console wraps the writer it is given in one that takes a lock for every call, so a line under
    // construction needs none.
    private sealed class Copy : TextWriter
    {
        private readonly TextWriter _console;
        private readonly LogLines _lines;
        private readonly StringBuilder _line = new();

        public Copy(TextWriter console, LogLines lines) : base(console.FormatProvider)
        {
            _console = console;
            _lines = lines;
        }

        public override Encoding Encoding => _console.Encoding;

        [AllowNull]
        public override string NewLine
        {
            get => _console.NewLine;
            set => _console.NewLine = value;
        }

        public override void Write(char value)
        {
            Keep([value]);
            _console.Write(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            Keep(buffer.AsSpan(index, count));
            _console.Write(buffer, index, count);
        }

        public override void Write(ReadOnlySpan<char> buffer)
        {
            Keep(buffer);
            _console.Write(buffer);
        }

        public override void Write(string? value)
        {
            Keep(value);
            _console.Write(value);
        }

        public override void WriteLine()
        {
            EndLine();
            _console.WriteLine();
        }

        // Passed on as one call, so that a line of another process on the same terminal cannot fall
        // between the text and its end.
        public override void WriteLine(string? value)
        {
            Keep(value);
            EndLine();
            _console.WriteLine(value);
        }

        public override void Flush() => _console.Flush();

        private void Keep(ReadOnlySpan<char> text)
        {
            while (true)
            {
                int end = text.IndexOf('\n');
                ReadOnlySpan<char> part = end < 0 ? text : text[..end];
                int room = Math.Max(0, LogLines.MaxLineLength + 1 - _line.Length);
                _line.Append(part[..Math.Min(part.Length, room)]);
                if (end < 0)
                    return;
                EndLine();
                text = text[(end + 1)..];
            }
        }

        private void EndLine()
        {
            string line = _line.ToString().TrimEnd('\r');
            _line.Clear();
            _lines.Add(line.Length > LogLines.MaxLineLength
                ? line[..LogLines.MaxLineLength] + LogLines.CutMark
                : line);
        }
    }
}
