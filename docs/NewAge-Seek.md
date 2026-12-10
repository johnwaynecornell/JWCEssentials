# Workspace revision navigation

NewAge can record the exact Git commits in a development workspace and revisit them on another machine. Share a snapshot with a release to record its source provenance, or keep one while investigating a regression. Use the normal NewAge configure, build, test and collect commands on the pinned sources.

Use Bash on Linux or Git Bash on Windows, Git with `switch` and `rev-parse --path-format` support, and Python 3.9 or later. The examples use the command installed by configuring a current JWCEssentials checkout. Run `newage_seek.sh` anywhere for help. Run the workspace commands with `NewAge` set to the development root containing `NewAgeRepo.lst`.

## Capture and share a snapshot

```bash
newage_seek.sh read
newage_seek.sh read "$HOME/SlideScramble.Release.json"
```

Read follows the registered inventory and `Dev/NewAgeDeps.lst` files in dependency order. It shows the branch or detached HEAD, full commit ID and cleanliness for each checkout. A snapshot is versioned JSON with a UTC creation time and a `repositories` array. Each entry contains a workspace-relative `path`, full `commit`, and a `branch` string or null. The commit decides what to check out. The branch describes the originating checkout.

The optional `missing` array records inventory paths that had no checkout at capture time. Read reports those paths and returns nonzero even if it writes the available revisions. A new output file is published atomically on filesystems with hard-link support, including Linux filesystems such as ext4 and Windows NTFS. Use a new filename and an existing directory, preferably outside every checkout.

Dirty paths and commits that appear unpublished are warnings. The publication check uses the local remote-tracking refs, which may be stale. A release-quality capture should cover the entire intended inventory, have clean checkouts, and use commits the recipients can fetch with their own credentials. Confirm availability from a separate workspace before publishing. A dirty or experimental capture identifies committed source only. Save any local edits separately. Snapshots contain neither remote URLs nor absolute workspace paths.

## Visit and inspect revisions

```bash
newage_seek.sh seek "$HOME/SlideScramble.Release.json" --dry-run
newage_seek.sh seek "$HOME/SlideScramble.Release.json"
newage_seek.sh status
```

Seek checks the entire file, and checks registered or otherwise present snapshot paths for a Git checkout rooted at that location. Use real checkout paths inside the workspace. For a repository registered by an external symlink or junction, make a checkout at the same relative path in a separate workspace for this workflow. Seek rejects those aliases, case-ambiguous names, absolute paths and traversal components. Extra local checkouts stay as they are.

A dry run uses local inspection. An absent object is reported as having unverified remote availability, and the dry run returns nonzero. An actual seek tries the checkout's existing remotes, first requesting the exact commit and then trying advertised heads and tags if needed. It never clones a missing checkout or uses a replacement revision. Missing checkouts, missing-at-capture entries and unavailable revisions produce a partial outcome with a nonzero exit status. Acquire the missing checkouts or arrange for the exact commits to be published, then rerun the same seek. If Git rejects a checkout after execution begins, inspect the recorded operation stages before retrying.

Seek and restore refuse to switch checkouts with staged or unstaged changes to tracked paths, unresolved conflicts or in-progress Git operations. Untracked and ignored files can stay in place if the destination does not need their paths. If Git reports a collision, move the conflicting files to a safe place and retry. Read and status still report a checkout with untracked files as dirty. Do not run seek and restore concurrently with manual Git changes, synchronization or workspace reconfiguration.

A detached HEAD means Git is visiting a commit directly. Existing local branch pointers keep their positions. You can build in that state or create a branch if you want to keep developing. Use `status` to compare actual checkouts to the intended commits. It reports missing repositories, manual branch switches and interrupted operations. It returns nonzero if the intended detached checkouts are incomplete or differ from their actual state. Restore before pulling or refreshing.

## Build one repository from a snapshot

Once seek and status succeed, enter the checkout you want to build and follow its own build and test instructions. The other checkouts stay pinned through the build. For a repo with a standalone CMake and CTest workflow, for example:

```bash
newage_seek.sh seek "$HOME/Release.json" &&
    newage_seek.sh status &&
    (
        cd -- "$NewAge/My Project" &&
            cmake -S . -B "$HOME/build/My Project/Release" -DCMAKE_BUILD_TYPE=Release &&
            cmake --build "$HOME/build/My Project/Release" --config Release &&
            ctest --test-dir "$HOME/build/My Project/Release" -C Release --output-on-failure
    )
```

Substitute the actual repository path and use a fresh build directory for the snapshot. If the project's normal build consumes staged NewAge dependencies, configure and build those dependencies at the pinned revisions before building the project. When you finish inspecting or testing the build, restore the workspace as shown below.

## Restore and preserve experiments

```bash
newage_seek.sh restore --dry-run
newage_seek.sh restore
```

Restore uses the original local branch if one was attached, or the original commit for an originally detached checkout. If a local branch moved, restore reports both commits and uses the branch's current tip. It leaves branch history in place and performs no pull. If you made an unreferenced detached commit while seeking, create a branch in that checkout before retrying.

```bash
git switch -c my-experiment
```

Save or commit tracked changes before restoring a checkout that still needs to switch. If a branch or repository is missing, resolve the reported issue and run restore again. Restore can finish the available checkouts and retain a record of the remaining work. Once all checkouts are verified, it clears the active record. You can then update the original development branches with `newage_refresh.sh`.

## Restoration record and historical tooling

The local record is `$NewAge/.newage/seek-state.json`. NewAge saves it before the first checkout change and replaces it atomically as the operation progresses. The `snapshot` object gives the most recent snapshot's filename and SHA-256. `targets` lists its captured entries, and `capture_missing` lists the paths missing at capture time. Within `repositories`, each entry records the original `path`, `branch` and `commit`. A null `branch` means the original HEAD was detached. `seek_commits` lists the recorded destinations for this entry, most recent last. `stage` records `seeking`, `sought`, `restoring` or `restored`. A pending stage covers either side of the corresponding checkout operation, so consult actual Git state. Later seeks preserve the first original checkout context for each repository, including repositories left out of the latest snapshot.

Updated refresh and panic commands refuse to synchronize while this file exists. Configuration, build, test and collection remain available. Use the installed `newage_all_configure.sh` while pinned. It preserves the installed synchronization guards even when a historical configure script replaces workspace command copies. Historical synchronization scripts invoked directly may predate the guard, so use the installed commands. The installed seek launcher and helper remain in `$NewAge/bin` when an older JWCEssentials checkout has no seek files and when its configuration copies its own Bash scripts back into that directory. If necessary, invoke the installed launcher explicitly as `bash "$NewAge/bin/newage_seek.sh" status`.

The state record stores Git identities. If an originally detached commit is important to keep indefinitely, create a Git reference to it before starting or before expiring reflogs and pruning unreferenced objects. Preserve both the state file and local repositories if moving the workspace during a session.
## Reproduce SlideScramble on another platform

On the originating workspace, review and publish the revisions, then capture them.

```bash
newage_seek.sh read "$HOME/SlideScramble.Release.json"
```

Share the JSON alongside the release information. On each target platform, acquire the required repositories and dependencies, enter its configured NewAge workspace with the native toolchain available, then run the following chain. Choose a fresh package destination outside the workspace on each host.

```bash
snapshot="$HOME/SlideScramble.Release.json"
package="$NewAge/../SlideScramble.NewAge"

newage_seek.sh seek "$snapshot" &&
    newage_seek.sh status &&
    newage_all_configure.sh &&
    newage_all_build_coordinated.sh Release &&
    newage_test_invoke.sh coordinated all Release &&
    newage_collect.sh --clone "$NewAge" "$package" Release
```

If any command fails, resolve the issue before declaring the build ready. The chain stops on a partial seek. Use configure and build explicitly because panic also synchronizes with Git remotes and expects ordinary branch development. Inspect collected native file locations with `bash "$package/in_this_context.sh" status` and smoke-test the package on its target platform.

The Linux and Windows native trees can coexist in separately named lanes such as `lib/Release/Linux/x86_64/gcc` and `lib/Release/Windows/AMD64/msvc`. Copy each tested lane and its matching `bin` lane into the corresponding paths in a common distribution tree. Keep each platform's managed runtime-specific outputs and companion assets when their relative paths would otherwise collide. Treat same-path files as a packaging decision and verify the combined distribution on each host. The [Guest Guide](NewAge-GuestGuide.md#collect-binaries-from-another-platform) describes collector lane selection and package surfaces. Collection does not add the snapshot. Publish it separately.

Once you've collected and verified the files, restore and optionally refresh.

```bash
newage_seek.sh restore && newage_refresh.sh
```

Pinned Git commits reproduce the committed source inputs. Compiler and SDK versions, external dependencies, build options, environment, generated inputs and timestamps can affect the resulting binaries. Record those inputs as part of the release if you need stronger reproducibility.



## Run from a checkout

If you already have the repositories, point `NewAge` at their workspace root. Use their relative paths in `NewAgeRepo.lst` for capture. You can invoke the launcher directly from JWCEssentials without adding a directory to `PATH`. This Git Bash example also works on Linux after changing the workspace path.

```bash
export NewAge="/c/src/My.NewAge"
bash "$NewAge/JWCEssentials/Bash/newage_seek.sh" read
bash "$NewAge/JWCEssentials/Bash/newage_seek.sh" seek "$HOME/Release.json" --dry-run
```

Relative snapshot filenames are resolved from your current directory. If the snapshot will switch JWCEssentials itself, run `bash "$NewAge/JWCEssentials/configure.sh" --newage "$NewAge"` first. Then call `bash "$NewAge/bin/newage_seek.sh"` with the seek, status and restore arguments. The installed launcher and helper remain available when the source checkout changes.

## Manual recovery without NewAge tooling

Use Bash and Git. The commands below work offline when the original commits and branches exist locally. Close other shells running NewAge operations before changing checkouts or clearing state.

1. Find the workspace root and open `$NewAge/.newage/seek-state.json` in a text editor, or display it with `cat`. If `NewAge` is unset, set it to the actual workspace root in this shell. Work through **every** entry in `repositories`, including entries omitted from `targets`. For each entry, write down its relative `path`, original `branch` or null, original full `commit`, and `stage`. The last `seek_commits` value is its most recent intended historical revision.
2. Open each checkout using the recorded path, for example `cd -- "$NewAge/My Project"`. If it is missing, locate the original checkout, which may have been moved. Recover the checkout and verify its local branch or detached commit before clearing the state.
3. Inspect the actual checkout. Run `git status`, `git branch --show-current`, `git rev-parse HEAD` and `git log --oneline -5`. An empty branch result means HEAD is detached. For an interrupted seek or restore, the checkout may already have changed even though the stage is pending. If Git reports a merge, rebase or another operation, review and finish or abort it as appropriate before switching.
4. Inspect unstaged changes with `git diff` and staged changes with `git diff --cached`. Check `git status --short --untracked-files=all` for new files. Save copies of important files outside the checkout or commit them on a dedicated recovery branch. Review ignored files too if a switch reports an overwrite conflict. Preserve or move those files explicitly before retrying.
5. If HEAD is detached and has commits you want to keep, give them a branch before switching. Use an unused name. You can also use this branch to save uncommitted work after reviewing which files to stage.
   ```bash
   git switch -c recovered-experiment
   ```
6. If the entry records an original branch, verify that branch and switch to it. Here `main` is an example. Substitute the original branch from that entry. `git rev-parse` prints its current tip, which may differ from the original recorded commit.
   ```bash
   git rev-parse --verify 'refs/heads/main^{commit}'
   git switch --no-guess --no-overwrite-ignore -- main
   ```
7. If the original branch is null, substitute the full recorded commit in these commands.
   ```bash
   original_commit='paste-the-recorded-full-commit-here'
   git cat-file -t "$original_commit"
   git switch --detach --no-overwrite-ignore "$original_commit"
   ```
   The object type should be `commit`. If it is unavailable, stop and recover the object from another local clone, a backup or a reachable remote before clearing the record.
8. If the original branch is missing, check `git branch --list` and `git reflog --all` for evidence of a rename, deletion or a later tip. If you intentionally choose to recreate `main` at the recorded original commit after confirming the correct history, run `git branch main "$original_commit"` and then switch to it. Set `original_commit` from that repository's record first. If you recover a later tip, use that identified commit instead. Avoid resetting any branch.
9. Verify each checkout individually with `git status`, `git branch --show-current` and `git rev-parse HEAD`. For an original branch, confirm it is attached and HEAD equals that branch's current tip. For an originally detached checkout, confirm the branch result is empty and HEAD equals its original commit. An entry marked `restored` still needs verification if you changed it manually. For a partially completed seek, a checkout still in its original context is already recovered.
10. After verifying all entries and preserving any experiments, back up and clear the active state in one move. Choose a backup name that does not already exist.
    ```bash
    state="$NewAge/.newage/seek-state.json"
    backup="$NewAge/.newage/seek-state.recovered.$(date +%Y%m%d-%H%M%S).json"
    if [ -e "$backup" ] || [ -L "$backup" ]; then
        printf 'Choose an unused backup name. State is still active.\n' >&2
    else
        mv -- "$state" "$backup"
    fi
    ```
    Moving the state file only clears the record used by NewAge. It does not change any Git checkout. Leave it in place if a repository still needs recovery. The separate `seek.lock` file is reused by the next session. Its existence does not indicate an active session.
11. Reinstall the workspace commands from recovered JWCEssentials with `bash "$NewAge/JWCEssentials/configure.sh" --newage "$NewAge"`. Resume development. When on branches ready for synchronization, run `newage_refresh.sh` to update them. Refresh requires the usual upstream configuration and may require remote access. Leave intentionally detached development checkouts alone until you decide which branches to update.
