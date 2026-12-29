using System.Text.Json;
using System.Text.Json.Serialization;
using JWCEssentials.net.Binding;
using Xunit;

namespace MethodTests;

public sealed class ParameterJsonTests
{
    public sealed record Spec(double X, string Text);
    private static Parameter<int> Number(string id = "radius") => new(id,new("Decorative name","",3,range:new(0,10)));
    private static JsonSerializerOptions Options() => new() { Converters = { new JsonStringEnumConverter(null,false) } };

    [Fact]
    public void PrepareRoundTripDoesNotWriteUntilCommit()
    {
        var number = Number();
        var spec = new Parameter<Spec>("settings",new("Settings","",new(1.2345678901234567,"雪\n🙂")));
        var optional = new Parameter<int?>("optional",new("Optional","",null));
        IParameter[] source = [number,spec,optional];
        var json = ParameterJson.Capture(source,Options());
        var other = Number(); other.Value = 8;
        var target = new Parameter<Spec>("settings",new("Changed label","",new(0,"")));
        var maybe = new Parameter<int?>("optional",new("New label","",42));
        int changes = 0; other.ValueChanged += _ => changes++;
        Assert.True(ParameterJson.TryPrepare(json,[other,target,maybe],Options(),out var proposal,out var error),error);
        Assert.Equal(8,other.Value); Assert.Equal(0,changes);
        Assert.Equal(3,proposal!.Assignments.Count);
        proposal.Commit();
        Assert.Equal(3,other.Value); Assert.Equal(spec.Value,target.Value); Assert.Null(maybe.Value); Assert.Equal(1,changes);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"radius\":4,\"extra\":0}")]
    [InlineData("{\"radius\":4,\"radius\":5}")]
    [InlineData("{\"radius\":99}")]
    [InlineData("{\"radius\":null}")]
    [InlineData("{\"radius\":\"4\"}")]
    [InlineData("{")]
    public void InvalidConfigurationsCannotMutate(string json)
    {
        var p = Number(); int changes=0; p.ValueChanged += _ => changes++;
        Assert.False(ParameterJson.TryPrepare(json,[p],null,out var proposal,out var error));
        Assert.Null(proposal); Assert.NotNull(error); Assert.Equal(3,p.Value); Assert.Equal(0,changes);
    }

    [Fact]
    public void DuplicateIdentityReadOnlyAndNestedDuplicateRejected()
    {
        var n=Number();
        Assert.Throws<ArgumentException>(()=>ParameterJson.Capture([n,Number()]));
        Assert.False(ParameterJson.TryPrepare("{\"radius\":3}",[n,Number()],null,out _,out _));
        var ro=new Parameter<int>("radius",new("Read only","",3),()=>3);
        Assert.False(ParameterJson.TryPrepare("{\"radius\":3}",[ro],null,out _,out _));
        var composite=new Parameter<Spec>("settings",new("Settings","",new(0,"")));
        Assert.False(ParameterJson.TryPrepare("{\"settings\":{\"X\":0,\"X\":1,\"Text\":\"a\"}}",[composite],null,out _,out _));
    }

    [Fact]
    public void CallerConverterAndEnum()
    {
        var p = new Parameter<DayOfWeek>("day",new("Day","",DayOfWeek.Friday));
        var result = ParameterJson.Capture([p],Options());
        Assert.Contains("Friday",result);
        Assert.True(ParameterJson.TryPrepare(result,[p],Options(),out var restoration,out _));
        restoration!.Commit();
        Assert.False(ParameterJson.TryPrepare("{\"day\":999}",[p],Options(),out _,out _));
    }

    [Fact]
    public void CommitRevalidatesBeforeWritingButExternalSettersAreNotTransactions()
    {
        var first=Number();
        var second=new Parameter<int>("other",new("Other","",2),setter:_=>throw new InvalidOperationException("External setter"));
        Assert.True(ParameterJson.TryPrepare("{\"radius\":5,\"other\":6}",[first,second],null,out var proposal,out _));
        Assert.Throws<InvalidOperationException>(()=>proposal!.Commit());
        Assert.Equal(5,first.Value); Assert.Equal(2,second.Value);
    }
}
