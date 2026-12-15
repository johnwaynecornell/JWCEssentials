JWCEssentials
=============

> **Coordinated review · feature/csproj-native-requirements**
> Use this branch in JWCEssentials, CrystalCatalystLibrary and JWCCommandSpawn.
> Keep NewLib on main. Older readers reject `native` anywhere in a selected catalog.
> From an initialized Bash context with clean checkouts, sync the participating
> repositories and rebuild the managed tools before querying manifests.
>
> ```bash
> (
>   set -e
>   cd "$NewAge"
>   branch=feature/csproj-native-requirements
>   for repo in JWCEssentials CrystalCatalystLibrary JWCCommandSpawn; do
>     test -d "$repo" || continue
>     git -C "$repo" fetch origin "$branch"
>     git -C "$repo" switch "$branch" || git -C "$repo" switch -c "$branch" FETCH_HEAD
>     git -C "$repo" merge --ff-only FETCH_HEAD
>   done
>   newage_all_build_managed.sh Debug
> )
> ```
>
> This assumes current configuration and native builds. For new checkouts,
> register them, run `newage_all_configure.sh` and use
> `newage_all_build_coordinated.sh Debug` instead of the managed-only build.
> Build JWCEssentials first, then Crystal and JWCCommandSpawn in either order.
> Build NewLib after Crystal.

JWCEssentials is a foundational utility library intended to support platform-agnostic modular software design.

The repository contains both native C/C++ components and .NET bindings/utilities. It is designed to be usable as a public dependency while also serving as part of a larger private(for now!) architecture.

In the broader platform layout, higher-level projects may clone or consume JWCEssentials as a foundational module. The repository is therefore intentionally structured around portable build outputs, explicit staging, and reusable shell tooling.

## Find .NET libraries in NewAge

Try `newage_csproj natives MethodPack Mercury` to see staged native requirements.
After building an app, use `newage_csproj inspect bin/Debug/net10.0` and
`newage_csproj check --app bin/Debug/net10.0`. See the
[native inspection guide](docs/CSProj-Manifests.md#native-requirements-and-application-inspection).

After building the managed tools, run `newage_csproj list --all` to see
staged libraries or `newage_csproj list --source` to discover offerings
before building providers. Try `newage_csproj list --source --repo JWCEssentials`
and `newage_csproj show MethodPack --recursive`. Preview a combined application
with `newage_csproj apply MyApp.csproj MethodPack Mercury AnsiEffectSniffer --dry-run`.
The [CSProj manifest guide](docs/CSProj-Manifests.md) covers independent use,
authoring and portable collections.

MethodPack: FluentCommandLine and JWCFarm
----------------------------------------

Coming from the [FluentCommandLine link on JohnCornell.net](https://johncornell.net/)? Start at the [MethodPack guide](Project/MethodPack/README.md) for the framework, its typed composition example, real consumers, and the current build requirements. The framework documentation lives at [FluentCommandLine](Project/MethodPack/FluentCommandLine.md); [JWCFarm](Project/MethodPack/JWCFarm.md) provides streaming and metric projections that applications can pair with a fluent command surface. MethodPack is a collection of managed projects within JWCEssentials; NewAge is the optional broader workspace convention, though the checked-in MethodPack build currently relies on its staging layout.

Repository Layout & Architecture Map
------------------------------------

For an architectural guide, subsystem breakdown, and dependency flow, see the [Repository Map](RepositoryMap.md).

    JWCEssentials/
    ├── Bash/                 # Shared shell tooling used by builds and staging
    ├── C/                    # Isolated native subsystems (Mercury arbitrary-precision math)
    ├── docs/                 # Technical documentation and specifications
    ├── examples/             # Example configuration and data assets
    ├── include/              # Public C/C++ headers
    ├── lib/                  # Staged native library outputs
    ├── Project/
    │   ├── JWCEssentials.net # .NET project and solution files
    │   ├── Mercury.net/      # UltraNumber arbitrary-precision managed library and tests
    │   └── MethodPack/       # FluentCommandLine, JWCFarm, and tests
    ├── src/                  # Native C/C++ source
    ├── CMakeLists.txt        # Native C/C++ build entry point
    ├── Docket.md             # Development docket / work tracking
    └── RepositoryMap.md      # Repository architecture and navigation map


Design Goals
------------

JWCEssentials is intended to support:

*   Platform-agnostic native utilities
*   Modular reuse across repositories
*   Predictable build output locations
*   Native and managed interop scenarios
*   Reusable shell-based staging commands
*   Forward-compatible .NET targeting

The project is deliberately split between native C/C++ code, shared public headers, Bash tooling, and .NET project files.

Native Build
------------

The native component is built using CMake.

### Requirements

*   CMake 3.28 or newer
*   A C++17-capable compiler
*   Bash-compatible shell tooling
*   Platform support currently differentiated for Linux and Windows

### Bootstrapping a NewAge Workspace

Bringing your own repository? The [NewAge Guest Guide](docs/NewAge-GuestGuide.md) walks through workspace entry, incremental integration, testing, and collecting build outputs.

To share or revisit exact workspace Git revisions for a release, see [NewAge revision navigation](docs/NewAge-Seek.md).

The `newage_go.sh` script is the recommended way to bootstrap a new workspace or update an existing one. It handles cloning `JWCEssentials`, configuring the workspace, and optionally fetching and building other repositories.

To bootstrap a new workspace in `~/NewAge` with `JWCCommandSpawn`:
```bash
./Bash/newage_go.sh ~/NewAge JWCCommandSpawn --build
```

The script can also be copied outside the repository and run from there.

This will:
1. Create `~/NewAge` if it doesn't exist.
2. Clone `JWCEssentials` into `~/NewAge/JWCEssentials`.
3. Configure the workspace (installing tools to `~/NewAge/bin`).
4. Clone `JWCCommandSpawn` into `~/NewAge/JWCCommandSpawn`.
5. Run a coordinated build of the workspace.

### Agent and Session Support

For working with AI agents (like Junie), a condensed context prompt is available in `docs/NewAge_Prompt.md`. This can be used at the start of a new session to "set the stage" with workspace knowledge.

### Configure and Build for a NewAge Workspace (Manual)

JWCEssentials defines the foundational NewAge workspace layout. Running `configure.sh` creates the required workspace directories, exposes JWCEssentials headers through `$NewAge/include`, exposes Bash helper tools through `$NewAge/bin`, and registers the current checkout under the shared workspace.

```
export NewAge="$HOME/NewAge"
./configure.sh
```

On Windows Git Bash:

```
./configure.sh --newage "/c/src/NewAge"
```

From the repository root:

    cmake -S . -B cmake-build-debug
    cmake --build cmake-build-debug


The native build creates the `JWCEssentials` shared library and utility executables such as:

*   `feffect`
*   `rand_identifier`
*   `split_arg`
*   `test`

Build outputs may be staged using scripts from the `Bash/` directory.

### Run tests

From this repository’s root in a configured NewAge shell, build the configuration you want to test first. The test commands require Python 3.9 or later.

```bash
newage_build_coordinated.sh JWCEssentials Debug
./test-native Debug
./test-managed Debug
```

Add `--list` to either test command to see the registered suites. Managed tests use the binaries for the selected configuration. Add `--build` to build before running.

For workspace-wide dispatch, JSON reports, and test registration, see the [NewAge testing guide](docs/NewAge-Testing.md). Existing workspaces can follow the [upgrade notice](NOTICE.20261209.TestInfrastructure.md) to refresh installed tools.

Bash Tooling
------------

The `Bash/` directory contains reusable shell scripts used by the build and staging process.

Examples include:

*   `NewAge_stage.sh`
*   `shuttle_to.sh`
*   `verbose.sh`
*   `resolve_path.sh`
*   `create_symlink.sh`
*   `time_stamp.sh`

These scripts are part of the build assumptions for this repository and for repositories that consume it.

If a build command invokes one of these scripts directly, ensure that the script is available on the current working path or that the build environment calls it from the correct directory.

.NET Project
------------

The .NET project is located at:

    Project/JWCEssentials.net/JWCEssentials.net/


The project currently targets:

    <TargetFrameworks>net8.0;net10.0</TargetFrameworks>


This ensures that consumers build against the intended target framework rather than relying on implicit or default framework selection.

### .NET Requirements

*   .NET SDK supporting `net8.0`
*   .NET SDK supporting `net10.0` when building that target
*   Bash available to MSBuild post-build steps
*   The `NewAge` environment variable set when using the default staging layout

Environment Variables
---------------------

### `NewAge`, `NewAge_Config`, and `NewAge_Lane`

The integrated NewAge build expects `NewAge` to be set, and prefers that `NewAge_Config` and `NewAge_Lane` are managed through context wrappers. The standalone fluent grammar has no workspace concept.

*   **`NewAge`**: Root of the broader NewAge workspace.
*   **`NewAge_Config`**: Build configuration (e.g., `Debug`, `Release`).
*   **`NewAge_Lane`**: Native platform lane (e.g., `Linux/x86_64/gcc`).

### Context Wrappers

The preferred way to work within the workspace is to use a context wrapper script, which sets these variables and updates your `PATH` automatically.

**Workspace root:**
```bash
./in_this_context.sh Debug -- bash
```

**Global (from `$NewAge/bin`):**
```bash
newage_run_in_context.sh Release -- COMMAND
```


The .NET project uses this variable to construct `MyReferencePath`.

`MyReferencePath`
-----------------

The .NET project defines:

    <MyReferencePath>$(NewAge)\DotNet\Libs\lib\$(Configuration)\$(TargetFramework)</MyReferencePath>


This property is used as a conventional reference/staging path across related repositories.

The path varies by:

*   Build configuration, such as `Debug` or `Release`
*   Target framework, such as `net8.0` or `net10.0`

For example, a Debug build targeting `net8.0` may stage or reference assemblies from a path similar to:

    $NewAge/DotNet/Libs/lib/Debug/net8.0


Depending on platform and shell behavior, path separator handling may vary. Consumers should ensure their environment resolves the path correctly.

.NET Post-Build Staging
-----------------------

The .NET project includes a post-build target that calls a Bash staging script:

    <Target Name="PostBuild" AfterTargets="PostBuildEvent">
        <Exec Command="bash NewAge_stage.sh '$(MSBuildProjectName)' '$(MyReferencePath)' '$(OutputPath)/'" />
    </Target>


This stages the built project output using:

1.  The MSBuild project name
2.  The configured `MyReferencePath`
3.  The project output path

This means the .NET build assumes that:

*   `bash` is available
*   `NewAge_stage.sh` is resolvable from the build context
*   `NewAge` is defined if `MyReferencePath` is used unchanged

If building outside the larger NewAge workspace, you may need to adjust the script path or provide the expected environment variables.

Building the .NET Project
-------------------------

From the .NET solution directory:

    cd Project/JWCEssentials.net
    dotnet build


To build a specific framework:

    dotnet build -f net8.0


or:

    dotnet build -f net10.0


If the post-build step fails, verify:

*   Bash is installed
*   `NewAge_stage.sh` is available to the command
*   `NewAge` is set
*   The destination path exists or can be created
*   The current shell can resolve path separators correctly

Platform Notes
--------------

JWCEssentials is intended to support multiple platforms. Native build logic currently branches on the CMake system name:

*   Linux
*   Windows

Platform-specific native implementations are organized under directories such as:

    src/Platform_Linux/
    src/Platform_Windows/


This separation allows shared public APIs while keeping system-specific implementation details isolated.

Public Consumption
------------------

As a public repository, JWCEssentials should be cloneable and buildable independently, but some advanced staging behavior assumes the larger workspace layout.

### Standalone Use

1.  Clone the repository and see the [MethodPack build notes](Project/MethodPack/README.md) if you want FluentCommandLine or JWCFarm.
2.  The native component uses CMake; the checked-in .NET projects use Bash post-build staging and workspace reference paths.
3.  For a supported first integrated build, use [`newage_go.sh`](Bash/newage_go.sh). A standalone managed build needs its references and staging arranged explicitly.

### Use Inside a Larger Workspace

1.  Set the `NewAge` environment variable.
2.  Ensure Bash scripts are available.
3.  Build native outputs.
4.  Build .NET outputs.
5.  Allow post-build staging to place artifacts in the shared library layout.

Development Tracking
--------------------

See `Docket.md` for current implementation status and planned work.

Current areas of work include:

*   `JWCEssentials`
*   `JWCEssentials.net`
*   Error system improvements
*   Tooling utilities

Maintainer Notes
----------------

JWCEssentials is intended to remain a small, foundational, platform-conscious module. Changes should preserve:

*   Clear native/managed separation
*   Explicit platform-specific implementation boundaries
*   Stable public headers
*   Predictable output staging
*   Compatibility with consuming repositories

License
-------

MIT License

Copyright (c) 2026 John W Cornell

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.