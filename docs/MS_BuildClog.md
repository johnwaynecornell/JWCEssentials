# Clearing an MSBuild Clog (`MS_BuildClog.md`)

When building .NET / C# projects across the multi-repository NewAge workspace—especially when switching between operating systems (Linux/Ubuntu and Windows) or updating shared package configurations (`Directory.Packages.props`)—MSBuild can get stuck on stale evaluation states, orphaned build artifacts, or locked background worker nodes.

Follow these steps to completely clear the build cache and force a clean rebuild across all workspace repositories.

> **IMPORTANT SAFETY WARNING:**
> **NEVER delete `$NewAge/bin` (Linux/macOS) or `$env:NewAge\bin` (Windows).**
> Always scope cleanup commands strictly to the repositories listed in `NewAgeRepo.lst` rather than running recursive deletions from the workspace root.

---

## Quick Reset (All-in-One)

Ensure your `NewAge` environment variable is set, then run these commands in order:

### Linux / macOS (Bash)
```bash
dotnet build-server shutdown
grep -v '^[[:space:]]*$' "$NewAge/NewAgeRepo.lst" | xargs -I{} find "$NewAge/{}" -type d \( -name "bin" -o -name "obj" -o -name ".vs" \) -exec rm -rf {} +
dotnet nuget locals all --clear
dotnet restore --no-cache
dotnet build --no-incremental
```

### Windows (PowerShell)
```powershell
dotnet build-server shutdown
Get-Content "$env:NewAge\NewAgeRepo.lst" | Where-Object { $_ -match '\S' } | ForEach-Object {
    Get-ChildItem -Path (Join-Path $env:NewAge $_.Trim()) -Include bin,obj,.vs -Recurse -Directory -Force | Remove-Item -Recurse -Force
}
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
**NEVER delete `$NewAge/bin` (`$env:NewAge\bin`).**

Standard `dotnet clean` commands often leave behind orphaned `.props`/`.targets` cache files or cross-platform path artifacts. Scoping the search strictly to the repositories listed in `NewAgeRepo.lst` (and skipping blank lines) guarantees a clean slate across every repo without touching the root `$NewAge/bin` directory.

* **Linux / macOS (Bash):**
  ```bash
  grep -v '^[[:space:]]*$' "$NewAge/NewAgeRepo.lst" | xargs -I{} find "$NewAge/{}" -type d \( -name "bin" -o -name "obj" -o -name ".vs" \) -exec rm -rf {} +
  ```
* **Windows (PowerShell):**
  ```powershell
  Get-Content "$env:NewAge\NewAgeRepo.lst" | Where-Object { $_ -match '\S' } | ForEach-Object {
      Get-ChildItem -Path (Join-Path $env:NewAge $_.Trim()) -Include bin,obj,.vs -Recurse -Directory -Force | Remove-Item -Recurse -Force
  }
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
*(Note: If you are building a specific `.sln` file, pass it directly—e.g., `dotnet build YourWorkspace.sln --no-incremental`.)*
