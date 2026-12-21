# Described parameters

Public types in `JWCEssentials.net.Binding`, assembly `JWCEssentials.net.dll`.
Originally exercised in CrystalImageLab, these specialize BoundVar<T> without
any graphical or application dependency. The example is a console program
using the installed NewAge reference to JWCEssentials.net (or a project reference).

## Contract and rationale

A parameter specializes BoundVar via its virtual Value property. It retains
typed storage, Getter and Setter, and can be used through a BoundVar reference.
Id is stable and author-supplied; it is not the display name. IDs must be
unique within an operation or other consumer's collection.

- `Parameter<T>`: typed value, typed Meta, Reset, Refresh, ValueChanged.
- `IParameter`: heterogeneous boxed access (UntypedValue), Validate,
  metadata, read-only state, and the same lifecycle methods.
- `ParameterMeta<T>`: immutable semantic description, typed default, optional
  inclusive ParameterRange<T>, permitted values and validator returning an
  error or null. Range uses Comparer<T>.Default or a supplied comparer;
  permitted values use EqualityComparer<T>.Default. The permitted list is
  copied, not a live view. The default must satisfy all constraints.
- `IParameterMeta`: non-generic view of the same metadata, including ValueType
  and boxed range/choices/default. Editors choose how to present the data.

No parsing, display format, slider, control layout or color is specified by
metadata. The consumer owns those decisions. These contracts are intentionally
small and not a reactive graph, a serialization format or a symbolic system.

## Examples

```csharp
using System;
using JWCEssentials.net.Binding;

var radius = new Parameter<int>("radius",
    new ParameterMeta<int>("Radius", "Box neighborhood radius", 2,
        units: "px", range: new ParameterRange<int>(0, 16)));
radius.ValueChanged += p => Console.WriteLine(p.UntypedValue);
radius.Value = 5;
radius.Reset();

int external = 3;
var bound = new Parameter<int>("amount",
    new ParameterMeta<int>("Amount", "Bounded amount", 4, range: new(0, 10)),
    getter: () => external,
    setter: value => external = Math.Min(value, 8));
bound.Value = 10; // Observable result is 8.
external = 7;
bound.Refresh(); // Detect external change without writing back.

IParameter[] parameters = [radius, bound];
foreach (var p in parameters)
    Console.WriteLine($"{p.Id}: {p.Meta.Name} = {p.UntypedValue}");
```

## Binding and observation policy

| Situation | Behavior |
| --- | --- |
| No getter or setter | Initialize local storage to validated metadata default. |
| Getter only | Read external state; assignment/reset are rejected as read-only. This is intentionally stricter than base BoundVar, whose local write would be hidden by the getter. |
| Setter only | Initialize local storage to default without invoking setter; after successful write, the requested value is the observable local value (normalization cannot be observed without a getter). |
| Getter + setter | Constructor reads getter without invoking setter. Validate candidate before setter, then read getter to observe actual result, including normalization or rejection. |
| Unchanged result | No ValueChanged event, even if setter was invoked. |
| Direct external change | Getter returns current value; ordinary reads do not consume notification. Explicit Refresh compares to the last observed value, raises only on difference, never writes back. |
| Invalid assignment | Throws ArgumentException before invoking setter. The non-generic contract accepts the actual type (or null where legal), no string/number/enum coercion. Validate provides a nonmutating error query. |
| Invalid external value | Exposed as-is; Refresh reports changes even when invalid. Validate can diagnose it. If assignment produces invalid external state, observe/notify the actual value and then throw InvalidOperationException. The parameter cannot undo external effects. |
| Setter/getter exception | Propagates. No guaranteed rollback; Refresh can observe later changes. |
| Reset | Ordinary validated assignment of metadata default, subject to setter normalization/read-only rules. |

The notification baseline is the initial observed value and the last
successfully observed assignment or Refresh, compared using
EqualityComparer<T>.Default. Updating the observation baseline precedes event
invocation. Mutation/reset/refresh of the same parameter from a setter,
validator or notification handler is rejected while an assignment or refresh
is active; reading is allowed. Exceptions from subscribers propagate after
the value has changed. User-supplied delegates should be well-behaved and
nonrecursive. There is no polling or cross-thread synchronization.

BoundVar's inherited mutable Getter/Setter are retained for compatibility.
A consumer rebinding them should explicitly Refresh; do not rebind during a
setter/notification. The ordinary BoundVar implementation remains unchanged.
For reference-valued parameters, metadata and snapshots are shallow; use
immutable values or define consumer-specific copying/ownership.

## Composite values

Use a record struct or another immutable value as T. For example, a
`Parameter<(float R, float G, float B)>` accepts an entire tuple assignment;
channel editors can read the current tuple and write a replacement that
changes one member. This produces at most one notification and introduces
no additional authoritative storage.
