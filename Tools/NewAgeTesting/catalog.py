"""Discover and run NewAge test registrations. The CLI emits schema-versioned JSON."""
import argparse
import json
import os
from pathlib import Path
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET


def process(argv, cwd, env=None, *, stream=False):
    start = time.monotonic()
    options = ({"creationflags": subprocess.CREATE_NEW_PROCESS_GROUP}
               if os.name == "nt" else {"start_new_session": True})
    output = None if stream else subprocess.PIPE
    try:
        child = subprocess.Popen(argv, cwd=cwd, env=env, stdout=output, stderr=output,
                                 text=True, encoding="utf-8", errors="replace", **options)
    except OSError as error:
        return dict(exitCode=None, durationSeconds=0, stdout="", stderr=str(error))
    try:
        stdout, stderr = child.communicate()
    except KeyboardInterrupt:
        if os.name == "nt":
            subprocess.run(["taskkill", "/F", "/T", "/PID", str(child.pid)],
                           capture_output=True, check=False)
            if child.poll() is None:
                child.kill()
        else:
            try:
                os.killpg(child.pid, signal.SIGKILL)
            except ProcessLookupError:
                pass
        child.communicate()
        raise
    return dict(exitCode=child.returncode, durationSeconds=round(time.monotonic() - start, 3),
                stdout=stdout or "", stderr=stderr or "")


def descriptor(identity, runner, configuration, labels, reason=None):
    return dict(id=identity, runner=runner, configuration=configuration, labels=labels,
                readiness="unavailable" if reason else "ready", reason=reason)


def native(repo, config, roots, errors):
    tests = []
    for root, directory in zip(roots[::2], roots[1::2]):
        build = Path(directory)
        marker = build / ".newage-configured"
        ctest_file = build / "CTestTestfile.cmake"
        if not marker.is_file():
            errors.append(f"{root}: configure this NewAge build lane first ({build})")
            continue
        # Files generated during CMake's generation step precede the successful
        # configure marker. Always discover freshly through CTest.
        stamp = marker.stat().st_mtime_ns
        source = repo / root
        inputs = [source / "CMakeLists.txt",
                  Path(__file__).resolve().parents[2] / "include/JWCEssentials/JWCEssentials.cmake"]
        tracked = subprocess.run(["git", "ls-files", "-z"], cwd=source, capture_output=True)
        if tracked.returncode == 0:
            inputs.extend(source / os.fsdecode(name) for name in tracked.stdout.split(b"\0")
                          if name.endswith((b"CMakeLists.txt", b".cmake", b".cmake.in")))
        if (not ctest_file.is_file() or any(not p.is_file() or p.stat().st_mtime_ns > stamp
                                            for p in inputs)):
            errors.append(f"{root}: native inventory is stale or missing; reconfigure {build}")
            continue
        cache = build / "CMakeCache.txt"
        if not cache.is_file() or any(p.stat().st_mtime_ns > stamp for p in (cache, ctest_file)):
            errors.append(f"{root}: native configuration changed outside the NewAge build entry point")
            continue
        command = ["ctest", "--test-dir", str(build), "-C", config]
        result = process(command + ["--show-only=json-v1"], repo)
        if result["exitCode"] != 0:
            errors.append(f"{root}: CTest discovery failed: {result['stderr'].strip()}")
            continue
        for item in json.loads(result["stdout"])["tests"]:
            props = {p["name"]: p["value"] for p in item["properties"]}
            name = item["name"]
            executable = item.get("command", [])
            reason = None
            labels = props.get("LABELS", [])
            required = [label.split(":", 1)[1] for label in labels if label.startswith("requires-env:")]
            if props.get("DISABLED"):
                reason = "Disabled by CTest"
            elif missing := [name for name in required if not os.environ.get(name)]:
                reason = f"Missing environment variables: {', '.join(missing)}"
            elif not executable or not Path(executable[0]).is_file():
                reason = "Build this test executable in the selected lane"
            tests.append(dict(descriptor(f"native:{root}:{name}", "ctest", config,
                                         labels, reason),
                              name=name, root=root, directory=str(build),
                              depends=props.get("DEPENDS", [])))
    if not tests and not errors:
        errors.append("Native test inventory is empty")
    return tests


def relative_project(repo, value):
    if not isinstance(value, str):
        raise ValueError("Expected a repository-relative project path")
    path = Path(value)
    if path.is_absolute() or ".." in path.parts or path.suffix != ".csproj":
        raise ValueError(f"Invalid project path: {value}")
    resolved = (repo / path).resolve()
    if not resolved.is_relative_to(repo):
        raise ValueError(f"Project escapes the repository: {value}")
    if not resolved.is_file():
        raise ValueError(f"Missing project: {value}")
    return resolved


def strings(value, name):
    if not isinstance(value, list) or any(not isinstance(item, str) or not item for item in value):
        raise ValueError(f"{name} must be an array of nonempty strings")
    return value


def managed(repo, config, errors):
    manifest = json.loads((repo / "managed-tests.json").read_text(encoding="utf-8"))
    if (not isinstance(manifest, dict) or type(manifest.get("version")) is not int
            or manifest["version"] != 1 or not isinstance(manifest.get("tests"), list)):
        raise ValueError("Expected managed manifest version 1 and a tests array")
    exclusions = manifest.get("exclusions", {})
    if not isinstance(exclusions, dict):
        raise ValueError("exclusions must map project paths to reasons")
    known = set()
    for path, reason in exclusions.items():
        if not isinstance(reason, str) or not reason.strip():
            raise ValueError(f"Exclusion requires a reason: {path}")
        known.add(relative_project(repo, path))
    tests, identities = [], set()
    for entry in manifest["tests"]:
        if not isinstance(entry, dict) or set(entry) - {
            "id", "project", "runner", "configuration", "framework", "args",
            "labels", "platforms", "requiresEnvironment"
        }:
            raise ValueError(f"Invalid managed registration: {entry}")
        identity = entry.get("id")
        if not isinstance(identity, str) or not re.fullmatch(r"[A-Za-z0-9_.-]+", identity):
            raise ValueError(f"Invalid managed test identity: {identity}")
        path = relative_project(repo, entry.get("project"))
        if identity in identities or path in known:
            raise ValueError(f"Duplicate identity or project registration: {identity}, {path}")
        identities.add(identity)
        known.add(path)
        runner = entry.get("runner", "dotnet-test")
        if runner not in ("dotnet-test", "dotnet-run"):
            raise ValueError(f"Unsupported managed runner: {runner}")
        selected_config = entry.get("configuration", config)
        framework = entry.get("framework")
        for field, value in (("configuration", selected_config), ("framework", framework)):
            if (field in entry or field == "configuration") and (not isinstance(value, str) or not value):
                raise ValueError(f"{field} must be a nonempty string")
        platforms = strings(entry.get("platforms", []), "platforms")
        required = strings(entry.get("requiresEnvironment", []), "requiresEnvironment")
        reason = None
        if platforms and sys.platform not in platforms:
            reason = f"Supported platforms: {', '.join(platforms)}"
        elif missing := [name for name in required if not os.environ.get(name)]:
            reason = f"Missing environment variables: {', '.join(missing)}"
        elif not shutil.which("dotnet"):
            reason = "dotnet is not on PATH"
        tests.append(dict(descriptor(f"managed:{identity}", runner, selected_config,
                                     strings(entry.get("labels", []), "labels"), reason),
                          project=path.relative_to(repo).as_posix(), framework=framework,
                          args=strings(entry.get("args", []), "args")))
    # Detect conventional test SDK declarations, including SDK-style packages.
    paths = subprocess.run(["git", "ls-files", "-z", "--cached", "--others",
                            "--exclude-standard", "*.csproj"],
                           cwd=repo, check=True, capture_output=True).stdout.split(b"\0")
    for name in sorted(set(paths) - {b""}):
        path = repo / os.fsdecode(name)
        if path.resolve() in known or not path.is_file():
            continue
        project = ET.parse(path).getroot()
        if any((node.tag.split("}")[-1] == "IsTestProject" and (node.text or "").strip().lower() == "true")
               or node.get("Include", "").lower() in ("microsoft.net.test.sdk", "xunit.v3")
               or "microsoft.net.sdk.test" in node.get("Sdk", "").lower()
               for node in project.iter()):
            errors.append(f"Unregistered managed test project: {path.relative_to(repo)}")
    if not tests:
        errors.append("Managed test inventory is empty")
    return tests


def native_results(repo, group):
    first = group[0]
    names = {test["name"] for test in group}
    # CTest uses a POSIX-style regex. Escape only regex metacharacters.
    pattern = "^(" + "|".join(re.sub(r"([.\[\]\\^$*+?(){}|])", r"\\\1", n)
                             for n in sorted(names)) + ")$"
    with tempfile.TemporaryDirectory() as tmp:
        report = Path(tmp) / "ctest.xml"
        batch = process(["ctest", "--test-dir", first["directory"], "-C", first["configuration"],
                         "--no-tests=error", "--output-on-failure", "--output-junit", str(report), "-R", pattern], repo)
        cases = ET.parse(report).getroot().iter("testcase") if report.is_file() else []
        states = {}
        for case in cases:
            if case.find("skipped") is not None:
                status = "skipped" if case.get("status") != "disabled" else "not-run"
            elif case.find("failure") is not None or case.find("error") is not None:
                status = "failed"
            else:
                status = "passed"
            states[case.get("name")] = dict(status=status, durationSeconds=float(case.get("time", "0")))
    results = [dict(id=test["id"], **states.get(test["name"], {"status": "not-run"}))
               for test in group]
    return results, dict(ids=[test["id"] for test in group], **batch)


def managed_result(repo, test, *, stream=False, build=False):
    run = test["runner"] == "dotnet-run"
    project = str(repo / test["project"])
    argv = ["dotnet", "run", "--project", project] if run else ["dotnet", "test", project]
    configuration = test["configuration"]
    argv += ["--configuration", configuration]
    if not build:
        argv.append("--no-build")
    env = dict(os.environ, NewAge_Config=configuration)
    active = os.environ.get("NewAge_Config")
    lane = os.environ.get("NewAge_Lane")
    workspace = os.environ.get("NewAge")
    if workspace and active and lane and active != configuration:
        # The repository front door already puts the active lane first.
        # Replace those entries for a project with a configuration override.
        paths = ("PATH",) if os.name == "nt" else ("PATH", "LD_LIBRARY_PATH")
        for variable in paths:
            parts = env.get(variable, "").split(os.pathsep)
            for index, part in enumerate(parts):
                for pool in ("bin", "lib"):
                    previous = Path(workspace, pool, active, lane)
                    if Path(part) == previous:
                        parts[index] = str(Path(workspace, pool, configuration, lane))
            env[variable] = os.pathsep.join(parts)
    if test["framework"]:
        argv += ["--framework", test["framework"]]
    if run and test["args"]:
        argv += ["--"]
    with tempfile.TemporaryDirectory() as tmp:
        if not run:
            argv += ["--logger", "trx", "--results-directory", tmp]
        execution = process(argv + test["args"], repo, env, stream=stream)
        status = {0: "passed", None: "unavailable"}.get(execution["exitCode"], "failed")
        if status == "passed" and not run:
            counters = [counter for report in Path(tmp).glob("*.trx")
                        for counter in ET.parse(report).getroot().iterfind(".//{*}Counters")]
            if not counters or not any(int(c.get("total", "0")) for c in counters):
                status = "not-run"
            elif not any(int(c.get("executed", "0")) for c in counters):
                status = "skipped"
        if status == "not-run":
            execution["stderr"] += "\nNo test results were reported by VSTest.\n"
    return (dict(id=test["id"], status=status, durationSeconds=execution["durationSeconds"]),
            dict(ids=[test["id"]], **execution))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("runner", choices=["native", "managed"])
    parser.add_argument("repo", type=Path)
    parser.add_argument("configuration")
    parser.add_argument("--root", nargs=2, action="append", default=[], metavar=("ROOT", "BUILD"))
    parser.add_argument("--list", action="store_true")
    parser.add_argument("--json", action="store_true")
    parser.add_argument("--include-interactive", action="store_true")
    parser.add_argument("--build", action="store_true", help="Build managed test projects before running")
    parser.add_argument("--select", action="append", default=[], metavar="ID")
    args = parser.parse_args()
    if args.build and args.runner != "managed":
        parser.error("--build requires the managed runner")
    repo = args.repo.resolve()
    errors, tests, results, executions = [], [], [], []
    cancelled = False
    try:
        tests = (native(repo, args.configuration, sum(args.root, []), errors)
                 if args.runner == "native" else managed(repo, args.configuration, errors))
        selected = set(args.select)
        unknown = selected - {test["id"] for test in tests}
        if unknown:
            errors.append("Unknown test identities: " + ", ".join(sorted(unknown)))
        if len({test["id"] for test in tests}) != len(tests):
            errors.append("Duplicate test identities")
        if not args.list and not errors:
            if selected and args.runner == "native":
                # CTest automatically includes fixtures. Include explicit ordering
                # dependencies in the same runner batch as their dependents.
                entries = {test["id"]: test for test in tests}
                pending = list(selected)
                while pending:
                    test = entries[pending.pop()]
                    for name in test["depends"]:
                        identity = f"native:{test['root']}:{name}"
                        if identity in entries and identity not in selected:
                            selected.add(identity)
                            pending.append(identity)
            groups = {}
            for test in tests:
                identity = test["id"]
                if (selected and identity not in selected) or (
                    "interactive" in test["labels"] and not args.include_interactive):
                    results.append(dict(id=identity, status="not-run"))
                elif test["readiness"] != "ready":
                    results.append(dict(id=identity, status="unavailable"))
                elif args.runner == "native":
                    groups.setdefault(test["root"], []).append(test)
                else:
                    if not args.json:
                        print(f"[test] {identity} ({test['configuration']})", flush=True)
                    result, execution = managed_result(repo, test, stream=not args.json, build=args.build)
                    results.append(result)
                    executions.append(execution)
            for group in groups.values():
                batch_results, execution = native_results(repo, group)
                results.extend(batch_results)
                executions.append(execution)
    except KeyboardInterrupt:
        cancelled = True
        errors.append("Cancelled")
    except (OSError, ValueError, KeyError, subprocess.SubprocessError, ET.ParseError) as error:
        errors.append(str(error))
    if not args.list:
        completed = {result["id"] for result in results}
        results.extend(dict(id=test["id"], status="not-run") for test in tests
                       if test["id"] not in completed)
    if args.json:
        print(json.dumps(dict(version=1, tests=tests, results=results, executions=executions,
                              errors=errors), ensure_ascii=True, indent=2))
    else:
        for execution in executions:
            print(execution["stdout"], end="")
            print(execution["stderr"], end="", file=sys.stderr)
        statuses = {result["id"]: result["status"] for result in results}
        for test in tests:
            status = statuses.get(test["id"], test["readiness"])
            suffix = f" ({test['reason']})" if test["reason"] else ""
            print(f"{test['id']}  {status}{suffix}")
        for error in errors:
            print(error, file=sys.stderr)
    if cancelled:
        return 130
    return int(bool(errors or any(x["exitCode"] != 0 for x in executions)
                    or any(r["status"] == "unavailable" for r in results)
                    or any(r["status"] == "not-run" and "durationSeconds" in r for r in results)))


if __name__ == "__main__":
    sys.exit(main())
