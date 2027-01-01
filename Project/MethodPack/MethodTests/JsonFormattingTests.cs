using System.Text;
using System.Text.Json;
using JWCEssentials.net;
using Xunit;

namespace MethodTests;

public sealed class JsonFormattingTests
{
    [Fact]
    public void StructuralContainersExpandAndShortSemanticValuesStayInline()
    {
        const string json = """
            {"format":"example","value":{"domain":{"minimum":-12,"maximum":12},"stops":[
            {"position":-12,"color":[0.1,0.02,0.2,0.0]},
            {"position":null,"color":[0.6,0.1,0.9,0.8]}],"empty":[]}}
            """;
        const string expected = """
            {
              "format": "example",
              "value": {
                "domain": { "minimum": -12, "maximum": 12 },
                "stops": [
                  { "position": -12, "color": [0.1, 0.02, 0.2, 0.0] },
                  { "position": null, "color": [0.6, 0.1, 0.9, 0.8] }
                ],
                "empty": []
              }
            }
            """;
        // Compact deliberately emits LF regardless of the source file's line endings.
        string expectedLf = expected.ReplaceLineEndings("\n");
        Assert.Equal(expectedLf, JsonFormatting.Compact(json));
        Assert.Equal(expectedLf, JsonFormatting.Compact(expectedLf));
        Assert.Equal(expectedLf, JsonFormatting.Compact(expectedLf.ReplaceLineEndings("\r\n")));
        Assert.Equal(Tokens(json), Tokens(expectedLf));
    }

    [Fact]
    public void PreserveEveryOriginalTokenIncludingEscapesAndExtremeNumbers()
    {
        const string json = """
            { "\u0061": [1.2345678901234567890123456789e+999, -0.0, 1E-1000, true, false, null],
              "a": "\u96ea \"quoted\" \\ slash \/ \n \r \t \uD83D\uDE42",
              "duplicates": { "x": 1, "x": 2 }, "unicode": "雪🙂" }
            """;
        string compact = JsonFormatting.Compact(json);
        Assert.Equal(Tokens(json), Tokens(compact));
        Assert.Equal(compact, JsonFormatting.Compact(compact));
        Assert.Contains("1.2345678901234567890123456789e+999", compact);
        Assert.Contains("-0.0", compact);
        Assert.Contains("\"\\u0061\"", compact);
    }

    [Fact]
    public void WidthIsSoftAndUsesIndentationAndPropertyName()
    {
        const string json = """
            {"short":[1,2,3],"long_property_name":[1,2,3],"long":[1234567890123456789012345678901234567890],
            "nested":[[1,2],[3,4]],"text":"this is a long, unbroken string with { braces } and whitespace"}
            """;
        string compact = JsonFormatting.Compact(json, 25);
        Assert.Contains("\"short\": [1, 2, 3]", compact);
        Assert.Contains("\"long_property_name\": [\n", compact);
        Assert.Contains("\"long\": [\n", compact);
        Assert.Contains("\"nested\": [\n", compact);
        Assert.Contains("\"text\": \"this is a long, unbroken string with { braces } and whitespace\"", compact);
        Assert.Equal(Tokens(json), Tokens(compact));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(80)]
    [InlineData(120)]
    public void NestedAndEmptyShapesPreserveTokensAtAnyWidth(int width)
    {
        const string json = """
            {"a":[{},[],[[],{}],{"z":[1.0,null,false]}],"b":{"c":{"d":[0,1]}},"e":"  \n  "}
            """;
        string compact = JsonFormatting.Compact(json, width);
        Assert.Equal(Tokens(json), Tokens(compact));
        Assert.Equal(compact, JsonFormatting.Compact(compact, width));
    }

    [Theory]
    [InlineData("  {}  ", "{}")]
    [InlineData(" [ ] ", "[]")]
    [InlineData("  -0.1e+02 ", "-0.1e+02")]
    [InlineData(" null ", "null")]
    [InlineData(" [1,2] ", "[1, 2]")]
    [InlineData(" {\"a\":1} ", "{ \"a\": 1 }")]
    public void EmptyAndScalarRoots(string json, string expected) =>
        Assert.Equal(expected, JsonFormatting.Compact(json));

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[1,]")]
    [InlineData("{\"x\":[1,}")]
    [InlineData("{} false")]
    [InlineData("/* comment */ {}")]
    public void InvalidJsonRejected(string json) =>
        Assert.ThrowsAny<JsonException>(() => JsonFormatting.Compact(json));

    [Fact]
    public void RejectInvalidWidth() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => JsonFormatting.Compact("{}", 0));

    private static string[] Tokens(string json)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        var tokens = new List<string>();
        while (reader.Read())
            tokens.Add(reader.TokenType + ":" + Encoding.UTF8.GetString(reader.ValueSpan));
        return tokens.ToArray();
    }
}
