# NewAge .NET reference offerings

Refresh the workspace scripts and build JWCEssentials first. Then rebuild
CrystalCatalystLibrary and NewLib in that order if you use them. This stages
the manifests alongside their managed assemblies. The MethodPack aggregate
requires the updated NewAge_stage.sh and a command-line solution build.

Start with `newage_csproj list --source` to inspect checkouts or
`newage_csproj list --all` to inspect staged offerings and DLLs.
Preview a project edit with `newage_csproj apply MyApp.csproj MethodPack Mercury --dry-run`.
Existing csproj commands and consumer projects continue to work.

See the [CSProj manifest guide](docs/CSProj-Manifests.md) for standalone
use, authoring and collection.
