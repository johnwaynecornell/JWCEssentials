# Semantic parameter JSON

`JWCEssentials.net.Binding.ParameterJson` captures a complete object keyed by
the ordinal, case-sensitive `IParameter.Id`, not display labels. It uses the
receiving parameter's `Meta.ValueType` and caller-provided System.Text.Json
options/converters; the document never supplies a CLR type to activate. No
change to BoundVar, Parameter or IParameter is necessary.

## Headless example

```csharp
using JWCEssentials.net.Binding;
using System.Text.Json;
using System.Text.Json.Serialization;

var radius = new Parameter<double>("radius", new("Radius", "", 4.5));
var art = new Parameter<ArtSettings>("settings",
    new("Art settings", "", new(1.25, "Snow\n雪")));
IParameter[] parameters = [radius, art];
var options = new JsonSerializerOptions { WriteIndented = true };
options.Converters.Add(new JsonStringEnumConverter(null, false));
// Add your own JsonConverter<ArtSettings> here if a custom representation
// is needed; capture and restore must share the same codec.
string json = ParameterJson.Capture(parameters, options);
radius.Value = 8;
if (ParameterJson.TryPrepare(json, parameters, options,
    out var restoration, out var error))
{
    // Inspect restoration.Assignments and enforce cross-parameter policy.
    restoration!.Commit();
}
else Console.WriteLine(error);

public sealed record ArtSettings(double Amplitude, string Caption);
```

The payload alone is an object such as
`{"radius":4.5,"settings":{"Amplitude":1.25,"Caption":"Snow\\n雪"}}`.
The application owns format identity, version, file and clipboard transport.
The JsonElement overload lets a versioned envelope supply its parameter object.

## Restoration guarantees

- Capture rejects duplicate identities, invalid and read-only values, or
  serialization failures; use the same portable writable collection for restore.
- TryPrepare rejects malformed JSON, missing/unknown identifiers, duplicate
  object properties (including nested objects), read-only targets, deserialize
  failures and semantic validation errors. It makes no assignments and does
  not raise value-change events. It returns a diagnostic rather than throwing
  for ordinary failures. Caller converters and validators must themselves
  be safe and side-effect free. Runtime reference types do not encode C#
  nullable annotations; use semantic validators for required reference values.
- The read-only proposal list contains parameter references and deserialized
  values, not snapshots of the previous configuration. Immutable composites
  are ideal; mutable values are not deep-frozen. Use on the owner's thread,
  promptly after preparation. Inspect all assignments for application-level
  invariants, source availability and policy before committing.
- Commit revalidates every assignment before writing, then assigns in receiving
  collection order using the existing BoundVar contract. Normalization and
  notifications remain the responsibility of the destination. An arbitrary
  external setter or observer may throw or change other values after writes
  begin; there is **no general transaction or rollback guarantee**. The composer
  must coordinate notification-sensitive observers and synchronization. Do not
  use this API to restore arbitrary resources or external side-effecting
  properties without appropriate application policy.

No presentation metadata, delegates, subscriptions, or caches are serialized.
For custom composite values, choose explicit codecs that preserve authoring
intent and reject invalid representations. Do not enable untrusted polymorphic
type activation in caller options. Partial overlays are not supported.

## Compact, human-readable presentation

Formatting is independent of parameter serialization. For any valid JSON
document, the reusable `JWCEssentials.net.JsonFormatting.Compact` offering
keeps larger structural objects and collections indented, while putting short
scalar arrays and objects containing only scalars or scalar arrays on one line.

```csharp
using JWCEssentials.net;

string readable = JsonFormatting.Compact(json);
string narrower = JsonFormatting.Compact(json, maxLineLength: 80);
```

For example:

```json
{
  "domain": { "minimum": -12, "maximum": 12 },
  "stops": [
    { "position": -12, "color": [0.1, 0.02, 0.2, 0.0] },
    { "position": null, "color": [0.6, 0.1, 0.9, 0.8] }
  ]
}
```

The default soft line width is 120 characters, with two-space indentation.
A long individual string, number or property name may exceed the preference;
values are never split, rounded or truncated. Formatting copies original JSON
tokens, including escaped names/strings, number spellings, property order and
duplicates, and changes only insignificant whitespace. It validates JSON syntax
but does not validate semantic values or reject duplicate keys; those remain the
codec/restoration's responsibility. Conventional JSON and compact presentation
can be parsed by the same receiving codec. The formatter has no IO, binding or
application dependencies and works with both existing target frameworks.
