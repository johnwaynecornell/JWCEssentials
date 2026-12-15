# Discover and apply .NET references

A CSProj manifest describes what a library's **consumer** needs. A provider
can build against another project while its users consume a staged DLL.
The author chooses that public contract. The commands never walk a provider
project graph to generate it. The result in your project is ordinary MSBuild
XML. No manifest reader runs when you build the consumer.

## Command reference

~~~text
newage_csproj path
newage_csproj list [--all] [--native]
newage_csproj natives [NAME... | --app DIR] [--direct] [--platform OS | --all-platforms] [--json | --bare]
newage_csproj inspect DIR [--recursive] [--platform OS | --all-platforms] [--json]
newage_csproj inspect DIR --bare
newage_csproj check (NAME... | --app DIR | --all) [--lane OS/ARCH/TOOLCHAIN] [--json | --bare]
newage_csproj show NAME [NAME ...] [--recursive]
newage_csproj apply App.csproj NAME [NAME ...] [--recursive] [--dry-run] [-u|--update]
csproj_apply_manifest App.csproj FILE [FILE ...] [--catalog DIR] [--recursive] [--dry-run] [-u|--update]
~~~

For staged commands add `--config CONFIG` and/or `--framework TFM`, or
select one directory with `--ref-dir DIR`. For source discovery add
`--source` and optionally `--repo REPO` to any command except path.
`--all` is for staged lists only. Run either command without arguments for help.

## Try JWCEssentials alone

After building the native and managed projects, try these commands in a
.NET 10 console project. Replace MyApp.csproj with your project filename.

~~~bash
newage_csproj list --source --repo JWCEssentials
newage_csproj show MethodPack Mercury AnsiEffectSniffer --recursive
newage_csproj apply MyApp.csproj MethodPack Mercury AnsiEffectSniffer --dry-run
newage_csproj apply MyApp.csproj MethodPack Mercury AnsiEffectSniffer
~~~

| Offering | What you get |
| --- | --- |
| JWCEssentials.net | Contexts and bindings for .NET 8 and 10. Select a framework for staged show when both are present. |
| AnsiEffectSniffer | ANSI callbacks plus JWCEssentials.net. Effect lookup uses native JWCEssentials. |
| Mercury | UltraNumber.dll. Arithmetic requires the native Mercury library. |
| FluentCommandLine | Typed command grammar |
| CLIExpander | Argument expansion and parameter sweeps |
| JWCFarm | Streaming and metrics plus JWCEssentials.net |
| MethodPack | FluentCommandLine, CLIExpander and JWCFarm together |

The combined example adds six distinct assembly references. Run
`bash Tools/NewAgeTesting/test_manifest_consumer.sh` from the JWCEssentials
root in a configured workspace for a disposable consumer smoke test.

## First project

Enter your workspace and build JWCEssentials managed tools with the .NET 10
SDK. Build CrystalCatalystLibrary for this example. NewLib builds after
CrystalCatalystLibrary. In a fresh source checkout you can inspect providers
as soon as the tools are available.

~~~bash
newage_csproj
newage_csproj list --source --repo CrystalCatalystLibrary
newage_csproj path
newage_csproj list --all
newage_csproj show CrystalOpenGL
newage_csproj show CrystalOpenGL --recursive

dotnet new console -n MyCrystalApp -f net10.0
cd MyCrystalApp
newage_csproj apply MyCrystalApp.csproj CrystalOpenGL --dry-run
newage_csproj apply MyCrystalApp.csproj CrystalOpenGL
dotnet build
~~~

For a quick headless check, replace Program.cs with this and run `dotnet run`.

~~~csharp
if (!CrystalOpenGL.GLPixFormatMap.TryGetUploadFormat(
    "rgba:int8", out var format, out var pixels, out var type))
    throw new Exception("Unexpected format");
Console.WriteLine($"{format} {pixels} {type}");
~~~

For a second project try `newage_csproj show NewLib_Crystal --recursive`
and `newage_csproj apply MyColorApp.csproj NewLib_Crystal`. This brings in
the core NewLib offering, the CrystalSkia offering and the adapter assembly.
Try `Console.WriteLine(NewLib_Skia.NewLib_SK.SKColorFromHex("#1234AB"));`.
Native windowing and GL contexts still require their normal runtime setup.

## Combine offerings in one edit

Put the project first, followed by one or more offering names. In a .NET 10
console project with both providers built, try

~~~bash
newage_csproj show NewLib_Crystal CrystalOpenGL --recursive
newage_csproj apply PilotRefsProj.csproj NewLib_Crystal CrystalOpenGL --recursive --dry-run
newage_csproj apply PilotRefsProj.csproj NewLib_Crystal CrystalOpenGL
~~~

Apply always follows every authored include. Adding `--recursive` to apply
prints the contributing files and distinct requirement count. Applying
`NewLib_Crystal` alone already adds a direct reference to NewLib, so
`Console.WriteLine(NewLib.Numeric.Clamp(1.5));` works without listing NewLib
again. Recursion follows manifest includes only.

The commands resolve all selected offerings together. Shared requirements
are added once. A conflict anywhere stops the entire edit, even with
`--update`. A changed project receives one backup. Standalone files compose
the same way with `csproj_apply_manifest App.csproj A.cs_proj.json B.cs_proj.json`.
Named includes still need `--catalog DIR`.

## Native requirements and application inspection

### Plan a package from a build directory

Start with your application's build or publish directory. No app manifest is
required. In Bash, set `app` to the output you intend to ship and compare
these three lists.

~~~bash
app=./bin/Debug/net10.0
newage_csproj inspect "$app" --bare
newage_csproj natives --app "$app" --bare
newage_csproj check --app "$app" --bare
~~~

| Question | Command | How to read each line |
| --- | --- | --- |
| What do I already have? | `inspect` | A file relative to `$app`, including package assets and settings. |
| Which native files should I account for? | `natives` | A name or companion path declared by a matched offering or its includes, even if absent from the output. |
| Where can I find those files? | `check` | A file found in the selected staging lane, relative to `$NewAge`. Check the exit code before using a partial list. |

For example, CrystalTestExplorer can use native windowing even when its
output contains no `libCrystalCatalystLibrary.so`. The managed binding
identifies the offering that declares the library. On Linux, the Wayland
clipboard backend also needs `crystal-clipboard` beside that library.

To see Linux and Windows declarations together, run
`newage_csproj natives --app "$app" --all-platforms --bare`.
Adding `--all-platforms` to `inspect --bare` leaves its list unchanged.
It already includes every file in the output tree, including assets for
other platforms.

For packaging decisions, run `newage_csproj check --app "$app" --json`.
Review optional files, missing requirements and unmatched assemblies.
These commands do not copy files or establish complete runtime coverage.

### Explore declarations and staging

~~~bash
newage_csproj list --native
newage_csproj natives CrystalOpenGL NewLib_Crystal
newage_csproj natives CrystalOpenGL --direct
newage_csproj natives Mercury --platform Windows --source
newage_csproj natives CrystalOptics --all-platforms --json
newage_csproj inspect ./bin/Debug/net10.0
newage_csproj inspect ./bin/Debug/net10.0 --recursive --json
newage_csproj natives --app ./bin/Debug/net10.0
newage_csproj check --app ./bin/Debug/net10.0 --json
newage_csproj check JWCCommandSpawn.net --framework net10.0 --lane Windows/AMD64/msvc
~~~

* **What does a provider declare?** `show` displays each direct declaration.
  `show --recursive` walks authored includes. `list --native` includes offerings
  with at least one direct or inherited file on either platform, including optional
  files. `natives` combines all named roots and includes unless you use `--direct`.
  Select Linux or Windows with `--platform`, or both with `--all-platforms`.
  The default follows NewAge_Lane, falling back to the host OS. Queries need
  no native build. Existing source, repository and staged catalog options apply.
* **What did the build produce?** Point `inspect` at one build or publish output.
  No app manifest or prior application of an offering is needed. It always scans
  subdirectories and reads PE metadata without loading assemblies. It follows
  linked files, skips directory links and warns about broken file links.
  It shows managed assemblies, satellites, native PE images and ELF files.
  JSON also lists other files, including companion scripts. `--recursive` adds
  included providers to directly matched offerings. `natives --app DIR` resolves
  those same includes by default. Scanning cannot tell which APIs run or which
  of several runtime assets the loader will select.
* **Which files are staged?** `check` follows includes from names or `--app DIR`.
  It looks under `$NewAge/{lib,bin}/CONFIG/PLATFORM/ARCH/TOOLCHAIN` using
  NewAge_Config (default Debug) and NewAge_Lane. Supply `--lane OS/ARCH/TOOLCHAIN`
  for another existing lane or when the context has no lane. With `check`,
  `--config` selects the native configuration even for `--source` or `--ref-dir`.
  File presence tests do not establish permissions, ABI compatibility, loader
  success or complete dependencies. A matching file in the app does not satisfy
  a staging check. Collection and distribution are separate steps.

### List native files

`list --native` lists offerings. Run `newage_csproj natives` without names to
list distinct declared files and their providers. Use `check --all` to verify
that inventory. Both commands resolve each staged framework separately
before combining native requirements, preserving declaration origins in JSON.
Use `--framework net10.0` for one framework. Unrelated managed package versions
can coexist in the inventory. Source discovery supports `--repo` to select
roots and follows their includes across repositories. Add `--direct` to
`natives` to restrict the result to direct declarations.

~~~bash
newage_csproj natives --source --repo NewLib --bare
newage_csproj natives --platform Windows --bare
newage_csproj natives --all-platforms --bare
newage_csproj inspect bin/Debug/net10.0 --bare
newage_csproj check --all --bare > available.txt
newage_csproj check --app bin/Debug/net10.0 --bare
~~~

`--bare` prints sorted, LF-terminated paths with forward slashes, one per line.
Read them with `while IFS= read -r file` to preserve spaces. Native lists include
optional artifacts. Use JSON for optional status, origins or missing files.

* `natives --bare` prints names such as `libMercury.so` and preserves declared
  subdirectories such as `tools/helper`. It omits the staging surface. For a
  known lib offering, join the name to `$(newage_named_path.sh lib)`. Use
  `newage_named_path.sh bin` for bin artifacts. With `--all-platforms` you get
  the combined list even before building. Identical output lines appear once
  across surfaces and platforms. Use JSON when you need those distinctions.
* `inspect DIR --bare` lists every observed file relative to DIR, including
  settings, metadata and nested runtime assets. It skips directory links and
  lists file links by name. It needs no catalog or metadata selection, even
  with several apps in one directory. Discovery, platform and recursion options
  have no effect on this file list. Filenames containing line breaks cause an
  error before any lines are printed.
* `check --bare` prints only files found in staging, relative to `$NewAge`,
  such as `lib/Debug/Linux/x86_64/gcc/libMercury.so`. Use `"$NewAge/$file"`
  from any working directory. Check the exit code before using the list.
  A failed check may still print the files it found.

The native commands only list declared artifacts. In a configured Bash context
use `ls "$(newage_named_path.sh lib)"` or `ls "$(newage_named_path.sh bin)"`
to see the physical directories.

### From an assembly to an offering

The simple assembly identity in PE metadata must match the manifest filename
stem **and** a direct assembly reference in that file, ignoring case.
`UltraNumber.cs_proj.json` owns UltraNumber and offers Mercury. An observed
JWCEssentials.net never implies all its consumers. MethodPack has no
identifying assembly. Multiple candidate owners are an error. Use a narrower
catalog or source repository. Matching by simple name cannot certify a version,
publisher or build. Unmatched assemblies remain visible.

A top-level `.deps.json` supplies target framework, package and runtime asset
metadata. The scanner reports only files it actually sees as observations.
When several metadata files exist, use `--deps MyApp.deps.json` to select
one by filename. All files in that directory tree still count. Use separate
outputs for isolation. Missing metadata produces a warning. Pass `--framework`
when staged framework selection is ambiguous or to override metadata.

### Authoring native declarations

~~~json
{
  "name": "Widget",
  "myReferences": ["Widget"],
  "native": {
    "Linux": { "lib": ["libWidget.so"], "optionalLib": ["widget-helper"] },
    "Windows": { "lib": ["Widget.dll"], "bin": ["tools/helper.exe"] }
  }
}
~~~

Use `lib` and `bin` for files in those staging surfaces. NewAge shared
libraries normally stage in `lib` on both systems. `optionalLib` and
`optionalBin` record feature-specific files. For example, Linux Wayland
clipboard access needs executable `crystal-clipboard` beside
`libCrystalCatalystLibrary.so`. Check its individual status for that backend.
Keep NuGet runtime assets and system drivers out of these lists. Describe any
conditions to your users. Apply changes managed references only and never
copies files, adds build targets or edits loader paths.

Paths are relative with forward slashes. Use letters, digits, underscores,
dots, plus signs, hyphens and internal spaces. Avoid empty components,
dot segments, trailing dots, reserved device names and linked subdirectories.
Staged file links are supported. Identity includes platform, surface and path,
case-sensitive on Linux and case-insensitive on Windows. A required declaration
wins over an optional one and the combined entry retains both origins.

Omit `native` for an unaudited offering. An omitted platform leaves that platform
unknown. `"Windows": {}` explicitly declares zero direct staged files for Windows.
Includes still apply. Existing manifests remain valid. Older readers reject
unknown keys even in unrelated manifests in the same catalog. Upgrade and rebuild
the managed tools before using a catalog with these keys.

### Scripted reports

`natives`, `inspect` and `check` accept `--json`. Standard output contains one
version 1 JSON document. `application.files` uses relative paths and
`application.dependencies` holds package and asset metadata. `matchedOfferings`
lists the roots. `providers` records owner assembly, file, includes, root flag and
per-platform declaration status. `nativeRequirements` records platform, surface,
path, optional flag, origins, possible application path matches by suffix,
staged path and status. Only check probes staging. Other commands report
`unchecked`. Inspect `warnings` and `unmatchedAssemblies` even on success.

| Exit | Meaning |
| --- | --- |
| 0 | Report produced. For check, all known required files were present or requirements explicitly empty. Coverage may be partial. |
| 1 / 2 | Operational or validation failure / usage error. Diagnostic on stderr, no report. |
| 3 | Required file missing from an existing surface. |
| 4 | No matched declaration for this platform, including no matched offering. |
| 5 | Required staging surface unavailable. Takes precedence over missing files. |

Codes 3–5 apply to check only and return a report. Optional absences never
fail a check. After relocating a collection, run `check --app` again against
the collected context. Reports describe the selected workspace at query time.

## Which catalog am I looking at?

* **Staged** is the default. `path` prints the actual directories under
  `$NewAge/DotNet/Libs/lib/<configuration>/<framework>`. `list` shows
  offerings in each. `list --all` also prints DLLs, including unadvertised
  ones. For an individual DLL you can still use
  `csproj_add_my_references MyApp.csproj Lightning.V1`.
* **Source** uses `NewAgeRepo.lst` and follows `Dev/NewAgeDeps.lst`
  recursively, taking the workspace-relative field before the first pipe.
  Blank lines and comments are ignored. Registered directory links are
  supported. Nested links, hidden directories, nested Git roots and common
  output trees such as bin, obj, build, out and artifacts are skipped.
  Missing registered checkouts and dependency cycles are errors.
  `--repo NewLib` filters source listings or restricts all requested roots.
  Named includes still see the complete source catalog across repositories.
* **Explicit directory** uses `--ref-dir DIR` for one flat staged catalog.
  It works without a workspace. It cannot be combined with source or
  configuration selection (except native configuration for check). It selects input files only. Generated paths
  still follow the provider's declared convention.
* **Explicit file** uses `csproj_apply_manifest App.csproj File.cs_proj.json`.
  Relative includes resolve beside each declaring file. For named includes
  supply `--catalog DIR` with a flat set of manifests. No workspace or
  implicit source search is performed.

Catalogs are built in memory. Fix malformed JSON in the selected catalog
before using it. `show` prints each root file, description, direct includes
and declarations. `--recursive` resolves the graph, displays each provider
and its origin once, and reports a distinct requirement count. Applying
always resolves the entire graph.

Staged configuration defaults to `NewAge_Config` or Debug. Use
`--config Release --framework net10.0` to select explicitly. Without a
framework, path and list enumerate all choices. Apply first uses a single
literal unconditional project target when available. Otherwise queries by name and
apply require a single framework containing all requested names. Explicit
selection does not retarget your project. For multiple targets verify the
offering is valid for **every** target, since additions are unconditional.
Use `dotnet build -c Release` for a Release staging surface.

## Publish an offering

Place `Widget.cs_proj.json` alongside `Widget.csproj`. For example, this
hypothetical provider offers one assembly with a NuGet dependency.

~~~json
{
  "name": "Widget",
  "description": "Widget OpenGL rendering helpers.",
  "include": [],
  "myReferences": ["Widget"],
  "references": [],
  "packageReferences": [
    "<PackageReference Include=\"Silk.NET.OpenGL\" Version=\"2.22.0\" />"
  ]
}
~~~

Only `name` is required. Use a distinct literal name, with letters, digits,
underscores, dots, plus signs or hyphens. Start with a letter, digit,
underscore or plus sign. JSON keys are case sensitive. Duplicate and unknown
keys are errors. Offering names are case insensitive and independent of
assembly names. For example, `CrystalSkia.net.cs_proj.json` offers
`CrystalSkia`. Multiple matches for a requested name are ambiguous.

* `include` accepts names or explicit relative paths ending in
  `.cs_proj.json`, using forward slashes. Use names for staged composition.
  A relative path must exist in each distribution where it is used.
  Missing includes, cycles and excessive depth fail before any edit.
* `myReferences` takes simple assembly names without the DLL suffix. This
  produces `<Reference Include="$(MyReferencePath)\Widget.dll" />`.
  The property is `$(NewAge)\DotNet\Libs\lib\$(Configuration)\$(TargetFramework)`.
* `references` and `packageReferences` contain individual XML elements.
  For a conventional assembly use
  `<Reference Include="Widget"><HintPath>vendor/Widget.dll</HintPath></Reference>`.
  A relative HintPath is interpreted by MSBuild from the consumer.
  Use a single Include with simple scalar metadata. Supported assembly
  metadata includes HintPath, Aliases, Private, SpecificVersion and
  EmbedInteropTypes. Package metadata includes Version, PrivateAssets,
  IncludeAssets, ExcludeAssets, GeneratePathProperty and NoWarn. Conditions,
  arbitrary property expressions beyond `$(MyReferencePath)`, targets and
  imports are outside this vocabulary. Inspect and trust the source of
  packages and references before applying.

A bundle can contain only `{"name":"Studio","include":["CrystalSkia","CrystalOpenGL"]}`.
It needs no Studio assembly. Place it within a registered repository for
source discovery, or distribute it in a chosen catalog directory.

For normal project staging, use the existing post-build convention.

~~~xml
<PropertyGroup>
  <MyReferencePath>$(NewAge)\DotNet\Libs\lib\$(Configuration)\$(TargetFramework)</MyReferencePath>
</PropertyGroup>
<Target Name="PostBuild" AfterTargets="PostBuildEvent">
  <Exec Command="bash NewAge_stage.sh '$(MSBuildProjectName)' '$(MyReferencePath)' '$(OutputPath)/'" />
</Target>
~~~

Run from the project directory as MSBuild does by default. The staging
helper links the authored file directly, so edits are visible immediately
even before a new binary is built. Rebuild after adding or deleting a file.
An old output copy cannot restore a deleted project companion. Renaming a
project or removing a provider entirely leaves its old staging name outside
the next project's responsibility. Remove those obsolete links explicitly.
For calls without a matching project or source companion, the script checks
the output directory. Windows file links require the usual symlink permissions.

### Stage a bundle

For a bundle without an assembly, put the manifest beside the solution
and stage it once after a successful solution build. For example,
[MethodPack](../Project/MethodPack/after.MethodPack.sln.targets) uses the
following command from its solution directory in a NewAge shell.

~~~bash
NewAge_stage.sh MethodPack "$NewAge/DotNet/Libs/lib/Debug/net10.0" . --manifest-only
~~~

Use the updated staging helper before running this example. Older helpers
ignore the fourth argument and may change same-named binary links.
The manifest-only mode touches only the matching JSON link, even if the
source file was removed. Choose each supported framework explicitly.
The target belongs to the provider solution. Consumers do not import it.
For build environments that skip solution targets, run the staging command
in the provider build hook after the solution succeeds.

## Apply safely

Use `--dry-run` to preview the same plan. Equivalent declarations are kept,
including a simple HintPath to the same staged DLL. Assembly and package
identities are separate and case insensitive. Literal paths respect platform
case rules. Repeated equivalent requirements collapse. Conflicting versions
or different paths in a graph fail even with `-u`.

A matching ProjectReference stays in place. Identity uses a literal
AssemblyName or the project filename, including a directly referenced
project when readable. Conditional or multiple matches, nontrivial project
reference metadata, custom MyReferencePath, self-references and applying
to the source provider require manual review. `-u` or `--update` permits
a simple package version or assembly path change when other metadata agrees.
It never converts project references. No unused reference is removed.

The tool examines local XML. Imported properties, central package policies
and computed identities need your own review. Use a regular UTF-8 project.
Whitespace and comments are retained where possible, though XML serialization
can normalize quotes or spacing. A changed project is replaced from a sibling
temporary file after checking the original snapshot, with a timestamped
`.bak` alongside it. Unchanged projects and previews create no backup.
Apply exit codes are 0 for success, 2 for usage errors and 1 for other failures.
Review the diff, restore and build normally. There is no ongoing ownership
or automatic synchronization.

## Independent use and collection

Run the built `csproj_apply_manifest.dll` using `dotnet` with its adjacent
runtime files and CSProj.dll to work outside the wrapper environment.
Conventional references and packages can be entirely independent of NewAge.
For staged references supply NewAge at build time or pass an appropriate
MSBuild global MyReferencePath.

For a portable development copy, list JWCEssentials explicitly in the
collector's NewAgeRepo.lst so its managed command outputs are copied.
Use a fresh destination outside the workspace.

~~~bash
newage_collect.sh --clone --bash "$NewAge" "$package" Debug
~~~

`--clone` materializes staged links. `--bash` includes the command wrappers.
Keep managed outputs and the DotNet library surface. Enter the collected
context and verify `newage_csproj path` and `list --all` after relocation.
Default link-preserving copies can still depend on the original workspace.
Rebuild to repair absolute links after moving a live development workspace.
Collection does not infer binary closure from manifests. Verify native
assets, NuGet access, package licenses and runtime prerequisites separately.
