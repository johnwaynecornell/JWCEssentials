# Bash Commands

> NewAge Bash commands provide the orchestration layer for workspace management, repository acquisition, and cross-repo builds.

## Overview

The NewAge substrate uses a set of standardized Bash scripts to maintain a coherent workspace across multiple repositories. These scripts are typically installed to `$NewAge/bin` during the `JWCEssentials` configuration.

## Core Workspace Commands

### newage_go.sh

See the [MethodPack first-use guide](../Project/MethodPack/README.md) for how this setup relates to FluentCommandLine and JWCFarm.

The primary entry point for bootstrapping or updating a NewAge workspace.
It can run before `NewAge` is set. Re-running it configures the target workspace again; an existing JWCEssentials checkout is left in place.


```bash
newage_go.sh <target-dir> [RepoName...] [--build [build args...]]
```

*   **Behavior**: Creates the target directory, clones `JWCEssentials`, runs `configure.sh`, and then acquires any specified repositories and their dependencies.
*   **Existing workspace**: It skips cloning an existing JWCEssentials checkout, configures the workspace, then fetches/updates requested repositories through `newage_get.sh`. Update JWCEssentials itself separately if you need its latest changes.
*   **Build Integration**: The `--build` flag triggers a coordinated build of the entire workspace after acquisition.

## Agent and Session Support

### NewAge Agent Prompt

For working with AI agents (like Junie), a condensed context prompt is available in `docs/NewAge_Prompt.md`. This can be used at the start of a new session to "set the stage" with workspace knowledge.

### newage_get.sh

Acquires or updates a repository within the `$NewAge` workspace.

```bash
newage_get.sh RepoName GitUrl [Branch]
newage_get.sh 'RepoName|GitUrl[|Branch]'
```

*   **Behavior**: Clones the repository if it doesn't exist, or fetches and pulls if it does.
*   **Default Branch**: `main`.

### newage_dep_sort.sh

Produces a topological sort of repositories based on their dependencies.

```bash
newage_dep_sort.sh [REPO_LIST_FILE]
```

*   **Input**: Defaults to `$NewAge/NewAgeRepo.lst`.
*   **Logic**: Reads `Dev/NewAgeDeps.lst` from each repository to determine order.

### newage_get_deps.sh

Automatically acquires all dependencies for the current workspace.

```bash
newage_get_deps.sh [REPO_LIST_FILE]
```

*   **Logic**: Uses `newage_dep_sort.sh` to find dependencies and `newage_get.sh` to acquire missing checkouts. Existing Git checkouts keep their local branch and upstream. Use `newage_refresh.sh` to synchronize.

### newage_repo_list.sh

Lists all repository relative paths (names) in the workspace in dependency order.

```bash
newage_repo_list.sh [REPO_LIST_FILE]
```

*   **Usage**: Can be used to filter `newage_dep_sort.sh` output or run independently.
  *   **Example**: `newage_repo_list.sh | xargs -I{} in_dir.sh "$NewAge/{}" git pull`

## Orchestration Commands

### newage_all_configure.sh

Runs the `configure.sh` script for every repository in the workspace in dependency order.

```bash
newage_all_configure.sh [REPO_LIST_FILE]
```

### newage_all_build_native.sh

Executes native builds for all repositories in the workspace.

```bash
newage_all_build_native.sh [BuildArgs...]
```

*   **BuildArgs**: Typically `Debug`, `Release`, or `Both`.
*   **Logic**: Calls `Bash/newage_build_native.sh` front-door in each repo.

### newage_all_build_managed.sh

Executes managed builds for all repositories in the workspace.

```bash
newage_all_build_managed.sh [BuildArgs...]
```

### newage_all_build_coordinated.sh

Executes coordinated (both native and managed) builds for all repositories in the workspace.

```bash
newage_all_build_coordinated.sh [BuildArgs...]
```

## Collection and Staging

### newage_collect.sh

Copies available staged and managed outputs into a NewAge-shaped package root. See the [Guest Guide](NewAge-GuestGuide.md#collect-a-package-root) for relocation and redistribution checks.

```bash
newage_collect.sh [Options] SOURCE_NEWAGE PACKAGE_ROOT [Config...]
```

*   **Behavior**: Creates a NewAge-shaped directory structure and populates it with headers, bins, and libs.
*   **Options**:
    *   `--clone`: Dereference symlinks on copied surfaces, including managed project outputs.
    *   `--native-lane OS/ARCH/TOOLCHAIN`: Copy one exact native lane for each requested configuration. A missing or empty selected lane fails before copying.
    *   `--repo-includes`: Also collect the `include` directory from each repository.
    *   `--bash`, `--script`, `-bash`, `-script`: Populate the package `bin` directory with scripts from `$SOURCE_NEWAGE/bin` excluding `newage_` and `dev_` scripts. The compiled `newage_csproj` command wrappers are included.
    *   `--no-include`, `--no-native`, `--no-managed`, `--no-dotnet-libs`: Skip specific collection surfaces.

`Config` selects the native directories. Managed project `bin` directories and the staged managed library surface are copied whole. Specify a fresh destination outside the source workspace for a release.

### NewAge_stage.sh

A project-level helper typically called during post-build steps to stage managed artifacts into the workspace.

For a matching project it also links the project-named `.cs_proj.json`
from the project directory. Removing the companion and rebuilding clears
the staged link.

For an aggregate, use `NewAge_stage.sh NAME REFERENCE_DIR SOURCE_DIR --manifest-only`.
Only NAME.cs_proj.json is staged or cleared. See the [solution example](CSProj-Manifests.md#stage-a-bundle).

### newage_csproj and csproj_apply_manifest

The managed build forwards these compiled commands into bin. Run
`newage_csproj path`, `newage_csproj list --all` or
`newage_csproj list --source` to start. Use
`csproj_apply_manifest App.csproj Widget.cs_proj.json --dry-run` for a local
file. See the [CSProj manifest guide](CSProj-Manifests.md) for switches,
conflict handling and collection.

Use `newage_csproj list --native` to find offerings with native requirements.
Run `newage_csproj natives` to list declared files or `newage_csproj check --all`
to verify their availability in staging.

To [plan a package](CSProj-Manifests.md#plan-a-package-from-a-build-directory),
compare the output directory, declared native names and available staged files.

```bash
app=./bin/Debug/net10.0
newage_csproj inspect "$app" --bare
newage_csproj natives --app "$app" --bare
newage_csproj check --app "$app" --bare
```

Use `natives --app "$app" --all-platforms --bare` for both platforms.
For optional files and missing dependencies see
[JSON reports and exit codes](CSProj-Manifests.md#scripted-reports).

## Context Management

### newage_run_in_context.sh

Executes a command within a specific NewAge lane environment.

```bash
newage_run_in_context.sh [--newage PATH] [CONFIG] [TOOLCHAIN] -- COMMAND [ARG...]
```

*   **Logic**: Sources development helpers and uses `set_lane_environment` to configure the native lane. This sets the `NewAge_Config` and `NewAge_Lane` environment variables and updates `PATH`, `LD_LIBRARY_PATH`, `CC`, and `CXX` before execution.
*   **Availability**: Installed to `$NewAge/bin` and typically available on the shell `PATH`.

### in_this_context.sh

A workspace-root convenience script that allows executing commands within a specific lane environment.

```bash
./in_this_context.sh [CONFIG] [TOOLCHAIN] -- COMMAND [ARG...]
```

*   **Logic**: A self-contained version of the context wrapper installed to the root of the `$NewAge` workspace. It is functionally similar to `newage_run_in_context.sh` but designed to be independent of the `JWCEssentials` repository structure.

## Repository Front Doors

Each repository is expected to provide its own front-door scripts in its `Bash/` directory:

*   `newage_build_native.sh`
*   `newage_build_managed.sh`
*   `newage_build_coordinated.sh`

These scripts handle repository-specific build logic while respecting the global `$NewAge` environment.

### Internal Delegation (The "Official Source")

The front-door scripts are designed to delegate to the "official source" for build logic within each repository, typically located in `Dev/`:

*   `Dev/build_native.sh`
*   `Dev/build_managed.sh`
*   `Dev/build_coordinated.sh`

This pattern ensures that build logic is maintained in a single place (the `Dev/` scripts) while the `Bash/` front-doors provide the standardized interface for the NewAge orchestration layer.
