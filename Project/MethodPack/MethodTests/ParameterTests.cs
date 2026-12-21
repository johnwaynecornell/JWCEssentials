using JWCEssentials.net.Binding;
using Xunit;

namespace MethodTests;

public sealed class ParameterTests
{
    private readonly record struct Channels(float Red, float Green, float Blue);

    [Fact]
    public void CompositeValueHasOneAuthoritativeStorageAndNotification()
    {
        var parameter = new Parameter<Channels>("rgb", new("RGB", "Three components", new(0, 0, 0),
            validate: c => float.IsFinite(c.Red) && float.IsFinite(c.Green) && float.IsFinite(c.Blue) ? null : "Non-finite"));
        IParameter generic = parameter;
        var observed = new List<Channels>();
        generic.ValueChanged += p => observed.Add((Channels)p.UntypedValue!);
        parameter.Value = parameter.Value with { Red = 2.5f };
        generic.UntypedValue = parameter.Value with { Green = -.25f };
        Assert.Throws<ArgumentException>(() => parameter.Value = parameter.Value with { Blue = float.NaN });
        Assert.Equal(new Channels(2.5f, -.25f, 0), parameter.Value);
        Assert.Equal(2, observed.Count);
        Assert.Equal(typeof(Channels), generic.Meta.ValueType);
        generic.Reset();
        Assert.Equal(new Channels(0, 0, 0), observed[^1]);
    }

    private static ParameterMeta<int> Meta() => new("Radius", "Neighborhood", 2, "px", new(0, 10));

    [Fact]
    public void TypedAndUntypedValidationResetAndBoundVarDispatch()
    {
        var parameter = new Parameter<int>("radius", Meta());
        BoundVar<int> binding = parameter;
        IParameter generic = parameter;
        var changes = new List<int>();
        parameter.ValueChanged += p => changes.Add((int)p.UntypedValue!);
        Assert.Equal(2, binding.Value);
        binding.Value = 5;
        generic.UntypedValue = 5;
        Assert.Throws<ArgumentException>(() => binding.Value = 11);
        Assert.Throws<ArgumentException>(() => generic.UntypedValue = 4f);
        Assert.Throws<ArgumentException>(() => generic.UntypedValue = null);
        Assert.Equal(5, parameter.Value);
        generic.Reset();
        Assert.Equal(new[] { 5, 2 }, changes);
        Assert.Equal(typeof(int), generic.Meta.ValueType);
        Assert.Equal(0, generic.Meta.Range!.Value.Minimum); Assert.Equal(10, generic.Meta.Range.Value.Maximum);
        Assert.Throws<ArgumentException>(() => new ParameterMeta<int>("Invalid", "", 99, range: new(0, 10)));
        Assert.Throws<ArgumentException>(() => new ParameterRange<int>(10, 1));
    }

    [Fact]
    public void ExternallyBoundValuesObserveNormalizationAndRejection()
    {
        int external = 4, writes = 0;
        var p = new Parameter<int>("radius", Meta(), () => external, v =>
        {
            writes++;
            if (v != 9) external = Math.Min(v, 6);
        });
        var changes = new List<int>();
        p.ValueChanged += _ => changes.Add(p.Value);
        Assert.Equal(0, writes);
        Assert.Equal(4, p.Value);
        p.Value = 8;
        p.Value = 9;
        Assert.Equal(6, p.Value);
        Assert.Equal(new[] { 6 }, changes);
        Assert.Throws<ArgumentException>(() => p.Value = -1);
        Assert.Equal(2, writes);
        external = 1;
        Assert.Equal(1, p.Value); // Reading does not consume observation.
        p.Refresh(); p.Refresh();
        p.Reset();
        Assert.Equal(new[] { 6, 1, 2 }, changes);
        external = 20;
        p.Refresh();
        Assert.NotNull(((IParameter)p).Validate(p.Value));
        Assert.Equal(20, changes[^1]); // External writes are not silently corrected.
    }

    [Fact]
    public void GetterOnlySetterOnlyOrdinaryBoundVarAndNullableValues()
    {
        int external = 4;
        var read = new Parameter<int>("read", Meta(), () => external);
        Assert.True(read.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => read.Value = 3);
        int changes = 0; read.ValueChanged += _ => changes++;
        external = 5; read.Refresh(); Assert.Equal(1, changes);
        var write = new Parameter<int>("write", Meta(), setter: v => external = v);
        Assert.Equal(2, write.Value); Assert.Equal(5, external);
        write.Value = 7; Assert.Equal(7, external); Assert.Equal(7, write.Value);
        var original = new BoundVar<int>(() => external, null);
        original.Value = 3; Assert.Equal(7, original.Value);
        IParameter nullable = new Parameter<string?>("nullable", new("Optional", "", null));
        nullable.UntypedValue = "hello"; nullable.Reset(); Assert.Null(nullable.UntypedValue);
        IParameter[] heterogeneous = [read, write, nullable];
        Assert.Equal(new[] { "read", "write", "nullable" }, heterogeneous.Select(p => p.Id));
    }

    [Fact]
    public void PermittedValuesCustomValidationAndReentrantMutation()
    {
        var allowed = new[] { 1, 2 };
        var meta = new ParameterMeta<int>("Choice", "", 1, permittedValues: allowed, validate: v => v == 2 ? "Disabled" : null);
        allowed[0] = 9;
        var p = new Parameter<int>("choice", meta);
        Assert.Equal("Disabled", ((IParameter)p).Validate(2));
        Assert.NotNull(((IParameter)p).Validate(9));
        var q = new Parameter<int>("q", Meta());
        q.ValueChanged += _ => Assert.Throws<InvalidOperationException>(() => q.Reset());
        q.Value = 4;
        Assert.Equal(4, q.Value);
    }

    [Fact]
    public void SetterExceptionAndInvalidNormalizedValueAreDistinct()
    {
        int external = 2;
        var p = new Parameter<int>("x", Meta(), () => external, v =>
        {
            external = v == 5 ? 99 : v;
            if (v == 7) throw new IOException("setter failed");
        });
        var changes = new List<int>(); p.ValueChanged += _ => changes.Add(p.Value);
        Assert.Throws<InvalidOperationException>(() => p.Value = 5);
        Assert.Equal(99, p.Value); Assert.Equal(new[] { 99 }, changes);
        Assert.Throws<IOException>(() => p.Value = 7);
        p.Refresh();
        Assert.Equal(new[] { 99, 7 }, changes);
    }
}
