namespace JWCEssentials.net.Binding;

public interface IParameterMeta
{
    string Name { get; }
    string Description { get; }
    string? Units { get; }
    Type ValueType { get; }
    object? DefaultValue { get; }
    IReadOnlyList<object?>? PermittedValues { get; }
    (object? Minimum, object? Maximum)? Range { get; }
}
