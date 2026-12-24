# Clearing an MSBuild Clog (`MS_BuildClog.md`)

When building .NET / C# projects across a multi-repository workspace—especially when switching between operating systems (Linux/Ubuntu and Windows) or updating shared package configurations (`Directory.Packages.props`)—MSBuild can get stuck on stale evaluation states, orphaned build artifacts, or locked background worker nodes.

Follow these steps from your **workspace root** (or an individual repository root) to completely clear the build cache and force a clean rebuild.

---

## Quick Reset (All-in-One)

If you want to wipe everything across all repositories in your workspace at once, run these commands in order from your workspace root directory:

### Linux / macOS (Bash)
```bash
dotnet build-server shutdown
find . -type d \( -name "bin" -o -name "obj" -o -name ".vs" \) -exec rm -rf {} +
dotnet nuget locals all --clear
dotnet restore --no-cache
dotnet build --no-incremental
```

### Windows (PowerShell)
```powershell
dotnet build-server shutdown
Get-ChildItem -Include bin,obj,.vs -Recurse -Directory -Force | Remove-Item -Recurse -Force
dotnet nuget locals all --clear
dotnet restore --no-cache
dotnet build --no-incremental
```

---

## Step-by-Step Breakdown

If you prefer to run steps individually or troubleshoot a specific stage, use the guide below.

### 1. Stop Background MSBuild & Compiler Servers
MSBuild, Razor, and the Roslyn compiler keep background worker processes alive between builds to improve speed. These nodes can hold onto stale file locks or outdated project graphs.

```bash
dotnet build-server shutdown
```

### 2. Delete Local Build Artifacts (`bin`, `obj`, and `.vs`)
Standard `dotnet clean` commands often leave behind orphaned `.props`/`.targets` cache files or cross-platform path artifacts. Deleting the directories directly guarantees a clean slate across every repo in the workspace.

* **Linux / macOS:**
  ```bash
  find . -type d \( -name "bin" -o -name "obj" -o -name ".vs" \) -exec rm -rf {} +
  ```
* **Windows (PowerShell):**
  ```powershell
  Get-ChildItem -Include bin,obj,.vs -Recurse -Directory -Force | Remove-Item -Recurse -Force
  ```

### 3. Clear Local NuGet Caches
If the clog is caused by corrupted packages, version mismatches, or changes to `Directory.Packages.props`, clear the global NuGet HTTP, temp, and package caches:

```bash
dotnet nuget locals all --clear
```

### 4. Force a Fresh Restore and Non-Incremental Build
Bypass incremental build checks and cached package graphs to rebuild all projects from scratch:

```bash
dotnet restore --no-cache
dotnet build --no-incremental
```
*(Note: If you are building a specific `.sln` file at the workspace root, pass it directly—e.g., `dotnet build YourWorkspace.sln --no-incremental`.)*
