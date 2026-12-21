namespace JWCEssentials.net.Binding;

/// <summary>Heterogeneous described parameter contract.</summary>
public interface IParameter
{
    string Id { get; }
    IParameterMeta Meta { get; }
    object? UntypedValue { get; set; }
    bool IsReadOnly { get; }
    string? Validate(object? value);
    event Action<IParameter>? ValueChanged;
    void Reset();
    void Refresh();
}
