"""Isolated Git fixtures for workspace revision navigation."""

import importlib.util
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("newage_seek", ROOT / "Bash/newage_seek.py")
seek = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(seek)


class SeekTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(prefix="newage seek ")
        self.addCleanup(temporary.cleanup)
        self.sandbox = Path(temporary.name)
        self.root = self.sandbox / "Workspace with spaces"
        self.root.mkdir()
        self.env = dict(os.environ, NewAge=str(self.root), GIT_AUTHOR_NAME="Fixture",
                        GIT_COMMITTER_NAME="Fixture", GIT_AUTHOR_EMAIL="fixture@example.invalid",
                        GIT_COMMITTER_EMAIL="fixture@example.invalid")
        self.bin = self.root / "bin"
        self.bin.mkdir()
        for script in ("newage_seek.sh", "newage_seek.py", "newage_dep_sort.sh",
                       "newage_refresh.sh", "newage_panic.sh"):
            shutil.copy2(ROOT / "Bash" / script, self.bin)
        self.a = self.root / "Repo with spaces"
        self.b = self.root / "Second"
        self.inventory = self.root / "NewAgeRepo.lst"
        self.inventory.write_text(f"{self.a.name}\n{self.b.name}\n")
        self.old_a, self.new_a = self.make_repo(self.a)
        self.old_b, self.new_b = self.make_repo(self.b)
        self.state = self.root / ".newage/seek-state.json"

    def invoke(self, args, code=0, env=None):
        result = subprocess.run(args, env=self.env if env is None else env,
                                cwd=self.sandbox, capture_output=True, text=True)
        self.assertEqual(code, result.returncode, result.stdout + result.stderr)
        return result.stdout + result.stderr

    def git(self, repo, *args, code=0):
        return self.invoke(["git", "-C", repo, *args], code).strip()

    def command(self, *args, code=0, env=None):
        return self.invoke(["bash", self.bin / "newage_seek.sh", *args], code, env)

    def make_repo(self, path):
        path.mkdir()
        self.git(path, "init", "-q", "-b", "main")
        revisions = []
        for content in ("first", "second"):
            (path / "tracked").write_text(content)
            self.git(path, "add", ".")
            self.git(path, "commit", "-qm", f"{path.name} {content}")
            revisions.append(self.git(path, "rev-parse", "HEAD"))
        return revisions

    def snapshot(self, *targets, name="Release snapshot.json", **fields):
        path = self.sandbox / name
        entries = [{"path": repo.name if isinstance(repo, Path) else repo,
                    "commit": commit, "branch": "release-context"} for repo, commit in targets]
        path.write_text(json.dumps({"version": 1, "repositories": entries, **fields}))
        return path

    def checkout(self, repo, commit, branch=""):
        self.assertEqual(commit, self.git(repo, "rev-parse", "HEAD"))
        self.assertEqual(branch, self.git(repo, "branch", "--show-current"))

    def test_help_outside_workspace(self):
        env = dict(self.env)
        del env["NewAge"]
        for args in ((), ("help",), ("-h",), ("--help",), ("seek", "-h"), ("restore", "-h")):
            self.assertIn("usage:", self.command(*args, env=env))
        for args in (("bad",), ("seek",), ("restore", "unexpected")):
            self.assertIn("usage:", self.command(*args, code=2, env=env))
        self.assertFalse(self.state.parent.exists())

    def test_capture_dependency_order_warnings_and_atomic_output(self):
        self.git(self.b, "switch", "--detach", self.old_b)
        (self.a / "Dev").mkdir()
        (self.a / "Dev/NewAgeDeps.lst").write_text("Second\nMissing guest\n")
        target = self.sandbox / "Capture with spaces.json"
        output = self.command("read", target, code=1)
        for detail in ("unpublished", "dirty", "detached HEAD", "Missing guest"):
            self.assertIn(detail, output)
        data = json.loads(target.read_bytes())
        self.assertEqual(["Second", self.a.name], [entry["path"] for entry in data["repositories"]])
        self.assertEqual(["Missing guest"], data["missing"])
        self.assertEqual([self.old_b, self.new_a], [entry["commit"] for entry in data["repositories"]])
        self.assertNotIn(str(self.root), target.read_text())
        self.assertIn("already exists", self.command("read", target, code=1))
        self.command("read", self.sandbox / "absent" / "snapshot.json", code=1)
        self.assertFalse(self.state.parent.exists())
        self.checkout(self.b, self.old_b)
        self.checkout(self.a, self.new_a, "main")

    def test_exact_seek_successive_seeks_and_restore(self):
        self.git(self.b, "switch", "-c", "feature/topic")
        initial = self.snapshot((self.a, self.old_a))
        self.command("seek", initial, "--dry-run")
        self.assertFalse(self.state.parent.exists())
        self.checkout(self.a, self.new_a, "main")
        self.command("seek", initial)
        self.checkout(self.a, self.old_a)
        self.checkout(self.b, self.new_b, "feature/topic")
        self.assertEqual(self.new_a, self.git(self.a, "rev-parse", "refs/heads/main"))
        self.command("seek", self.snapshot((self.a, self.new_a), (self.b, self.old_b)))
        self.command("seek", self.snapshot((self.b, self.new_b)))
        self.assertIn("omitted by latest snapshot", self.command("status"))
        self.inventory.unlink()
        before = self.state.read_bytes()
        self.command("restore", "--dry-run")
        self.assertEqual(before, self.state.read_bytes())
        self.command("restore")
        self.checkout(self.a, self.new_a, "main")
        self.checkout(self.b, self.new_b, "feature/topic")
        self.assertFalse(self.state.exists())

    def test_fetch_exact_and_report_partial(self):
        remote = self.sandbox / "local remote"
        first, latest = self.make_repo(remote)
        self.git(self.a, "remote", "add", "fixture", str(remote))
        self.assertNotEqual(first, self.old_a)
        snapshot = self.snapshot((self.a, first), (self.b, "f" * 40), ("Absent", first))
        before = self.git(self.a, "show-ref")
        self.assertIn("Remote availability is unverified", self.command("seek", snapshot, "--dry-run", code=1))
        self.assertEqual(before, self.git(self.a, "show-ref"))
        self.git(self.a, "cat-file", "-e", first, code=1)
        self.assertFalse(self.state.parent.exists())
        output = self.command("seek", snapshot, code=1)
        for phrase in ("Partial seek", "unavailable", "missing checkout", "newage_seek.sh restore"):
            self.assertIn(phrase, output)
        self.checkout(self.a, first)
        self.checkout(self.b, self.new_b, "main")
        self.assertNotEqual(latest, first)
        self.assertIn("Absent", self.command("status", code=1))
        self.command("restore")

    def test_invalid_snapshot_and_preflight_block_all_switches(self):
        bad_targets = [
            ((self.a, self.old_a), (self.a, self.old_a)),
            ((self.a, self.old_a), (self.a.name.upper(), self.old_a)),
            (("../escape", self.old_a),),
            (("C:/absolute", self.old_a),),
            (("Nested\\Path", self.old_a),),
            (("CON/file", self.old_a),),
            (("Trailing./child", self.old_a),),
            ((self.a, "main"),),
        ]
        for targets in bad_targets:
            with self.subTest(targets=targets):
                self.command("seek", self.snapshot(*targets), code=1)
        self.command("seek", self.snapshot((self.a, self.old_a), missing=[self.a.name]), code=1)
        bad = self.snapshot((self.a, self.old_a))
        for malformed in ('{"version":2,"repositories":[]}', '{"version":1,"version":1}', "{"):
            bad.write_text(malformed)
            self.command("seek", bad, code=1)
        both = self.snapshot((self.a, self.old_a), (self.b, self.old_b))
        (self.b / "tracked").write_text("dirty")
        self.assertIn("local changes", self.command("seek", both, code=1))
        (self.b / "tracked").write_text("second")
        (self.b / ".git/MERGE_HEAD").write_text(self.old_b + "\n")
        self.assertIn("operation in progress", self.command("seek", both, code=1))
        self.checkout(self.a, self.new_a, "main")
        self.assertFalse(self.state.exists())

    def test_restore_protects_detached_work_and_moved_branch(self):
        self.git(self.b, "switch", "--detach", self.new_b)
        self.git(self.b, "commit", "--allow-empty", "-qm", "original detached work")
        detached = self.git(self.b, "rev-parse", "HEAD")
        self.command("seek", self.snapshot((self.a, self.old_a), (self.b, self.old_b)))
        self.git(self.a, "branch", "-f", "main", self.old_a)
        self.git(self.a, "commit", "--allow-empty", "-qm", "experiment")
        self.assertIn("differs", self.command("status", code=1))
        output = self.command("restore", code=1)
        self.assertIn("moved", output)
        self.assertIn("git switch -c my-experiment", output)
        self.checkout(self.b, detached)
        self.assertTrue(self.state.exists())
        self.git(self.a, "switch", "-c", "my-experiment")
        (self.a / "tracked").write_text("staged experiment")
        self.git(self.a, "add", "tracked")
        self.assertIn("local changes", self.command("restore", code=1))
        self.git(self.a, "commit", "-qm", "save staged experiment")
        experiment = self.git(self.a, "rev-parse", "HEAD")
        self.command("restore")
        self.checkout(self.a, self.old_a, "main")
        self.assertEqual(experiment, self.git(self.a, "rev-parse", "my-experiment"))

    def test_seek_and_restore_leave_untracked_files_in_place(self):
        scratch = self.a / "scratch notes"
        scratch.write_text("keep these notes")
        snapshot = self.snapshot((self.a, self.old_a))
        self.assertIn("dirty", self.command("read"))
        self.command("seek", snapshot)
        self.checkout(self.a, self.old_a)
        self.assertIn("dirty", self.command("status"))
        self.assertEqual("keep these notes", scratch.read_text())
        self.command("restore")
        self.checkout(self.a, self.new_a, "main")
        self.assertEqual("keep these notes", scratch.read_text())

    def test_seek_and_restore_refuse_untracked_and_ignored_collisions(self):
        collision = self.a / "collision file"
        collision.write_text("tracked content")
        self.git(self.a, "add", collision.name)
        self.git(self.a, "commit", "-qm", "track the collision path")
        destination = self.git(self.a, "rev-parse", "HEAD")
        self.git(self.a, "switch", "-c", "before-collision", self.old_a)
        collision.write_text("local content")
        snapshot = self.snapshot((self.a, destination))
        for ignored in (False, True):
            if ignored:
                (self.a / ".git/info/exclude").write_text("collision file\n")
            with self.subTest(operation="seek", ignored=ignored):
                self.assertIn(collision.name, self.command("seek", snapshot, code=1))
                self.checkout(self.a, self.old_a, "before-collision")
                self.assertEqual("local content", collision.read_text())
                # Git can report an ignored collision at switch time, after journaling.
                self.command("restore")
                self.assertFalse(self.state.exists())

        collision.unlink()
        self.git(self.a, "switch", "main")
        self.command("seek", self.snapshot((self.a, self.old_a)))
        collision.write_text("local content")
        for ignored in (True, False):
            if not ignored:
                (self.a / ".git/info/exclude").write_text("")
            with self.subTest(operation="restore", ignored=ignored):
                self.assertIn(collision.name, self.command("restore", code=1))
                self.checkout(self.a, self.old_a)
                self.assertTrue(self.state.exists())
                self.assertEqual("local content", collision.read_text())
        collision.unlink()
        self.command("restore")
        self.checkout(self.a, destination, "main")

    def test_restore_missing_branch_and_repository(self):
        self.command("seek", self.snapshot((self.a, self.old_a), (self.b, self.old_b)))
        self.git(self.a, "branch", "-D", "main")
        moved = self.sandbox / "Moved repo"
        self.b.rename(moved)
        self.assertIn("missing checkout", self.command("status", code=1))
        output = self.command("restore", code=1)
        self.assertIn("original branch main is missing", output)
        self.assertIn("missing checkout", output)
        self.assertTrue(self.state.exists())
        moved.rename(self.b)
        self.git(self.a, "branch", "main", self.new_a)
        self.command("restore")
        self.checkout(self.a, self.new_a, "main")
        self.checkout(self.b, self.new_b, "main")

    def test_interrupted_seek_and_restore_resume(self):
        both = self.snapshot((self.a, self.old_a), (self.b, self.old_b))
        original_switch = seek.Repository.switch

        def interrupted(repo, branch, commit):
            original_switch(repo, branch, commit)
            raise KeyboardInterrupt

        with patch.object(seek.Repository, "switch", interrupted):
            self.assertEqual(130, seek.main(str(self.root), ["seek", str(both)]))
        self.checkout(self.a, self.old_a)
        self.checkout(self.b, self.new_b, "main")
        self.assertIn("incomplete or interrupted", self.command("status", code=1))
        self.command("seek", both)
        with patch.object(seek.Repository, "switch", interrupted):
            self.assertEqual(130, seek.main(str(self.root), ["restore"]))
        self.checkout(self.a, self.new_a, "main")
        self.checkout(self.b, self.old_b)
        self.assertIn("incomplete or interrupted", self.command("status", code=1))
        self.command("restore")
        self.checkout(self.b, self.new_b, "main")
        self.assertFalse(self.state.exists())

    def test_manual_recovery_without_tooling(self):
        self.git(self.b, "switch", "--detach", self.new_b)
        self.command("seek", self.snapshot((self.a, self.old_a), (self.b, self.old_b)))
        self.git(self.b, "commit", "--allow-empty", "-qm", "experiment")
        experiment = self.git(self.b, "rev-parse", "HEAD")
        shutil.rmtree(self.bin)
        entries = json.loads(self.state.read_text())["repositories"]
        for entry in entries:
            repo = self.root / entry["path"]
            for inspection in (("status",), ("branch", "--show-current"), ("rev-parse", "HEAD"),
                               ("log", "--oneline", "-5")):
                self.git(repo, *inspection)
            if entry["branch"]:
                self.git(repo, "switch", entry["branch"])
            else:
                self.git(repo, "switch", "-c", "recovered-experiment")
                self.git(repo, "switch", "--detach", entry["commit"])
        self.checkout(self.a, self.new_a, "main")
        self.checkout(self.b, self.new_b)
        self.assertEqual(experiment, self.git(self.b, "rev-parse", "recovered-experiment"))
        backup = self.state.with_suffix(".recovered.json")
        self.state.rename(backup)
        self.assertFalse(self.state.exists())
        self.assertTrue(backup.is_file())

    @unittest.skipUnless(shutil.which("gcc") and os.name != "nt", "Linux GCC fixture")
    def test_historical_reconfigure_guards_and_package(self):
        shared = self.root / "JWCEssentials"
        shared.mkdir()
        archive = subprocess.check_output(
            ["git", "-C", ROOT, "archive", "8ce06f45846aeb49409a7251bb374d1a73576f4b",
             "Bash", "Dev", "Tools", "configure.sh", "include", "cygpath.sh.linux"])
        subprocess.run(["tar", "-xf", "-"], cwd=shared, input=archive, check=True)
        self.git(shared, "init", "-q", "-b", "main")
        # Reconstruct installation from before seek using real historical scripts.
        self.git(shared, "add", ".")
        self.git(shared, "commit", "-qm", "historical tools")
        historical = self.git(shared, "rev-parse", "HEAD")
        for script in ("newage_seek.sh", "newage_seek.py", "newage_all_configure.sh",
                       "newage_panic.sh", "in_this_context_Package.sh.src"):
            shutil.copy2(ROOT / "Bash" / script, shared / "Bash")
        self.git(shared, "add", "Bash")
        self.git(shared, "commit", "-qm", "tools with seek")
        self.inventory.write_text("JWCEssentials\n")
        self.invoke(["bash", shared / "configure.sh", "--newage", self.root])
        snapshot = self.snapshot((shared, historical))
        self.command("seek", snapshot)
        self.assertFalse((shared / "Bash/newage_seek.py").exists())
        self.invoke(["bash", self.bin / "newage_all_configure.sh"])
        self.assertIn("Active snapshot", self.command("status"))
        for script in ("newage_refresh.sh", "newage_panic.sh"):
            output = self.invoke(["bash", self.bin / script, "--dry-run"], code=1)
            self.assertIn("active seek session", output)
        self.command("restore")
        self.invoke(["bash", self.bin / "newage_all_configure.sh"])

        hook = self.a / "Dev/build_native.sh"
        hook.parent.mkdir()
        have_cmake = shutil.which("cmake") and shutil.which("ctest")
        have_dotnet = shutil.which("dotnet") and "10.0." in self.invoke(["dotnet", "--list-sdks"])
        (self.a / ".gitignore").write_text("/build/\n/bin/\n/obj/\n")
        hook.write_text("""#!/usr/bin/env bash
set -euo pipefail
lane="$NewAge/bin/$NewAge_Config/$NewAge_Lane"
mkdir -p "$lane"
printf 'int main(void) { return 0; }\\n' | gcc -x c - -o "$lane/guest-probe"
""")
        if have_cmake:
            hook.write_text("""#!/usr/bin/env bash
set -euo pipefail
. "$NewAge/JWCEssentials/Dev/NewAge.dev.sh"
newage_native_build_directory .
""")
            (hook.parent / "native-test-roots.lst").write_text(".\n")
            (self.a / "probe.c").write_text("int main(void) { return 0; }\n")
            (self.a / "CMakeLists.txt").write_text("""cmake_minimum_required(VERSION 3.25)
project(SeekProbe C)
include(CTest)
include("$ENV{NewAge}/include/JWCEssentials/JWCEssentials.cmake")
add_executable(guest-probe probe.c)
newage_native_bin_path_for_target(guest-probe lane)
set_target_properties(guest-probe PROPERTIES RUNTIME_OUTPUT_DIRECTORY "${lane}")
add_test(NAME seek-probe COMMAND guest-probe)
""")
        if have_dotnet:
            managed_hook = hook.with_name("build_managed.sh")
            managed_hook.write_text("""#!/usr/bin/env bash
set -euo pipefail
. "$NewAge/JWCEssentials/Dev/NewAge.dev.sh"
newage_managed_build_directory .
""")
            managed_hook.chmod(0o755)
            (self.a / "Probe.csproj").write_text("""
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
</Project>
""")
            (self.a / "Program.cs").write_text("return 0;\n")
            (self.a / "managed-tests.json").write_text(json.dumps({
                "version": 1, "tests": [{"id": "managed-probe", "project": "Probe.csproj",
                                        "runner": "dotnet-run"}]}))
        hook.chmod(0o755)
        self.git(self.a, "add", ".")
        self.git(self.a, "commit", "-qm", "native build hook")
        self.inventory.write_text(f"{self.a.name}\n")
        self.command("seek", self.snapshot((self.a, self.git(self.a, "rev-parse", "HEAD"))))
        self.invoke(["bash", self.bin / "newage_all_configure.sh"])
        env = {**self.env, "PATH": f"{self.bin}{os.pathsep}{self.env['PATH']}"}
        self.invoke(["bash", self.bin / "newage_all_build_coordinated.sh", "Release"], env=env)
        if have_cmake or have_dotnet:
            output = self.invoke(["bash", self.bin / "newage_test_invoke.sh", "coordinated",
                                  "all", "Release"], env=env)
            if have_cmake:
                self.assertIn("seek-probe", output)
            if have_dotnet:
                self.assertIn("managed-probe", output)
        package = self.sandbox / "Collected package"
        foreign = self.root / "lib/Release/Windows/AMD64/msvc"
        foreign.mkdir(parents=True)
        (foreign / "fixture.dll").write_text("foreign lane marker")
        self.invoke(["bash", self.bin / "newage_collect.sh", "--clone", self.root, package, "Release"])
        wrapper = package / "in_this_context.sh"
        output = self.invoke(["bash", wrapper, "status"])
        self.assertIn("Collected package", output)
        self.assertIn("lib/Release/Windows/AMD64/msvc", output)
        self.assertIn("bin/Release/Linux", output)
        self.invoke(["bash", wrapper, "Release", "--", "guest-probe"])
        if have_dotnet:
            self.invoke(["bash", wrapper, "Release", "--", "dotnet",
                         f"{self.a.name}/bin/Release/net10.0/Probe.dll"], env=env)
        self.command("restore")


if __name__ == "__main__":
    unittest.main()
