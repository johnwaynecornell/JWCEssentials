# NewAge testing

Enter the workspace with the usual NewAge context and run tests from the repository root. The test commands require Python 3.9 or later. On Windows 10, you can install Python from the Microsoft Store and then check `python --version` in Git Bash. On Ubuntu, check `python3 --version`. The runner uses the Python standard library. Native testing also requires CTest 3.25 or later, and managed execution requires the repository's .NET SDK. Follow the workspace [configuration and build instructions](NewAge_Prompt.md).

```bash
./test-native Debug --list --json
./test-native Debug --select native:C/Mercury:mercury_test_shift
./test-managed Release --list
./test-managed Debug --select managed:UltraNumber.Tests --json
```

The repository commands use the installed workspace runner. Run `newage_all_configure.sh` after updating JWCEssentials to refresh the copy in `$NewAge/bin`. From any directory in the workspace context, use `newage_test.sh native JWCEssentials --list` or `newage_test.sh managed NewLib --list`.

## Workspace test dispatch

```bash
newage_test_invoke.sh coordinated all Debug
newage_test_invoke.sh managed NewLib Release --list
newage_test_invoke.sh native all --list --json
```

`all` uses the dependency order of the workspace inventory. Coordinated mode runs the registered native and managed suites for each repository in that order. It skips missing registrations in workspace-wide and coordinated runs, reports missing repositories as errors, and continues after a failing runner so you can see the other results. The command exits nonzero when a runner fails or no runners are registered. Use a single repository and runner with `--select`.

Dispatcher JSON contains a versioned `runs` array. Each run has a repository, runner, exit code, and the original runner's JSON report. Dispatch progress goes to stderr. Human-readable managed runs stream the test runner’s stdout and stderr as it runs. With `--json`, those streams are captured in the execution report.

Both commands use the active NewAge configuration and platform lane by default. The wrappers set the NewAge runtime search paths. Use the configuration argument to keep managed and native dependencies in the same lane.

## Native registration

Include `CTest` in each standalone CMake root and declare executable targets in their usual directories.

```cmake
register_native_test(
    NAME test_dynamic_library
    TARGET test_dynamic_library
    ARGS "$<TARGET_FILE:dynamic_library_fixture>"
    LABELS unit dynamic-library
    TIMEOUT 30
)
```

Use `WORKING_DIRECTORY`, `ENVIRONMENT`, `SKIP_RETURN_CODE`, `SKIP_REGULAR_EXPRESSION`, and `PLATFORMS` for CTest settings and platform filtering. `REQUIRES_ENVIRONMENT` declares variables that must be present for the NewAge runner. Use `INTERACTIVE` for tests requiring deliberate selection, and `SERIAL` or `RESOURCE_LOCK` for shared resources within a CTest invocation. Keep assertions enabled in Release wherever a test uses them.

List independent CMake roots in `Dev/native-test-roots.lst`. CTest's generated files in each lane's build directory are the inventory. The NewAge native build helper removes its success marker before configuring and recreates it after CMake completes generation. The catalog checks tracked CMake input timestamps and queries CTest afresh. If the marker is stale, regenerate through the NewAge build command. An executable can still be unavailable after a successful generation.

CrystalCatalyst desktop tests require an isolated desktop. Enable `CRYSTAL_DESKTOP_TESTS` in the root lane's CMake cache and regenerate. On Linux, set `CRYSTAL_CLIPBOARD_TEST_BACKEND` to `x11`, `wayland`, or `wayland-native` to register a clipboard integration group. X11 clipboard coverage needs a reachable display without its own clipboard manager. Wayland coverage also needs XWayland for the hidden window fixtures. The fallback Wayland group uses `wl-copy`, `wl-paste`, and `timeout`. The native group requires compositor data-control support. Use `--include-interactive` in a single invocation for desktop tests. Use `ctest -LE interactive` for unattended direct CTest runs when desktop tests are registered.

## Managed registration

Managed tests use existing binaries in the selected configuration by default. Run the workspace build after changing source, or pass `--build` to the managed test command to restore and build before testing. The dispatcher also accepts `--build` in coordinated mode and applies it to the managed runner.

Commit `managed-tests.json` at the repository root. Version 1 has a `tests` array and optional `exclusions` map from project paths to reasons.

```json
{
  "version": 1,
  "tests": [
    { "id": "UltraNumber.Tests", "project": "Project/Mercury.net/UltraNumber.Tests/UltraNumber.Tests.csproj" }
  ]
}
```

The default runner is `dotnet-test` for VSTest projects. Use `runner: "dotnet-run"` for an executable test with an exit-code contract. Optional fields include `configuration`, `framework`, `args`, `labels`, `platforms` (Python platform names such as `linux` and `win32`), and `requiresEnvironment` (variable names). Match a configuration override to the staged native dependencies when a project uses them. Discovery checks conventional declarations in project files. Register executable tests and projects whose test SDK is declared through shared MSBuild imports explicitly.

## Catalog and results

Add `--json` for the version 1 envelope. `tests` contains descriptors with stable `id`, `runner`, `configuration`, `labels`, `readiness`, and a readiness reason when available. IDs follow `native:<cmake-root>:<ctest-name>` or `managed:<manifest-id>`. Repeat `--select` for multiple IDs.

`results` contains per-ID status and duration where available. Status values are `passed`, `failed`, `skipped`, `unavailable`, or `not-run`. A managed result describes the registered project as a whole. `executions` records runner batches with selected IDs, exit status, duration, stdout, and stderr. CTest handles its own fixture selection, timeouts, and resource rules. `errors` contains discovery and execution errors. Discovery leaves results and executions empty. Ctrl+C cancels an active runner and returns 130.

A future Crystal Test Explorer can invoke the same repository front doors and consume the versioned JSON on stdout. The runner has no dependency on CrystalCatalyst or its graphics stack.

## Coordinated workspace recovery

```bash
newage_refresh.sh --dry-run
newage_refresh.sh
newage_panic.sh --dry-run
newage_panic.sh Release --fresh
newage_panic.sh Both
```

The script checks the dependency inventory and all worktrees before synchronization. Non-main branches require confirmation at a terminal before fetching. Dry-run mode examines local checkout state. Synchronization fetches tracked upstreams, checks ancestry, and fast-forwards to the verified commits. Local commits ahead of upstream are preserved. Diverged histories, detached checkouts, and Git operations in progress stop the workflow. Git checks for conflicts with local work before advancing checkouts. The fast-forward itself also protects ignored files and stops on an overwrite. After syncing, the script recalculates dependency order and reports newly introduced repositories for manual synchronization. It configures from the updated JWCEssentials source and builds with the refreshed installed scripts. Each completed sync is reported so partial updates are visible.

Use `newage_refresh.sh` to synchronize the existing dependency inventory without configuring or building. After a workspace configuration installs it, the command is available on the workspace PATH. The source script can also run directly from JWCEssentials.
