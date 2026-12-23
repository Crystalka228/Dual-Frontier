using System;
using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DualFrontier.DevBridge;

/// <summary>Writes one JSON document as UTF-8.</summary>
internal static class BridgeJson
{
    // The text goes to a tool and a terminal and never into a web page, so letters stay letters.
    private static readonly JsonWriterOptions Options =
        new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static ReadOnlySpan<byte> Write(Action<Utf8JsonWriter> body)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, Options))
            body(json);
        return buffer.WrittenSpan;
    }
}
