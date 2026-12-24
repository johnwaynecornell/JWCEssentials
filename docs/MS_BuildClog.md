# Clearing an MSBuild Clog

When managed builds get stuck on stale evaluation state, orphaned intermediate
files, or background worker locks, use the NewAge build front doors first.
This is especially useful after changing package references or switching between
Windows and Linux.

> **Protect the workspace.** Never recursively remove directories named `bin`,
> `obj`, or `.vs` from `$NewAge` or entire repositories. In particular,
> `$NewAge/bin` (`$env:NewAge\bin` in PowerShell) contains installed workspace
> tools and application launchers, and staged libraries must remain available to
> dependent builds. A directory name alone does not establish that it is a
> disposable MSBuild output.

## Recommended recovery

Close or stop active IDE builds and enter the configured NewAge workspace as
usual. Run these commands in Bash (including Git Bash on Windows):

```bash
dotnet build-server shutdown
newage_all_build_managed.sh Debug --clean --fresh
```

Use `Release` for a Release-only rebuild or `Both` to rebuild both configurations.
The existing NewAge tools read the workspace inventory, sort repositories
dependency-first and invoke their managed build hooks and enabled futures.
`--clean` requests `dotnet clean` for the selected configuration;
`--fresh` requests a non-incremental build. The normal build performs restore
as needed and stages its managed artifacts through the usual NewAge mechanisms.
No recursive directory deletion is involved.

If only one repository is affected and its dependencies are already current,
use its repository-level build instead, for example:

```bash
newage_build_managed.sh NewLib Debug --clean --fresh
```

Use the workspace-wide command if dependencies may also have changed.

## If the clog persists

### 1. Identify the actual managed build targets

Inspect the affected repository's `Dev/build_managed.sh`. The
`newage_managed_build_directory` calls identify its normal build directories.
These may contain a solution or a standalone project; not every repository
needs to have a solution.

For example, the following is a **read-only inventory** of solutions and
C# projects in JWCEssentials. Substitute the actual affected repository.

```bash
find "$NewAge/JWCEssentials" \
    -type d \( -name .git -o -name bin -o -name obj -o -name .vs \) -prune -o \
    -type f \( -name '*.sln' -o -name '*.slnx' -o -name '*.csproj' \) -print
```

Solutions can refer to projects in other directories. The usual MSBuild
`bin` and `obj` directories are next to the **project file**, not necessarily
next to the solution. Custom output and intermediate paths may also be
configured. Solution discovery is useful for locating build targets, not as
a license to recursively delete every directory beneath them.

### 2. Remove only confirmed stale project artifacts, if necessary

`dotnet clean` may not remove orphaned files from an older build configuration
or project structure. If such files actually prevent a rebuild:

1. Identify the specific affected project and its output/intermediate paths.
2. Inspect those paths in the filesystem. Confirm that they contain disposable
   generated output, are inside the intended repository, are not links or
   junctions to other locations, and contain no source, tracked or user files
   or staged NewAge artifacts.
3. With the build stopped, remove only the confirmed stale generated artifacts.
   Do not use a recursive search-and-delete command. Leave `.vs` alone unless
   you have diagnosed a Visual Studio cache problem and accept losing its
   local IDE state.
4. Run the appropriate NewAge managed build again.

### 3. Clear NuGet caches only if package recovery requires it

Package corruption or stale NuGet cache entries are a separate possibility.
If you have reason to suspect them, use:

```bash
dotnet nuget locals all --clear
```

This clears the current user's NuGet caches, including packages shared with
other workspaces. It is not normally necessary; the next restore may require
network access and take longer. Afterward, repeat the recommended NewAge
build. Do not issue an untargeted `dotnet restore` or `dotnet build` from the
workspace root: NewAge is not a single solution.

For an individual standalone solution or project, the ordinary `dotnet clean`
and `dotnet build --no-incremental` commands also work from its build directory
or with an explicit solution/project path. Use the normal NewAge build hooks
for coordinated repositories so dependencies and staging are handled correctly.
