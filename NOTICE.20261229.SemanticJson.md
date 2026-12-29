# Semantic JSON — December 29, 2026

The coordinated `feature/semantic-json-persistence` branches introduce
[ParameterJson and ParameterRestoration](docs/ParameterJson.md) without changing
the binding interfaces. Synchronize JWCEssentials, CrystalCatalystLibrary and
NewLib in that order after approved merges. Rebuild managed assemblies in
dependency order; CrystalCatalystLibrary also adds Windows clipboard format
registrations requiring a native rebuild on Windows. Run the registered
managed tests. No new manifest references or native dependencies are required.
