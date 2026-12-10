"""Workspace revision navigation. Installed beside newage_seek.sh in bin."""

import argparse
from contextlib import contextmanager
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile


class SeekError(Exception):
    pass


def run(args, cwd=None, env=None):
    return subprocess.run(args, cwd=cwd, env=env, capture_output=True,
                          encoding="utf-8", errors="surrogateescape")


def git_environment():
    env = os.environ.copy()
    result = run(["git", "rev-parse", "--local-env-vars"])
    if result.returncode:
        raise SeekError("Cannot determine Git's repository-local environment variables.")
    for name in result.stdout.splitlines():
        env.pop(name, None)
    env.update(GIT_OPTIONAL_LOCKS="0", GIT_NO_REPLACE_OBJECTS="1", GIT_NO_LAZY_FETCH="1")
    return env


def revision(value):
    return isinstance(value, str) and re.fullmatch(r"(?:[0-9a-f]{40}|[0-9a-f]{64})", value)


def repository_key(path):
    if not isinstance(path, str) or re.search(r'[\x00-\x1f\x7f\\:<>|"?*]', path):
        raise SeekError(f"Unsafe repository path {path!r}.")
    parts = path.split("/")
    for part in parts:
        if (not part or part[-1] in " ." or part.casefold() in {".git", ".newage"}
                or re.fullmatch(r"(?:CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])",
                                part.split(".")[0].rstrip().upper())):
            raise SeekError(f"Unsafe repository path {path!r}.")
    return path.casefold()


def validate_entries(entries):
    if not isinstance(entries, list):
        raise SeekError("Expected a repositories array.")
    seen = set()
    for entry in entries:
        if not isinstance(entry, dict):
            raise SeekError("Expected a repository object.")
        key = repository_key(entry.get("path"))
        if key in seen:
            raise SeekError(f"Duplicate repository path {entry['path']!r}.")
        seen.add(key)
        if not revision(entry.get("commit")):
            raise SeekError(f"{entry['path']}: expected a full lowercase Git commit ID.")
        branch = entry.get("branch")
        if branch is not None and (not isinstance(branch, str) or not branch
                                   or re.search(r"[\x00-\x20\x7f]", branch)):
            raise SeekError(f"{entry['path']}: invalid branch context.")


def unique_fields(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise SeekError(f"Duplicate JSON field {key!r}.")
        result[key] = value
    return result


def versioned_json(raw):
    data = json.loads(raw, object_pairs_hook=unique_fields)
    if not isinstance(data, dict) or type(data.get("version")) is not int or data["version"] != 1:
        raise SeekError("Expected a version 1 JSON object.")
    return data


def sync_directory(path):
    if os.name != "nt":
        descriptor = os.open(path, os.O_RDONLY)
        try:
            os.fsync(descriptor)
        finally:
            os.close(descriptor)


def write_json(path, data, *, replace=False):
    descriptor, temporary = tempfile.mkstemp(prefix=".newage-seek-", dir=path.parent)
    try:
        with os.fdopen(descriptor, "w", encoding="utf-8", newline="\n") as stream:
            json.dump(data, stream, indent=2)
            stream.write("\n")
            stream.flush()
            os.fsync(stream.fileno())
        if replace:
            os.replace(temporary, path)
        else:
            # Publish the complete file atomically and fail if the name already exists.
            os.link(temporary, path)
        sync_directory(path.parent)
    finally:
        Path(temporary).unlink(missing_ok=True)


@contextmanager
def session_lock(directory):
    created = not directory.exists()
    directory.mkdir(exist_ok=True)
    if created:
        sync_directory(directory.parent)
    with (directory / "seek.lock").open("a+b") as lock:
        try:
            if os.name == "nt":
                import msvcrt
                msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl
                fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError as error:
            raise SeekError("Another seek or restore is using this workspace.") from error
        yield


class Repository:
    def __init__(self, path, name, env):
        self.path = path
        self.name = name
        self.env = env
        top = self.git("rev-parse", "--show-toplevel")
        if not Path(top).samefile(path):
            raise SeekError(f"{name}: expected the root of its own Git checkout.")
        partial = self.call("config", "--get-regexp", r"^(extensions\.partialclone|remote\..*\.promisor)$")
        if partial.returncode not in (0, 1):
            raise SeekError(f"{name}: cannot inspect partial clone settings.")
        if partial.stdout and run(["git", "--no-lazy-fetch", "--version"], env=env).returncode:
            raise SeekError(f"{name}: upgrade Git to inspect this partial clone without lazy fetching.")

    def call(self, *args):
        return run(["git", "-c", "core.fsmonitor=false", *args], cwd=self.path, env=self.env)

    def git(self, *args):
        result = self.call(*args)
        if result.returncode:
            raise SeekError(f"{self.name}: git {' '.join(args)} failed: {result.stderr.strip()}")
        return result.stdout.rstrip("\r\n")

    def inspect(self):
        ref = self.call("symbolic-ref", "--quiet", "HEAD")
        if ref.returncode not in (0, 1):
            raise SeekError(f"{self.name}: cannot inspect HEAD attachment.")
        branch = ref.stdout.rstrip("\r\n")
        if branch and not branch.startswith("refs/heads/"):
            raise SeekError(f"{self.name}: HEAD does not point to a local branch.")
        return {"path": self.name, "branch": branch[11:] if branch else None,
                "commit": self.git("rev-parse", "--verify", "HEAD^{commit}")}

    def problems(self):
        for operation in ("MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "rebase-apply",
                          "rebase-merge", "sequencer", "BISECT_START"):
            if Path(self.git("rev-parse", "--path-format=absolute", "--git-path", operation)).exists():
                return f"Git operation in progress ({operation})"
        if self.git("ls-files", "--unmerged"):
            return "unresolved index conflicts"
        if self.dirty(untracked="no"):
            return "working tree or index has local changes to tracked paths"
        return None

    def dirty(self, *, untracked="all"):
        return bool(self.git("status", "--porcelain=v1", f"--untracked-files={untracked}",
                             "--ignore-submodules=none"))

    def contains(self, commit):
        result = self.call("cat-file", "-t", commit)
        return result.returncode == 0 and result.stdout.strip() == "commit"

    def obtain(self, commit):
        for remote in self.git("remote").splitlines():
            # Ignore fetch diagnostics that could include sensitive remote URLs.
            options = ("fetch", "--no-tags", "--no-write-fetch-head",
                       "--no-recurse-submodules", "--refmap=", "--", remote)
            self.call(*options, commit)
            if self.contains(commit):
                return True
            self.call(*options, "refs/heads/*", "refs/tags/*")
            if self.contains(commit):
                return True
        return False

    def published(self, commit):
        return bool(self.git("for-each-ref", f"--contains={commit}", "--format=%(refname)",
                             "refs/remotes"))

    def protect(self, current, baseline):
        if current["branch"] is not None:
            return
        if baseline and current["commit"] in [baseline["commit"], *baseline["seek_commits"]]:
            return
        if not self.git("for-each-ref", f"--contains={current['commit']}", "--format=%(refname)",
                        "refs/heads", "refs/tags", "refs/remotes"):
            raise SeekError(f"{self.name}: detached commit {current['commit']} may be unreferenced. "
                            "Preserve it with git switch -c my-experiment in that checkout.")

    def switch(self, branch, commit):
        options = ("switch", "--no-guess", "--no-overwrite-ignore", "--no-recurse-submodules")
        if branch is None:
            self.git(*options, "--detach", "--", commit)
        else:
            self.git(*options, "--", branch)

    def check_switch(self, current, target):
        if current != target:
            self.git("read-tree", "--dry-run", "-m", "-u", current, target)


def label(checkout):
    return f"{checkout['branch'] or 'detached HEAD'} at {checkout['commit']}"


def guidance():
    print("Inspect with newage_seek.sh status. Return to development with newage_seek.sh restore.")


class Workspace:
    def __init__(self, root):
        self.root = root.resolve(strict=True)
        self.directory = self.root / ".newage"
        if self.directory.is_symlink() or self.directory.resolve() != self.directory:
            raise SeekError("Expected .newage to be a local workspace directory.")
        self.state_file = self.directory / "seek-state.json"
        self.env = git_environment()

    def repo(self, name):
        repository_key(name)
        path = self.root / name
        if path.resolve() != path:
            raise SeekError(f"{name}: refusing an aliased repository path.")
        if not path.exists():
            return None
        if not path.is_dir():
            raise SeekError(f"{name}: expected a Git checkout directory.")
        return Repository(path, name, self.env)

    def inventory(self):
        # The installed sorter survives a historical JWCEssentials checkout.
        # Invoke Bash with workspace-relative paths so Windows Python can launch it.
        sorter = "bin/newage_dep_sort.sh"
        if not (self.root / sorter).is_file():
            sorter = "JWCEssentials/Bash/newage_dep_sort.sh"
        result = run(["bash", sorter], cwd=self.root, env={**self.env, "NewAge": "."})
        if result.returncode:
            raise SeekError(f"Dependency sorting failed: {result.stderr.strip()}")
        return [record.split("|", 1)[0] for record in result.stdout.splitlines()]

    def capture(self, output):
        entries = []
        missing = []
        names = self.inventory()
        keys = [repository_key(name) for name in names]
        if len(set(keys)) != len(keys):
            raise SeekError("Workspace inventory contains ambiguous repository paths.")
        for name in names:
            repo = self.repo(name)
            if repo is None:
                print(f"{name}: missing checkout.")
                missing.append(name)
                continue
            checkout = repo.inspect()
            dirty = repo.dirty()
            print(f"{name}: {label(checkout)}, {'dirty' if dirty else 'clean'}")
            if dirty:
                print("  Warning: uncommitted changes are excluded.")
            if not repo.published(checkout["commit"]):
                print("  Warning: commit may be unpublished (no local remote-tracking ref contains it).")
            entries.append(checkout)
        if output is not None:
            if output.exists() or output.is_symlink():
                raise SeekError(f"Snapshot already exists: {output}")
            data = {"version": 1, "created": datetime.now(timezone.utc).isoformat(
                    timespec="seconds").replace("+00:00", "Z"),
                    "repositories": entries, "missing": missing}
            write_json(output, data)
            print(f"Wrote {output}")
        return bool(missing or not entries)

    def load_state(self):
        if self.state_file.is_symlink():
            raise SeekError("Expected a local seek-state.json file.")
        if not self.state_file.exists():
            return None
        state = versioned_json(self.state_file.read_bytes())
        entries = state.get("repositories")
        validate_entries(entries)
        for entry in entries:
            commits = entry.get("seek_commits")
            if (not isinstance(commits, list) or not commits or not all(map(revision, commits))
                    or entry.get("stage") not in {"seeking", "sought", "restoring", "restored"}):
                raise SeekError(f"Invalid restoration record for {entry['path']}.")
        if not isinstance(state.get("snapshot"), dict):
            raise SeekError("Invalid snapshot identity in restoration record.")
        validate_entries(state.get("targets"))
        self.missing_entries(state.get("capture_missing"))
        return state

    def save(self, state):
        write_json(self.state_file, state, replace=True)

    @staticmethod
    def missing_entries(missing):
        if not isinstance(missing, list):
            raise SeekError("Expected a missing repository array.")
        keys = [repository_key(name) for name in missing]
        if len(set(keys)) != len(keys):
            raise SeekError("Duplicate missing repository path.")
        return keys

    def seek(self, snapshot, dry_run):
        raw = snapshot.read_bytes()
        data = versioned_json(raw)
        entries = data.get("repositories")
        validate_entries(entries)
        missing = data.get("missing", [])
        missing_keys = self.missing_entries(missing)
        if set(missing_keys).intersection(repository_key(entry["path"]) for entry in entries):
            raise SeekError("A snapshot path is listed as both captured and missing.")
        if not entries:
            for name in missing:
                print(f"{name}: snapshot was captured without this checkout.")
            if missing:
                raise SeekError("Partial seek. The snapshot has no captured revisions.")
            raise SeekError("Snapshot contains no captured revisions.")

        state = self.load_state()
        new_session = state is None
        if new_session:
            if not (self.root / "NewAgeRepo.lst").is_file():
                raise SeekError("Enter a configured NewAge development workspace with NewAgeRepo.lst.")
            state = {"version": 1, "repositories": []}
        baselines = {entry["path"]: entry for entry in state["repositories"]}
        active_keys = {repository_key(name): name for name in baselines}
        partial = bool(missing)
        for name in missing:
            print(f"{name}: snapshot was captured without this checkout.")
        candidates = []
        for target in entries:
            name = target["path"]
            if active_keys.get(repository_key(name), name) != name:
                raise SeekError(f"{name}: spelling differs from the active restoration record.")
            repo = self.repo(name)
            if repo is None:
                print(f"{name}: missing checkout.")
                partial = True
                continue
            self.check_recovery_tools(repo)
            current = repo.inspect()
            problem = repo.problems()
            if problem:
                raise SeekError(f"{name}: {problem}. Resolve it before seeking.")
            candidates.append((target, repo, current))

        plan = []
        for target, repo, current in candidates:
            commit = target["commit"]
            if not repo.contains(commit):
                if dry_run:
                    print(f"{repo.name}: {commit} is absent locally. Remote availability is unverified.")
                    partial = True
                    continue
                if not repo.obtain(commit):
                    print(f"{repo.name}: recorded commit {commit} is unavailable.")
                    partial = True
                    continue
            baseline = baselines.get(repo.name)
            if baseline and current["commit"] != commit:
                repo.protect(current, baseline)
            if not dry_run:
                repo.check_switch(current["commit"], commit)
            print(f"{repo.name}: {label(current)} -> detached HEAD at {commit}")
            plan.append((repo, current, commit))

        if dry_run:
            print("Dry run. No fetch or checkout changes.")
        elif plan or baselines:
            state["snapshot"] = {"name": snapshot.name, "sha256": hashlib.sha256(raw).hexdigest()}
            state["targets"] = entries
            state["capture_missing"] = missing
            # Preserve the original baseline, including repositories omitted by later snapshots.
            for repo, current, commit in plan:
                baseline = baselines.get(repo.name)
                if baseline is None:
                    baseline = {**current, "seek_commits": []}
                    baselines[repo.name] = baseline
                    state["repositories"].append(baseline)
                if commit in baseline["seek_commits"]:
                    baseline["seek_commits"].remove(commit)
                baseline["seek_commits"].append(commit)
                baseline["stage"] = "seeking"
            write_json(self.state_file, state, replace=not new_session)
            try:
                for repo, current, commit in plan:
                    if repo.inspect() != current or repo.problems():
                        raise SeekError(f"{repo.name}: checkout changed after preflight.")
                    if current["branch"] is not None or current["commit"] != commit:
                        repo.switch(None, commit)
                    if repo.inspect() != {"path": repo.name, "branch": None, "commit": commit}:
                        raise SeekError(f"{repo.name}: failed to verify the sought checkout.")
                    baselines[repo.name]["stage"] = "sought"
                    self.save(state)
            except (SeekError, OSError) as error:
                raise SeekError(f"Incomplete seek. The restoration record was retained. {error}") from error
        if partial:
            print("Seek cannot cover the complete snapshot." if dry_run else "Partial seek.")
        elif not dry_run:
            print("Seek complete.")
        return partial

    def check_recovery_tools(self, repo):
        source = Path(__file__).resolve()
        if repo.path not in source.parents:
            return
        for name in ("newage_seek.sh", "newage_seek.py"):
            installed = self.root / "bin" / name
            if (not installed.is_file() or repo.path in installed.resolve().parents
                    or installed.read_bytes() != (source.parent / name).read_bytes()):
                raise SeekError("Configure JWCEssentials to install independent recovery tools "
                                "in the workspace bin directory before seeking this checkout.")

    def status(self):
        state = self.load_state()
        if state is None:
            print("No active NewAge seek session.")
            return False
        snapshot = state["snapshot"]
        print(f"Active snapshot {snapshot['name']} (SHA-256 {snapshot['sha256']})")
        entries = {entry["path"]: entry for entry in state["repositories"]}
        targets = {entry["path"]: entry["commit"] for entry in state["targets"]}
        incomplete = bool(state["capture_missing"])
        for name in state["capture_missing"]:
            print(f"{name}: missing when snapshot was captured.")
        for name in dict.fromkeys([*entries, *targets]):
            entry = entries.get(name)
            target = targets.get(name)
            if entry:
                print(f"{name}: original {label(entry)} | operation stage {entry['stage']}")
            else:
                print(f"{name}: no checkout change recorded")
            if target:
                print(f"  Snapshot target {target}")
            elif entry:
                print(f"  Last seek target {entry['seek_commits'][-1]} (omitted by latest snapshot)")
            try:
                repo = self.repo(name)
                if repo is None:
                    raise SeekError("missing checkout")
                current = repo.inspect()
                dirty = repo.dirty()
                print(f"  Actual {label(current)}, {'dirty' if dirty else 'clean'}")
                if entry and entry["stage"] in {"seeking", "restoring"}:
                    print("  Operation incomplete or interrupted.")
                    incomplete = True
                expected = target or entry["seek_commits"][-1]
                if current["branch"] is not None or current["commit"] != expected:
                    print("  Checkout differs from the intended detached revision.")
                    incomplete = True
            except SeekError as error:
                print(f"  {error}")
                incomplete = True
        guidance()
        return incomplete

    def restore_target(self, repo, entry):
        branch = entry["branch"]
        commit = entry["commit"]
        if branch is not None:
            ref = repo.call("show-ref", "--verify", "--hash", f"refs/heads/{branch}")
            if ref.returncode or not revision(ref.stdout.strip()):
                raise SeekError(f"{repo.name}: original branch {branch} is missing. "
                                "Inspect the recorded commit and recover that branch explicitly.")
            commit = ref.stdout.strip()
            if commit != entry["commit"]:
                print(f"{repo.name}: {branch} moved from {entry['commit']} to {commit}. "
                      "Restore will use its current local tip.")
        elif not repo.contains(commit):
            raise SeekError(f"{repo.name}: original detached commit {commit} is unavailable.")
        return {"path": repo.name, "branch": branch, "commit": commit}

    def restore(self, dry_run):
        state = self.load_state()
        if state is None:
            print("No active NewAge seek session.")
            return False
        failed = False
        verified = []
        for entry in state["repositories"]:
            try:
                repo = self.repo(entry["path"])
                if repo is None:
                    raise SeekError(f"{entry['path']}: missing checkout.")
                current = repo.inspect()
                target = self.restore_target(repo, entry)
                if current != target:
                    problem = repo.problems()
                    if problem:
                        raise SeekError(f"{repo.name}: {problem}. Preserve or resolve it before restoring.")
                    repo.protect(current, entry)
                    if not dry_run:
                        repo.check_switch(current["commit"], target["commit"])
                print(f"{repo.name}: {label(current)} -> {label(target)}")
                if dry_run:
                    continue
                if current != target:
                    entry["stage"] = "restoring"
                    self.save(state)
                    if repo.inspect() != current or repo.problems():
                        raise SeekError(f"{repo.name}: checkout changed after preflight.")
                    repo.switch(target["branch"], target["commit"])
                if repo.inspect() != target:
                    raise SeekError(f"{repo.name}: failed to verify the restored checkout.")
                verified.append((repo, target))
                entry["stage"] = "restored"
                self.save(state)
            except SeekError as error:
                print(error, file=sys.stderr)
                failed = True
        if dry_run:
            print("Dry run. Restoration record and checkouts are unchanged.")
        elif not failed:
            for repo, target in verified:
                if repo.inspect() != target:
                    raise SeekError(f"{repo.name}: checkout changed during restoration. State retained.")
            self.state_file.unlink()
            sync_directory(self.directory)
            print("Restoration complete. Run newage_refresh.sh when ready to update branches.")
        else:
            print("Restoration incomplete. Resolve the reported issues and rerun newage_seek.sh restore.")
        return failed


def arguments(argv):
    parser = argparse.ArgumentParser(
        prog="newage_seek.sh", formatter_class=argparse.RawDescriptionHelpFormatter,
        description="Capture exact NewAge source revisions and revisit them without moving branches.",
        epilog="""Examples:
  newage_seek.sh read SlideScramble.Release.json
  newage_seek.sh seek SlideScramble.Release.json --dry-run
  newage_seek.sh seek SlideScramble.Release.json
  newage_seek.sh status
  newage_seek.sh restore

A detached HEAD points directly at a commit. Restore before pulling,
refreshing or running panic. Configure, build, test and collect remain available.
Missing checkouts or commits can cause a partial seek and a nonzero result.
Preserve local changes and experimental commits before switching checkouts.
See JWCEssentials/docs/NewAge-Seek.md for the workflow and manual recovery.""")
    commands = parser.add_subparsers(dest="command", metavar="{read,seek,status,restore}")
    read = commands.add_parser("read", help="show workspace revisions and optionally save a snapshot")
    read.add_argument("file", nargs="?", type=Path, help="new snapshot file")
    seek = commands.add_parser("seek", help="visit exact snapshot commits with detached HEAD")
    seek.add_argument("file", type=Path, help="portable snapshot file")
    seek.add_argument("--dry-run", action="store_true", help="inspect local readiness without fetching")
    commands.add_parser("status", help="compare the restoration record with actual checkouts")
    restore = commands.add_parser("restore", help="return to the original checkout contexts")
    restore.add_argument("--dry-run", action="store_true", help="inspect restoration without changing anything")
    if not argv or argv == ["help"]:
        parser.print_help()
        return None
    return parser.parse_args(argv)


def main(workspace, argv):
    args = arguments(argv)
    if args is None:
        return 0
    try:
        if not workspace:
            raise SeekError("Set NewAge to the workspace root before running this command.")
        root = Workspace(Path(workspace))
        if args.command == "read":
            return root.capture(args.file)
        if args.command == "status":
            return root.status()
        if args.dry_run:
            return root.seek(args.file, True) if args.command == "seek" else root.restore(True)
        with session_lock(root.directory):
            if args.command == "seek":
                return root.seek(args.file, False)
            return root.restore(False)
    except (SeekError, OSError, ValueError) as error:
        print(f"[newage_seek] {error}", file=sys.stderr)
        return 1
    except KeyboardInterrupt:
        print("[newage_seek] Interrupted. Inspect any active restoration record.", file=sys.stderr)
        return 130
    finally:
        if args.command == "seek":
            guidance()


if __name__ == "__main__":
    sys.exit(main(sys.argv[1], sys.argv[2:]))
