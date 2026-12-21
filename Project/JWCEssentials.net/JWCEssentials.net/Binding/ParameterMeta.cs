namespace JWCEssentials.net.Binding;

/// <summary>Inclusive typed bounds; uses the default comparer unless explicitly supplied.</summary>
public sealed class ParameterRange<T>
{
    public T Minimum { get; }
    public T Maximum { get; }
    private readonly IComparer<T> comparer;
    public ParameterRange(T minimum, T maximum, IComparer<T>? comparer = null)
    {
        this.comparer = comparer ?? Comparer<T>.Default;
        if (this.comparer.Compare(minimum, maximum) > 0)
            throw new ArgumentException("Minimum must not exceed maximum.");
        Minimum = minimum;
        Maximum = maximum;
    }
    public bool Contains(T value) => comparer.Compare(value, Minimum) >= 0 && comparer.Compare(value, Maximum) <= 0;
}

/// <summary>Semantic description, independent of any presentation or editor.</summary>
public sealed class ParameterMeta<T> : IParameterMeta
{
    public string Name { get; }
    public string Description { get; }
    public string? Units { get; }
    public T DefaultValue { get; }
    public ParameterRange<T>? Range { get; }
    public IReadOnlyList<T>? PermittedValues { get; }
    private readonly Func<T, string?>? validator;
    private readonly IReadOnlyList<object?>? untypedValues;

    public ParameterMeta(string name, string description, T defaultValue, string? units = null,
        ParameterRange<T>? range = null, IEnumerable<T>? permittedValues = null, Func<T, string?>? validate = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Description = description ?? throw new ArgumentNullException(nameof(description));
        Units = units;
        DefaultValue = defaultValue;
        Range = range;
        PermittedValues = permittedValues is null ? null : Array.AsReadOnly(permittedValues.ToArray());
        untypedValues = PermittedValues is null ? null : Array.AsReadOnly(PermittedValues.Cast<object?>().ToArray());
        validator = validate;
        if (Validate(defaultValue) is { } error)
            throw new ArgumentException("Invalid default: " + error, nameof(defaultValue));
    }

    public string? Validate(T value)
    {
        if (Range is { } range && !range.Contains(value))
            return $"Expected a value between {range.Minimum} and {range.Maximum}.";
        if (PermittedValues is { } values && !values.Contains(value))
            return "Value is not among the permitted choices.";
        return validator?.Invoke(value);
    }

    Type IParameterMeta.ValueType => typeof(T);
    object? IParameterMeta.DefaultValue => DefaultValue;
    IReadOnlyList<object?>? IParameterMeta.PermittedValues => untypedValues;
    (object?, object?)? IParameterMeta.Range => Range is { } bounds ? (bounds.Minimum, bounds.Maximum) : null;
}
