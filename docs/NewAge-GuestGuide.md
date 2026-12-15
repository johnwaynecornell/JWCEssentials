# NewAge Guest Guide

NewAge gives your repositories a shared place to find build dependencies, run tests, and stage outputs. You can keep your repository name, directory structure, branches, remotes, and usual build commands. Start with a plain checkout and adopt shared facilities as they become useful.

| What you want | What to add |
| --- | --- |
| Develop beside other repositories or use staged libraries | A checkout and the appropriate workspace context |
| Join synchronization | A workspace inventory entry and a Git branch with an upstream |
| Join dependency ordering | An inventory entry or dependency declaration that refers to your checkout |
| Join configuration or building | A root `configure.sh`, one or both build hooks, or a coordinated hook |
| Join testing | Native or managed test registration |
| Supply artifacts | Stage native outputs or managed libraries, or keep managed application outputs in project `bin` directories |

These choices are independent. A guest can use staged libraries without registering. A participating repository may register only for synchronization or testing. An integrated repository may use all of the above.

## Enter a workspace

Use Bash and Git. Collection uses GNU-style `cp`, `find`, and `realpath`. Use a CMake-compatible compiler and CMake/CTest 3.25 or later for the native examples, the SDK your project targets for managed builds, and Python 3.9 or later for NewAge test dispatch. On Windows, start Git Bash with your compiler environment available, for example from a Visual Studio Developer Command Prompt. See the [environment guide](NewAgeEnvironment.md) for platform setup.

In a new workspace:

```bash
workspace="$HOME/Hospitality.NewAge"
mkdir -p "$workspace"
git clone https://github.com/johnwaynecornell/JWCEssentials.git "$workspace/JWCEssentials"
bash "$workspace/JWCEssentials/configure.sh" --newage "$workspace"
bash "$workspace/in_this_context.sh" Debug -- bash
```

If JWCEssentials is already configured, the last line is enough. The wrapper enters the workspace and sets `NewAge`, `NewAge_Config`, `NewAge_Lane`, and runtime search paths for the child shell. Run `exit` to return to your previous shell. For a single command, see [context commands](Bash%20commands.md#context-management).

## Bring your checkout

You can clone or move your own Git checkout into the workspace. Use your usual Git URL and credential helper or SSH configuration for private repositories. Keep credentials out of inventory records and repository URLs. An existing checkout can also be exposed at a workspace-relative path through a directory link or, on Windows, a junction. JWCEssentials' own `configure.sh --register-repo-root` provides an explicit entry point for an externally located **JWCEssentials** checkout. Other repository configure scripts may have their own placement rules.

This example creates a feature branch that explicitly tracks the remote main branch. Substitute the remote and branch you want to track:

```bash
git -C "$NewAge/My Project" switch -c my-feature
git -C "$NewAge/My Project" branch --set-upstream-to=origin/main
```

To opt into workspace operations, edit `"$NewAge/NewAgeRepo.lst"` and add a line such as `My Project`. Register each effective checkout once. Nested relative paths are allowed. A record can include acquisition metadata as `My Project|URL|branch`. Use a plain path for a local repository without a clone URL. Acquisition of a missing bare name defaults to the NewAge maintainer's GitHub namespace.

Use `newage_get.sh 'My Project' "$repo_url" main` when you want NewAge to clone and register a new checkout. Supply a branch that exists at the remote. For an existing checkout, use inventory editing for registration and `newage_refresh.sh` for synchronization. Direct `newage_get.sh` on an existing checkout explicitly fetches and switches to its requested branch.

## Declare dependencies when order matters

Create `Dev/NewAgeDeps.lst` under the consuming checkout. Each line uses the same record format as the workspace inventory. For example:

```text
JWCEssentials
Guest Native
GuestManaged
```

`newage_dep_sort.sh` shows the effective dependency-first inventory. A declared dependency is included through its consumer even when it has no top-level inventory entry. Remove references from dependents when you want a repository to leave coordinated operations. Presence alone has no effect on coordinated commands. The separate legacy `newage_create_gits_lst.sh` scans directories for use with `all_git.sh` and has a broader scope.

With the inventory inspected, `newage_get_deps.sh` acquires missing checkouts in the current dependency graph. Existing checkouts keep their branches and upstreams. If acquisition exposes new dependency files, rerun the command and inspect the sorted inventory again. `newage_all_configure.sh` runs existing root configure scripts with `--newage "$NewAge"`. Repositories without a configure script are skipped. A dependency declaration orders workspace operations. Your CMake or MSBuild project still declares what it links or references.

## Build an existing native project

Keep building and testing CMake projects in their normal way:

```bash
cmake -S . -B build/standalone -DCMAKE_BUILD_TYPE=Debug
cmake --build build/standalone --config Debug
ctest --test-dir build/standalone -C Debug --output-on-failure
```

To opt into workspace builds, create executable `Dev/build_native.sh` in your repository. The following hook preserves incremental CMake builds and honors workspace rebuild flags:

```bash
#!/usr/bin/env bash
set -euo pipefail
. "$NewAge/JWCEssentials/Dev/NewAge.dev.sh"
for arg in "$@"; do
    case "$arg" in
        --fresh) NEWAGE_BUILD_FRESH=1 ;;
        --clean) NEWAGE_BUILD_CLEAN=1 ;;
    esac
done
newage_native_build_directory .
```

Use `chmod +x Dev/build_native.sh`, commit it, and run `newage_build_native.sh 'My Project' Debug` from the context shell. The helper uses `build/<Config>/<OS>/<Arch>/<Toolchain>` under the CMake root. It refreshes CMake generation and reuses unchanged build outputs. For native dependencies, take the include root from `$ENV{NewAge}/include` and use the exact staged library directory in `find_library(... PATHS ... NO_DEFAULT_PATH)` or an imported target. Check discovery explicitly and fail configuration with a message that names the missing lane. Keep this behavior conditional if you support a separate standalone dependency path.

To publish native outputs, install or copy the intended files into `$NewAge/bin/$NewAge_Config/$NewAge_Lane` and `$NewAge/lib/$NewAge_Config/$NewAge_Lane`. The shared [CMake helpers](../include/JWCEssentials/JWCEssentials.cmake) can calculate both paths. Stage executables and Windows runtime DLLs where the application can load them. Include import libraries or headers when shipping a development package. Keep helper executables with whatever relative layout the caller expects. The context shell exposes the selected native libraries via `LD_LIBRARY_PATH` on Linux or `PATH` on Windows.

## Build an existing .NET project

Keep the usual `dotnet build path/to/project.csproj -c Debug` and `dotnet test` workflow. To opt into coordinated builds, copy the native hook above to `Dev/build_managed.sh`, keep its flag handling, and use `newage_managed_build_directory .` for a root project or pass your project directory. Run `newage_build_managed.sh 'My Project' Debug` or `newage_all_build_coordinated.sh Debug`. The latter walks dependencies and uses each repository's coordinated hook or its available native and managed hooks, native first.

Try `newage_csproj list --source` before building providers. After building,
run `newage_csproj path` and `newage_csproj list --all` to see the actual
staging directories and every DLL. Inspect and preview an offering before
applying it.

```bash
newage_csproj show CrystalOpenGL --recursive
newage_csproj apply GuestManaged.csproj CrystalOpenGL --dry-run
newage_csproj apply GuestManaged.csproj CrystalOpenGL
```

Run `newage_csproj natives CrystalOpenGL --source` before building.
After building your app, try `newage_csproj inspect bin/Debug/net10.0 --recursive`
and `newage_csproj check --app bin/Debug/net10.0`. The first reads the output.
The second verifies declared requirements in the active native lane.
No app manifest is needed. When preparing a distribution, [compare the output,
declarations and staged files](CSProj-Manifests.md#plan-a-package-from-a-build-directory).

Library authors can [declare native files](CSProj-Manifests.md#authoring-native-declarations)
and associate their own assembly by matching its simple name in the companion
filename and a direct reference.

To offer your own staged GuestManaged library, put
`{"name":"GuestManaged","myReferences":["GuestManaged"]}` in
`GuestManaged.cs_proj.json` beside the project. Include any other required
consumer references. Follow the [staging example](CSProj-Manifests.md#publish-an-offering)
and rebuild. No separate catalog registration is needed.

Reference staged assemblies by configuration and target framework. For example, inside a project targeting the framework used to build `GuestManaged.dll`:

```xml
<ItemGroup Condition="'$(NewAge_Lane)' != ''">
  <Reference Include="GuestManaged">
    <HintPath>$(NewAge)/DotNet/Libs/lib/$(Configuration)/$(TargetFramework)/GuestManaged.dll</HintPath>
  </Reference>
</ItemGroup>
```

Supply your usual package or project reference when building without that workspace context. For libraries that opt into shared staging, see the [managed staging examples](../README.md#net-post-build-staging). An application consumer can use dependencies and keep its normal output layout. A hybrid application can use the same managed reference and load its native library in the selected lane without embedding the development workspace in its source.

## Register and run tests

Keep CTest and .NET tests usable independently. For a root CMake project that calls `include(CTest)` and registers tests, put a line containing `.` in `Dev/native-test-roots.lst`. Build with the native hook before dispatch. For a managed project, commit `managed-tests.json` as described in the [testing guide](NewAge-Testing.md). Executable smoke tests can set `"runner": "dotnet-run"` and return a failure exit code.

```bash
newage_test.sh native 'My Project' Debug --list
newage_test_invoke.sh managed 'My Project' Debug
newage_test_invoke.sh coordinated all Debug
```

Managed dispatch runs existing build outputs by default. Rebuild after changing source, or pass `--build` to allow managed test builds. Direct test invocation can target an unregistered checkout. Publish or consume artifacts independently of test registration.

## Collect a package root

Build and stage the files first. A native project participates through its staged workspace lane. A managed application participates through an inventory entry and a `.csproj` beside a conventional project `bin` directory. For custom output paths or `dotnet publish -o` destinations, assemble those outputs explicitly. The collector also copies shared include and managed staging surfaces by default.

```bash
package="$(mktemp -d)/My Package.NewAge"
newage_collect.sh --clone --native-lane Linux/x86_64/gcc "$NewAge" "$package" Debug
```

Use a fresh destination outside the source workspace. `--clone` dereferences symlinks on the copied surfaces, including managed project outputs. The default preserves links. Check the collected tree for remaining workspace references and verify the result after relocation. `--bash` includes eligible workspace commands and forwarders. A [forwarder](../Bash/NewAge_forward.sh) can use a NewAge-relative DLL path. Application assets, external dependencies and runtime prerequisites still need to be accounted for by the application.

| Surface | Selection and layout |
| --- | --- |
| Native `bin` and `lib` | Named configurations, Debug by default. Each configuration copies its available platform/architecture/toolchain directories unless `--native-lane` specifies one exact lane. |
| Managed project `bin` | Whole project `bin` directories for registered repositories, at repository-relative paths. Outputs can include multiple configurations, target frameworks, runtime IDs and host-specific launchers. |
| Staged managed libraries | Whole `DotNet/Libs/lib` surface. This path is keyed by configuration and target framework, so separate platform-specific variants that would occupy the same path. |
| Headers and scripts | Workspace include surface by default. `--repo-includes` adds repository include trees and `--bash` adds eligible top-level bin files. |

The collector preserves lanes and required companion files that are already in those lanes. Exact native selection checks for a staged file in each requested lane before copying. General collection reports missing surfaces or checkouts, and cannot infer an application's required filenames or dependency closure. Validate required files, versions, dependency licenses and notices before distribution. Collection into an existing tree can retain older files and replace managed `bin` trees. Use the [collection command reference](Bash%20commands.md#newage_collectsh) for surface exclusions.

## Collect binaries from another platform

Build from a normal clone on the machine for the target platform, with the target toolchain and its NewAge context. Use [workspace revision navigation](NewAge-Seek.md#reproduce-slidescramble-on-another-platform) to pin the same source commits on each release build host. For example, on a Windows build host with the right compiler:

```bash
newage_all_build_coordinated.sh Release
newage_collect.sh --clone --native-lane Windows/AMD64/msvc \
    "$NewAge" "$HOME/MyApp-Windows.NewAge" Release
```

You can collect a foreign native lane on another host after transferring its staged `bin/<Config>/<OS>/<Arch>/<Toolchain>` and `lib/<Config>/<OS>/<Arch>/<Toolchain>` directories into an artifact source workspace under the exact same relative paths. Preserve executable metadata on transfer. Bring any platform-specific managed outputs, helpers and runtime assets from the same build separately if paths would collide. The source workspace still needs its inventory and the JWCEssentials wrapper template. You can transfer an already collected package as-is when no further collection is needed. Collection copies existing files and cannot build or validate a foreign binary. Test Windows packages on Windows and Linux packages on a compatible Linux target.

## Verify and relocate

Run `bash in_this_context.sh status` from the package root to see which native lanes contain files. Move the package to another directory, start a clean target shell with the required runtime installed, and invoke the packaged commands using its context wrapper. For a Linux package with a staged executable named `guest-probe` and the example hybrid application:

```bash
bash "$package/in_this_context.sh" Debug/Linux/x86_64/gcc -- guest-probe
bash "$package/in_this_context.sh" Debug/Linux/x86_64/gcc -- \
    dotnet GuestHybrid/bin/Debug/net10.0/GuestHybrid.dll
```

Try this where the original workspace is unavailable. Confirm executable permissions and native loader resolution. Inspect framework and runtime requirements, explicit application configuration, resources, helper locations, and redistribution terms. A collected root is a dependency and runtime layout. For an installer or an application-specific distribution, choose the application entry point, the publish output, runtime and assets, and include their applicable notices.

## Synchronize or leave

```bash
newage_refresh.sh --dry-run
newage_refresh.sh
newage_panic.sh --dry-run
```

Refresh preflights and fast-forwards tracked upstreams where possible. It preserves ahead commits, checks conflicting working-tree changes, and asks for confirmation on non-main branches before fetching. Panic follows the same synchronization with configuration and a coordinated build. Resolve divergent history and missing upstreams in Git. See [synchronization behavior](NewAge-Testing.md#coordinated-workspace-recovery).

To unregister, remove the repository's line from `NewAgeRepo.lst` and remove any dependency declarations that should no longer refer to it. Verify the effective inventory with `newage_dep_sort.sh`. Git and local files stay in place. If you created an external workspace link, remove the link entry only after confirming its target and checking which staged files depend on it. Remove any obsolete staging entries you own separately, or use a clean workspace for the next build and collection.

## Troubleshooting

| Symptom | Check |
| --- | --- |
| `NewAge` unset or a workspace command missing | Enter through `in_this_context.sh`. Re-run JWCEssentials configuration after upgrading the workspace scripts. |
| Checkout missing or unexpectedly included | Inspect `NewAgeRepo.lst` and `newage_dep_sort.sh` for transitive dependencies. Keep registration paths workspace-relative and quote paths in Bash commands. |
| Coordinated build skips a repository | Check whether it has a hook for that mode. Build it using its own tools when it only participates in synchronization, testing, or dependency consumption. |
| Native test inventory stale or executable unavailable | Build the registered CMake root through the native hook in the selected configuration and lane. |
| Managed tests unavailable | Build the configured project and framework first. Check the project registration and installed SDK. |
| Exact lane missing or binary load fails | Open the desired lane context, inspect its staged files, and confirm the architecture and toolchain match. Check runtime prerequisites and companion binaries on the target host. |
| Package contains outdated files | Collect from the intended build workspace into a fresh root. Select a native lane explicitly and inspect the managed outputs for extra configuration and runtime variants. |
