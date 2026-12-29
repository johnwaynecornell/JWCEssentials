using System.Text;
using System.Text.Json;

namespace JWCEssentials.net.Binding;

/// <summary>A proposed assignment, associated with the receiving application's known parameter.</summary>
public sealed record ParameterAssignment(IParameter Parameter, object? Value);

/// <summary>A complete validated proposal. Values are borrowed semantic objects, not deep clones.
/// Use on the parameter owner's thread; intended for immediate application.</summary>
public sealed class ParameterRestoration
{
    public IReadOnlyList<ParameterAssignment> Assignments { get; }
    internal ParameterRestoration(IEnumerable<ParameterAssignment> assignments) =>
        Assignments = Array.AsReadOnly(assignments.ToArray());

    /// <summary>Revalidate all proposals, then assign in receiving collection order.
    /// This is NOT a transaction: arbitrary setters and subscribers can throw, transform
    /// values or mutate other parameters. Applications own coordination and rollback policy.</summary>
    public void Commit()
    {
        foreach (var assignment in Assignments)
            ParameterJson.Check(assignment.Parameter, assignment.Value);
        foreach (var assignment in Assignments)
            assignment.Parameter.UntypedValue = assignment.Value;
    }
}

/// <summary>Complete parameter-value JSON objects keyed by stable, ordinal parameter IDs.
/// Document envelopes, file IO and coordinated restoration policy belong to consumers.</summary>
public static class ParameterJson
{
    public static string Capture(IEnumerable<IParameter> parameters, JsonSerializerOptions? options = null)
    {
        var known = Index(parameters);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = options?.WriteIndented ?? false }))
        {
            writer.WriteStartObject();
            foreach (var (id, parameter) in known)
            {
                try
                {
                    var value = parameter.UntypedValue;
                    Check(parameter, value);
                    writer.WritePropertyName(id); // Do not apply dictionary naming policies to semantic IDs.
                    JsonSerializer.Serialize(writer, value, parameter.Meta.ValueType, options);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    throw new InvalidOperationException($"Parameter '{id}': {ex.Message}", ex);
                }
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static bool TryPrepare(string json, IEnumerable<IParameter> parameters,
        JsonSerializerOptions? options, out ParameterRestoration? restoration, out string? error)
    {
        restoration = null;
        try
        {
            using var document = JsonDocument.Parse(json);
            return TryPrepare(document.RootElement, parameters, options, out restoration, out error);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { error = ex.Message; return false; }
    }

    public static bool TryPrepare(JsonElement values, IEnumerable<IParameter> parameters,
        JsonSerializerOptions? options, out ParameterRestoration? restoration, out string? error)
    {
        restoration = null;
        try
        {
            var known = Index(parameters);
            if (values.ValueKind != JsonValueKind.Object) throw new JsonException("Expected a parameter object.");
            RequireUniqueProperties(values);
            foreach (var entry in values.EnumerateObject())
                if (!known.ContainsKey(entry.Name)) throw new JsonException($"Unknown parameter '{entry.Name}'.");
            var proposals = new List<ParameterAssignment>(known.Count);
            foreach (var (id, parameter) in known)
            {
                if (!values.TryGetProperty(id, out var element)) throw new JsonException($"Missing parameter '{id}'.");
                try
                {
                    if (parameter.IsReadOnly) throw new InvalidOperationException("Parameter is read-only.");
                    var value = element.Deserialize(parameter.Meta.ValueType, options);
                    Check(parameter, value);
                    proposals.Add(new(parameter, value));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                { throw new JsonException($"Parameter '{id}': {ex.Message}", ex); }
            }
            restoration = new(proposals);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { error = ex.Message; return false; }
    }

    /// <summary>Reject duplicate object members, including nested members handled by custom converters.</summary>
    public static void RequireUniqueProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!seen.Add(property.Name)) throw new JsonException($"Duplicate JSON property '{property.Name}'.");
                RequireUniqueProperties(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) RequireUniqueProperties(item);
    }

    internal static void Check(IParameter parameter, object? value)
    {
        if (parameter.IsReadOnly) throw new InvalidOperationException($"Parameter '{parameter.Id}' is read-only.");
        if (parameter.Validate(value) is { } error)
            throw new ArgumentException($"Parameter '{parameter.Id}': {error}");
    }

    private static Dictionary<string, IParameter> Index(IEnumerable<IParameter> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var result = new Dictionary<string, IParameter>(StringComparer.Ordinal);
        foreach (var parameter in parameters)
        {
            ArgumentNullException.ThrowIfNull(parameter);
            if (string.IsNullOrWhiteSpace(parameter.Id)) throw new ArgumentException("Empty parameter identity.");
            if (!result.TryAdd(parameter.Id, parameter)) throw new ArgumentException($"Duplicate parameter identity '{parameter.Id}'.");
        }
        return result;
    }
}
