namespace JWCEssentials.net.Binding;

public class BoundVar<T>
{
    public Func<T>? Getter { get; set; } = null;
    public Action<T>? Setter { get; set; } = null;

    protected T storedValue = default!;
    
    public BoundVar()
    {

    }
    
    public BoundVar(Func<T>? getter, Action<T>? setter)
    {
        Getter = getter;
        Setter = setter;
    }

    public T Value
    {
        get => Getter is null
            ? storedValue
            : storedValue = Getter();
        
        set
        {
            Setter?.Invoke(value);
            storedValue = value;
        }
    }
}