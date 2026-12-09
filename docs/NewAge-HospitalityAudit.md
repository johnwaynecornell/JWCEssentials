# NewAge hospitality audit

## Findings and decisions

| Checkpoint | Finding | Result |
| --- | --- | --- |
| A · Entry | Physical presence, inventory records and transitive dependencies have distinct effects. A Git checkout can join the workspace without taking on build or test hooks. | The Guest Guide covers direct cloning, local Git authentication, relative inventory records, directory links and removal by editing the inventory. |
| A · Acquisition | Dependency acquisition used to send existing checkouts through explicit fetch/switch/pull. Fresh acquisition also appended the inventory entry before calling the registration helper. | Dependency acquisition preserves existing Git roots, including linked worktrees. A successful branch clone registers once. Refresh remains the synchronization entry point. |
| A · Optional build | Coordinated wrappers announced success for repositories with no build hooks. Missing checkouts could look like optional configuration. | Workspace build dispatch reports skips. Direct builds without a hook or enabled future report an error. Coordinated builds use the supported modes. Configuration and build dispatch identify missing checkouts. |
| A · Build safety | The native helper's final directory change could mask a failed build in a caller that did not apply Bash errexit. | Native clean and build failures propagate. Incremental configure/build and managed test defaults are preserved. |
| B · Collection | Collection treated acquisition records as literal filenames and did not recurse into a linked checkout root. Managed bin copies ignored the clone option. | Collection accepts acquisition records and a final unterminated line, traverses registered checkout links, and applies clone mode to managed bins. Package notes omit development-machine paths. |
| B · Lane integrity | Default native collection copies every existing lane under each requested configuration. Missing lanes could look like a valid artifact package. | Optional exact native lane selection requires a staged file in every selected configuration before copying. Default collection remains broad for dependency bundles. Existing destinations warn about stale files and must be outside the source workspace. |
| C · Verification | Guest repositories can exercise the lifecycle through the current interfaces. | The Linux fixture spans standalone CMake and .NET, dependency ordering, local Git synchronization, native staging, managed staging and reference discovery, native and managed dispatch, package relocation and unregistration. |
| D · Documentation | The environment reference and Bash command guide had little guidance about independent repositories and package completeness. | The Guest Guide links the entry points, documents the optional integration steps and shows how to build on the target platform and collect supplied artifacts. |

The reference review covered JWCEssentials, NewLib's dependency chain and package handbook, and CrystalCatalystLibrary's configuration, build hooks, native test inventory, and staged runtime model. The guide keeps NewAge's existing inventory, build hooks, test registration and staging conventions.

## Verification

Run `bash Tools/NewAgeTesting/test_hospitality.sh` on Linux with GCC, CMake/CTest, Git, Python and the .NET 10 SDK on `PATH`. The fixture uses temporary checkouts and controlled local Git remotes. It installs the tools in a workspace with spaces, exercises a linked checkout with spaces, and uses a conventional managed project and a CMake project without standalone NewAge configuration. GuestHybrid exercises the staged native library and managed reference across repositories. GuestConsumer consumes the managed library without publishing reusable artifacts. The package wrapper runs a Linux executable and both managed applications after relocation and after the source workspace and linked checkout are moved away.

The Windows x64 MSVC lane contains fixture data. It verifies foreign lane selection from Linux, configuration separation, and missing lane rejection. Windows builds, Windows junction behavior, Windows binary execution, and deployment on separate target machines remain unverified. The established test suite covers timestamp and no-build semantics, synchronization conflicts, and test reporting independently.

## Remaining opportunities

- Dependency acquisition processes the graph visible when it starts. Rerun after newly cloned repositories expose additional dependencies. An explicit acquisition record for a missing dependency avoids the maintainer-namespace default.
- Enabled futures stay on the existing capability path. A stale enabled future may still result in a build with no applicable hook. The workspace-wide skip check detects ordinary non-participation without reimplementing futures resolution.
- A package's inventory is a directory index. Collection cannot infer required runtime assets or validate license terms, ABI compatibility, or the complete dependency closure. A fresh destination and application-level smoke tests guard against stale or incomplete output. The guide describes how to transfer staged native lanes and preserve separate managed and native provenance.
- A repository present only through a dependency declaration can supply shared staged files. To collect its conventional managed `bin` paths, add it to the source inventory explicitly. Package construction remains separate from `dotnet publish`, signing, installers, and redistributable selection.
