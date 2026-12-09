#!/usr/bin/env bash
set -euo pipefail

usage() {
    cat <<'HELP'
Usage:
  newage_test_invoke.sh native|managed|coordinated REPO|all [Debug|Release] [OPTIONS]

Run or list registered tests. 'all' uses dependency order. 'coordinated'
runs native then managed tests for each repository.

Options:
  --list                  Discover tests without running them.
  --build                 Build managed projects before testing.
  --json                  Emit one JSON report for the dispatch.
  --select ID             Select a test ID in one repository and runner.
  --include-interactive   Allow registered interactive tests.
  -h, --help              Show this usage.

Examples:
  newage_test_invoke.sh coordinated all Debug
  newage_test_invoke.sh native CrystalCatalystLibrary Release --list
  newage_test_invoke.sh managed all --list --json
HELP
}

case "${1:-}" in -h|--help|help) usage; exit 0 ;; esac
if (($# < 2)); then usage >&2; exit 2; fi
mode="$1"
target="$2"
shift 2
case "$mode" in
    native|managed) runners=("$mode") ;;
    coordinated) runners=(native managed) ;;
    *) usage >&2; exit 2 ;;
esac

json=0
build=0
args=()
while (($#)); do
    case "$1" in
        -h|--help|help) usage; exit 0 ;;
        --json) json=1 ;;
        --build)
            [[ "$mode" != native ]] || { echo "--build requires managed or coordinated mode." >&2; exit 2; }
            build=1 ;;
        --list|--include-interactive|Debug|debug|Release|release) args+=("$1") ;;
        --select)
            if (($# < 2)) || [[ "$target" == all || "$mode" == coordinated || "$2" == -* ]]; then
                echo 'Specify a test ID with one repository and one runner.' >&2
                exit 2
            fi
            args+=("$1" "$2")
            shift ;;
        *) printf 'Unknown option: %s\n' "$1" >&2; usage >&2; exit 2 ;;
    esac
    shift
done

: "${NewAge:?Enter a configured NewAge workspace first}"
tools="$NewAge/bin"
. "$NewAge/JWCEssentials/Dev/NewAge.dev.sh"
repos=()
if [[ "$target" == all ]]; then
    records=$(bash "$tools/newage_dep_sort.sh") || exit 1
    while IFS='|' read -r repo _; do
        [[ -z "$repo" ]] || repos+=("$repo")
    done <<< "$records"
else
    repos=("$target")
fi

dispatch() {
    local repo path runner registration output status result=0 invoked=0
    local runner_args
    for repo in "${repos[@]}"; do
        path=$(newage_to_unix_path "$repo")
        [[ "$path" == /* ]] || path="$NewAge/$path"
        if [[ ! -d "$path" ]]; then
            printf '[test] Repository missing: %s\n' "$path" >&2
            result=1
            continue
        fi
        for runner in "${runners[@]}"; do
            case "$runner" in
                native) registration="$path/Dev/native-test-roots.lst" ;;
                managed) registration="$path/managed-tests.json" ;;
            esac
            if [[ ! -f "$registration" ]]; then
                printf '[test] %s / %s: no registration\n' "$repo" "$runner" >&2
                if [[ "$target" != all && "$mode" != coordinated ]]; then result=1; fi
                continue
            fi
            invoked=1
            printf '[test] %s / %s\n' "$repo" "$runner" >&2
            status=0
            runner_args=("${args[@]}")
            if ((build)) && [[ "$runner" == managed ]]; then runner_args+=(--build); fi
            if ((json)); then
                output=$(bash "$tools/newage_test.sh" "$runner" "$repo" "${runner_args[@]}" --json) || status=$?
                printf '%s\0' "$repo" "$runner" "$status" "$output"
            else
                bash "$tools/newage_test.sh" "$runner" "$repo" "${runner_args[@]}" || status=$?
            fi
            if ((status == 130)); then return 130; fi
            if ((status != 0)); then
                printf '[test] %s / %s exited with status %s\n' "$repo" "$runner" "$status" >&2
                result=1
            fi
        done
    done
    if ((!invoked)); then echo '[test] No registered test runners were invoked.' >&2; return 1; fi
    return "$result"
}

if ((json)); then
    python=python3
    command -v "$python" >/dev/null || python=python
    if ! command -v "$python" >/dev/null; then
        echo 'Python 3.9 or later is required for NewAge test discovery and execution.' >&2
        exit 1
    fi
    dispatch | "$python" -c '
import json
import sys

fields = sys.stdin.buffer.read().decode("utf-8").split("\0")[:-1]
runs = []
for repo, runner, status, output in zip(fields[::4], fields[1::4], fields[2::4], fields[3::4]):
    try:
        report = json.loads(output)
    except json.JSONDecodeError:
        report = {"errors": [output or "Runner produced no JSON report."]}
    runs.append(dict(repository=repo, runner=runner, exitCode=int(status), report=report))
print(json.dumps(dict(version=1, runs=runs), indent=2))
'
else
    dispatch
fi
