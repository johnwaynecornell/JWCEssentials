namespace JWCEssentials.net.Binding;

/// <summary>
/// Described BoundVar specialization. Validation applies to assignments; Refresh observes
/// external changes without writing back. UI-thread/single-owner use, not thread-safe.
/// </summary>
public sealed class Parameter<T> : BoundVar<T>, IParameter
{
    private T observed;
    private bool changing;
    public string Id { get; }
    public ParameterMeta<T> Meta { get; }
    IParameterMeta IParameter.Meta => Meta;
    public bool IsReadOnly => Getter is not null && Setter is null;
    public event Action<IParameter>? ValueChanged;

    public Parameter(string id, ParameterMeta<T> meta, Func<T>? getter = null, Action<T>? setter = null)
        : base(getter, setter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
        Meta = meta ?? throw new ArgumentNullException(nameof(meta));
        storedValue = meta.DefaultValue;
        observed = Value; // Do not invoke an external setter during construction.
    }

    public override T Value
    {
        get => base.Value;
        set
        {
            BeginChange();
            try
            {
                if (IsReadOnly) throw new InvalidOperationException("Parameter has a getter but no setter.");
                if (Meta.Validate(value) is { } error) throw new ArgumentException(error, nameof(value));
                base.Value = value;
                T actual = Value;
                Observe(actual);
                if (Meta.Validate(actual) is { } actualError)
                    throw new InvalidOperationException("External setter produced an invalid value: " + actualError);
            }
            finally { changing = false; }
        }
    }

    public void Reset() => Value = Meta.DefaultValue;

    public void Refresh()
    {
        BeginChange();
        try { Observe(Value); }
        finally { changing = false; }
    }

    private void BeginChange()
    {
        if (changing) throw new InvalidOperationException("Reentrant parameter mutation or refresh.");
        changing = true;
    }

    private void Observe(T actual)
    {
        if (EqualityComparer<T>.Default.Equals(observed, actual)) return;
        observed = actual;
        ValueChanged?.Invoke(this);
    }

    private static bool TryType(object? value, out T typed)
    {
        if (value is T t) { typed = t; return true; }
        if (value is null && default(T) is null) { typed = default!; return true; }
        typed = default!;
        return false;
    }

    object? IParameter.UntypedValue
    {
        get => Value;
        set
        {
            if (!TryType(value, out T typed)) throw new ArgumentException($"Expected {typeof(T).Name}.", nameof(value));
            Value = typed;
        }
    }

    string? IParameter.Validate(object? value) =>
        TryType(value, out T typed) ? Meta.Validate(typed) : $"Expected {typeof(T).Name}.";
}
