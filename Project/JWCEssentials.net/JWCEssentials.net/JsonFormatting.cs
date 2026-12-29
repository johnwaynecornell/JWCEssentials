using System.Text;
using System.Text.Json;

namespace JWCEssentials.net;

/// <summary>Presentation-only formatting of existing JSON, independent of serialization contracts.</summary>
public static class JsonFormatting
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>
    /// Indent structural objects and collections, keeping short scalar arrays and objects
    /// containing only scalars or scalar arrays inline, including short standalone values.
    /// <paramref name="maxLineLength"/> is a soft width in characters (including indentation
    /// and property names). Long values are never split or truncated. Original JSON tokens,
    /// including numeric lexemes, escaped names and strings, are copied verbatim.
    /// </summary>
    /// <exception cref="JsonException">The input is not a single valid JSON value.</exception>
    public static string Compact(string json, int maxLineLength = 120)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLineLength);
        var reader = new Utf8JsonReader(Utf8.GetBytes(json));
        if (!reader.Read()) throw new JsonException("Expected JSON value.");
        var output = new StringBuilder();
        WriteValue(ref reader, output, maxLineLength, depth: 0, column: 0);
        if (reader.Read()) throw new JsonException("Expected a single JSON value.");
        return output.ToString();
    }

    private static bool IsObject(JsonTokenType token) => token == JsonTokenType.StartObject;
    private static bool IsContainer(JsonTokenType token) =>
        token is JsonTokenType.StartObject or JsonTokenType.StartArray;
    private static bool IsScalar(JsonTokenType token) =>
        token is JsonTokenType.String or JsonTokenType.Number or JsonTokenType.True
            or JsonTokenType.False or JsonTokenType.Null;

    // ValueSpan is the original contiguous UTF-8 token content (without string quotes).
    // Do not deserialize numbers or unescape/re-escape strings, even in the inline probe.
    private static bool AppendToken(ref Utf8JsonReader reader, StringBuilder output, int limit)
    {
        bool quoted = reader.TokenType is JsonTokenType.PropertyName or JsonTokenType.String;
        int width = Utf8.GetCharCount(reader.ValueSpan) + (quoted ? 2 : 0);
        if (width > limit - output.Length) return false;
        if (quoted) output.Append('"');
        output.Append(Utf8.GetString(reader.ValueSpan));
        if (quoted) output.Append('"');
        return true;
    }

    private static void Read(ref Utf8JsonReader reader)
    {
        if (!reader.Read()) throw new JsonException("Incomplete JSON value.");
    }

    private static void WriteValue(ref Utf8JsonReader reader, StringBuilder output,
        int maxLineLength, int depth, int column)
    {
        if (IsScalar(reader.TokenType))
        {
            AppendToken(ref reader, output, int.MaxValue);
            return;
        }
        if (!IsContainer(reader.TokenType)) throw new JsonException("Expected JSON value.");

        // Probe a copy of the reader and roll back text on failure. A rejected candidate
        // never consumes input or allocates an arbitrarily long inline representation.
        if (column < maxLineLength)
        {
            int start = output.Length;
            var probe = reader;
            int limit = (int)Math.Min(int.MaxValue, (long)start + maxLineLength - column);
            if (TryInline(ref probe, output, limit))
            {
                reader = probe;
                return;
            }
            output.Length = start;
        }

        bool obj = IsObject(reader.TokenType);
        var end = obj ? JsonTokenType.EndObject : JsonTokenType.EndArray;
        output.Append(obj ? '{' : '[');
        Read(ref reader);
        bool first = true;
        while (reader.TokenType != end)
        {
            if (!first) output.Append(',');
            first = false;
            output.Append('\n').Append(' ', (depth + 1) * 2);
            int start = output.Length;
            if (obj)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) throw new JsonException("Expected property name.");
                AppendToken(ref reader, output, int.MaxValue);
                output.Append(": ");
                Read(ref reader);
            }
            WriteValue(ref reader, output, maxLineLength, depth + 1, (depth + 1) * 2 + output.Length - start);
            Read(ref reader);
        }
        if (!first) output.Append('\n').Append(' ', depth * 2);
        output.Append(obj ? '}' : ']');
    }

    private static bool TryInline(ref Utf8JsonReader reader, StringBuilder output, int limit)
    {
        bool obj = IsObject(reader.TokenType);
        var end = obj ? JsonTokenType.EndObject : JsonTokenType.EndArray;
        if (!Append(obj ? "{" : "[")) return false;
        Read(ref reader);
        bool first = true;
        while (reader.TokenType != end)
        {
            if (!first && !Append(", ")) return false;
            if (first && obj && !Append(" ")) return false;
            first = false;
            if (obj)
            {
                if (reader.TokenType != JsonTokenType.PropertyName ||
                    !AppendToken(ref reader, output, limit) || !Append(": ")) return false;
                Read(ref reader);
            }
            if (IsScalar(reader.TokenType))
            {
                if (!AppendToken(ref reader, output, limit)) return false;
            }
            else if (obj && reader.TokenType == JsonTokenType.StartArray)
            {
                if (!TryInline(ref reader, output, limit)) return false;
            }
            else return false; // Keep arrays of objects and nested structural containers expanded.
            Read(ref reader);
        }
        if (obj && !first && !Append(" ")) return false;
        return Append(obj ? "}" : "]");

        bool Append(string text)
        {
            if (text.Length > limit - output.Length) return false;
            output.Append(text);
            return true;
        }
    }
}
