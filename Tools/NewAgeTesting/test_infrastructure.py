"""Focused integration tests using throwaway CMake builds and Git repositories."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from unittest.mock import patch
import tempfile
import unittest

sys.dont_write_bytecode = True
import catalog


ROOT = Path(__file__).resolve().parents[2]


class InfrastructureTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory(prefix="newage tests ")
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)

    @unittest.skipUnless(shutil.which("cmake") and shutil.which("ctest"), "CMake/CTest required")
    def test_native_discovery_and_execution(self):
        source = self.root / "source"
        child = source / "child"
        child.mkdir(parents=True)
        build = self.root / "Debug build"
        (source / "test.c").write_text(
            '#include <string.h>\nint main(int argc, char **argv) {\n'
            '  if (argc != 3 || strcmp(argv[1], "two words")) return 1;\n'
            '  if (!strcmp(argv[2], "skip")) return 77;\n'
            '  if (!strcmp(argv[2], "fail")) return 4;\n'
            '  if (!strcmp(argv[2], "timeout")) for (;;) {}\n'
            '  return strcmp(argv[2], argv[0]);\n}\n', encoding="utf-8")
        (source / "CMakeLists.txt").write_text(f'''
cmake_minimum_required(VERSION 3.25)
project(TestCatalog C)
include(CTest)
include("{ROOT.as_posix()}/include/JWCEssentials/JWCEssentials.cmake")
add_executable(probe test.c)
register_native_test(NAME successful TARGET probe ARGS "two words" "$<TARGET_FILE:probe>")
register_native_test(NAME failed TARGET probe ARGS "two words" fail)
register_native_test(NAME timed_out TARGET probe ARGS "two words" timeout TIMEOUT 1)
add_subdirectory(child)
''', encoding="utf-8")
        child_list = child / "CMakeLists.txt"
        child_list.write_text('''
register_native_test(NAME skipped TARGET probe ARGS "two words" skip SKIP_RETURN_CODE 77)
register_native_test(NAME desktop TARGET probe INTERACTIVE REQUIRES_ENVIRONMENT NEWAGE_TEST_NONEXISTENT)
''', encoding="utf-8")
        self.git(source, "init", "-q")
        self.git(source, "add", ".")
        subprocess.run(["cmake", "-S", source, "-B", build, "-DCMAKE_BUILD_TYPE=Debug"],
                       check=True, capture_output=True)
        marker = build / ".newage-configured"
        marker.touch()
        errors = []
        tests = catalog.native(source, "Debug", [".", str(build)], errors)
        self.assertEqual(errors, [])
        self.assertTrue(all(test["readiness"] == "unavailable" for test in tests))
        subprocess.run(["cmake", "--build", build, "--config", "Debug"],
                       check=True, capture_output=True)
        tests = catalog.native(source, "Debug", [".", str(build)], errors)
        self.assertEqual(errors, [])
        desktop = next(test for test in tests if test["name"] == "desktop")
        self.assertIn("interactive", desktop["labels"])
        self.assertEqual(desktop["readiness"], "unavailable")
        results, execution = catalog.native_results(source, [t for t in tests if t != desktop])
        self.assertEqual({r["id"].split(":")[-1]: r["status"] for r in results},
                         {"successful": "passed", "failed": "failed", "skipped": "skipped",
                          "timed_out": "failed"})
        self.assertNotEqual(execution["exitCode"], 0)
        child_list.write_text("", encoding="utf-8")
        self.assertEqual(catalog.native(source, "Debug", [".", str(build)], errors), [])
        self.assertIn("stale", errors[-1])
        subprocess.run(["cmake", "-S", source, "-B", build, "-DCMAKE_BUILD_TYPE=Debug"],
                       check=True, capture_output=True)
        marker.touch()
        errors.clear()
        self.assertEqual({t["name"] for t in catalog.native(source, "Debug", [".", str(build)], errors)},
                         {"successful", "failed", "timed_out"})
        marker.unlink()
        child_list.write_text("invalid_cmake_command()\n", encoding="utf-8")
        failed = subprocess.run(["cmake", "-S", source, "-B", build], capture_output=True)
        self.assertNotEqual(failed.returncode, 0)
        self.assertEqual(catalog.native(source, "Debug", [".", str(build)], errors), [])

    def test_managed_validation(self):
        self.git(self.root, "init", "-q")
        project = self.root / "test project.csproj"
        project.write_text('<Project><PropertyGroup><IsTestProject>true</IsTestProject>'
                           '</PropertyGroup></Project>', encoding="utf-8")
        manifest = self.root / "managed-tests.json"
        entry = dict(id="example", project=project.name, framework="net10.0")
        manifest.write_text(json.dumps(dict(version=1, tests=[entry])), encoding="utf-8")
        errors = []
        tests = catalog.managed(self.root, "Release", errors)
        self.assertEqual(errors, [])
        self.assertEqual((tests[0]["id"], tests[0]["framework"], tests[0]["configuration"]),
                         ("managed:example", "net10.0", "Release"))
        manifest.write_text(json.dumps(dict(version=1, tests=[entry, entry])), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            catalog.managed(self.root, "Debug", [])
        project.rename(project.with_name("renamed.csproj"))
        with self.assertRaisesRegex(ValueError, "Missing project"):
            catalog.managed(self.root, "Debug", [])
        manifest.write_text("{invalid", encoding="utf-8")
        with self.assertRaises(json.JSONDecodeError):
            catalog.managed(self.root, "Debug", [])

    @unittest.skipIf(os.name == "nt", "POSIX mock dotnet fixture")
    def test_managed_execution(self):
        dotnet = self.root / "dotnet"
        trx = '<TestRun><ResultSummary><Counters total="1" executed="1" /></ResultSummary></TestRun>'
        dotnet.write_text(
            '#!/usr/bin/env python3\n'
            'import os, pathlib, sys\n'
            'args = sys.argv[1:]\n'
            'assert args[:2] == ["test", str(pathlib.Path.cwd() / "test project.csproj")]\n'
            'assert args[args.index("--configuration") + 1] == "Release"\n'
            'assert args[args.index("--framework") + 1] == "net10.0"\n'
            'assert os.environ["NewAge_Config"] == "Release"\n'
            'assert "/lib/Release/" in os.environ["LD_LIBRARY_PATH"]\n'
            'assert ("--no-build" in args) == ("--expect-build" not in args)\n'
            'if "--force-failure" in args: sys.exit(9)\n'
            'output = pathlib.Path(args[args.index("--results-directory") + 1]) / "test.trx"\n'
            f'output.write_text({trx!r})\n', encoding="utf-8")
        dotnet.chmod(0o755)
        lane = "Linux/x86_64/gcc"
        test = dict(id="managed:example", project="test project.csproj", runner="dotnet-test",
                    configuration="Release", framework="net10.0", args=[])
        with patch.dict(os.environ, dict(NewAge=str(self.root), NewAge_Config="Debug",
                                         NewAge_Lane=lane, PATH=f"{self.root}:{os.environ['PATH']}",
                                         LD_LIBRARY_PATH=str(self.root / "lib" / "Debug" / lane))):
            result, execution = catalog.managed_result(self.root, test)
            self.assertEqual(result["status"], "passed", execution["stderr"])
            result, execution = catalog.managed_result(self.root, dict(test, args=["--expect-build"]),
                                                       build=True)
            self.assertEqual(result["status"], "passed", execution["stderr"])
            result, execution = catalog.managed_result(self.root, dict(test, args=["--force-failure"]))
            self.assertEqual(result["status"], "failed")
            self.assertEqual(execution["exitCode"], 9)

    @staticmethod
    def git(repo, *args):
        return subprocess.check_output(["git", "-C", repo, "-c", "user.name=Test",
                                        "-c", "user.email=test@example.com", *args],
                                       text=True, stderr=subprocess.PIPE).strip()

    @unittest.skipIf(os.name == "nt", "POSIX shell fixture")
    def test_workspace_synchronization(self):
        seed = self.root / "seed"
        seed.mkdir()
        self.git(seed, "init", "-q", "-b", "main")
        (seed / "tracked").write_text("original", encoding="utf-8")
        (seed / "staged").write_text("original", encoding="utf-8")
        self.git(seed, "add", ".")
        self.git(seed, "commit", "-qm", "initial")
        workspace = self.root / "workspace folder"
        source_tools = workspace / "JWCEssentials" / "Bash"
        source_tools.mkdir(parents=True)
        shutil.copy2(ROOT / "Bash/newage_dep_sort.sh", source_tools)
        install = workspace / "bin"
        install.mkdir()
        config = source_tools / "newage_all_configure.sh"
        config.write_text('echo configured\n', encoding="utf-8")
        build = install / "newage_all_build_coordinated.sh"
        build.write_text('printf "built %s\\n" "$*"\n', encoding="utf-8")
        repo = workspace / "repo with space"
        self.git(workspace, "clone", "-q", str(seed), str(repo))
        (workspace / "NewAgeRepo.lst").write_text(f"{repo.name}|unused|main\n", encoding="utf-8")

        def panic(*args):
            return subprocess.run(["bash", ROOT / "Bash/newage_panic.sh", *args],
                                  stdin=subprocess.DEVNULL, capture_output=True, text=True,
                                  env=dict(os.environ, NewAge=str(workspace)))

        before = self.git(repo, "rev-parse", "HEAD")
        self.git(seed, "commit", "--allow-empty", "-qm", "upstream")
        self.assertEqual(panic("--dry-run").returncode, 0)
        self.assertEqual(self.git(repo, "rev-parse", "HEAD"), before)
        result = panic("Release", "--fresh")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("built Release --fresh", result.stdout)
        self.assertEqual(self.git(repo, "rev-parse", "HEAD"), self.git(seed, "rev-parse", "HEAD"))
        (repo / "tracked").write_text("unstaged", encoding="utf-8")
        (repo / "staged").write_text("staged", encoding="utf-8")
        self.git(repo, "add", "staged")
        (repo / "untracked").write_text("local notes", encoding="utf-8")
        (seed / "incoming").write_text("upstream", encoding="utf-8")
        self.git(seed, "add", "incoming")
        self.git(seed, "commit", "-qm", "compatible upstream update")
        result = subprocess.run(["bash", ROOT / "Bash/newage_refresh.sh"],
                                stdin=subprocess.DEVNULL, capture_output=True, text=True,
                                env=dict(os.environ, NewAge=str(workspace)))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertNotIn("configured", result.stdout)
        self.assertNotIn("built", result.stdout)
        self.assertEqual(self.git(repo, "rev-parse", "HEAD"), self.git(seed, "rev-parse", "HEAD"))
        self.assertEqual(self.git(repo, "status", "--porcelain"), "M  staged\n M tracked\n?? untracked")
        (seed / "tracked").write_text("incoming collision", encoding="utf-8")
        self.git(seed, "add", "tracked")
        self.git(seed, "commit", "-qm", "overlapping upstream update")
        prior_head = self.git(repo, "rev-parse", "HEAD")
        result = panic()
        self.assertIn("Fast-forward would conflict with local state", result.stderr)
        self.assertNotIn("configured", result.stdout)
        self.assertEqual(self.git(repo, "rev-parse", "HEAD"), prior_head)
        self.assertEqual((repo / "tracked").read_text(encoding="utf-8"), "unstaged")
        self.git(repo, "restore", "tracked")
        self.git(repo, "restore", "--staged", "--worktree", "staged")
        (repo / "untracked").unlink()
        self.assertEqual(panic().returncode, 0)
        for name in ("untracked collision", "ignored collision"):
            (repo / name).write_text("local file", encoding="utf-8")
            if name.startswith("ignored"):
                (repo / ".git/info/exclude").write_text(f"{name}\n", encoding="utf-8")
            (seed / name).write_text("upstream file", encoding="utf-8")
            self.git(seed, "add", name)
            self.git(seed, "commit", "-qm", name)
            prior_head = self.git(repo, "rev-parse", "HEAD")
            result = panic()
            self.assertNotEqual(result.returncode, 0)
            self.assertIn(name, result.stderr)
            self.assertNotIn("configured", result.stdout)
            self.assertEqual(self.git(repo, "rev-parse", "HEAD"), prior_head)
            self.assertEqual((repo / name).read_text(encoding="utf-8"), "local file")
            (repo / name).unlink()
            self.assertEqual(panic().returncode, 0)
        config.write_text("exit 3\n", encoding="utf-8")
        result = panic()
        self.assertIn("Configuration failed", result.stderr)
        self.assertNotIn("built", result.stdout)
        self.git(repo, "switch", "-q", "-c", "feature")
        self.assertIn("Missing upstream", panic().stderr)
        self.git(repo, "branch", "--set-upstream-to=origin/main")
        self.assertIn("requires a terminal", panic().stderr)
        self.git(repo, "switch", "-q", "main")
        self.git(repo, "commit", "--allow-empty", "-qm", "local")
        local = self.git(repo, "rev-parse", "HEAD")
        self.assertIn("Preserving local commits", panic().stdout)
        self.assertEqual(self.git(repo, "rev-parse", "HEAD"), local)
        self.git(seed, "commit", "--allow-empty", "-qm", "diverged")
        self.assertIn("Diverged history", panic().stderr)

        other = workspace / "another repo"
        self.git(workspace, "clone", "-q", str(seed), str(other))
        (workspace / "NewAgeRepo.lst").write_text(f"{other.name}\n", encoding="utf-8")
        config.write_text("echo configured\n", encoding="utf-8")
        build.write_text("exit 4\n", encoding="utf-8")
        self.assertIn("Coordinated build failed", panic().stderr)
        self.git(other, "switch", "--detach", "-q")
        self.assertIn("Detached HEAD", panic().stderr)
        self.git(other, "switch", "-q", "main")
        (seed / "Dev").mkdir()
        (seed / "Dev/NewAgeDeps.lst").write_text("new missing dependency|unused|main\n", encoding="utf-8")
        self.git(seed, "add", ".")
        self.git(seed, "commit", "-qm", "declare dependency")
        result = panic()
        self.assertIn(f"Synchronized: {other}", result.stdout)
        self.assertIn("Missing repository: new missing dependency", result.stderr)
        self.assertNotIn("configured", result.stdout)


if __name__ == "__main__":
    unittest.main()
