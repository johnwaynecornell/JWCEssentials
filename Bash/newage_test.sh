#!/usr/bin/env bash
set -euo pipefail

usage() {
    cat <<'EOF'
Usage:
  newage_test.sh native|managed REPO_DIR [Debug|Release] [OPTIONS]

REPO_DIR is relative to the NewAge workspace, or an absolute repository path.
Configuration defaults to NewAge_Config, or Debug.

Options:
  --list                  Discover tests without running them.
  --build                 Build managed projects before testing.
  --json                  Emit a structured test catalog or execution report.
  --select ID             Select a test by ID. Repeat to select multiple tests.
  --include-interactive   Allow registered interactive tests.
  -h, --help              Show this usage.

Examples:
  newage_test.sh native JWCEssentials --list
  newage_test.sh managed NewLib Release --select managed:Lightning.Tests --json
EOF
}

case "${1:-}" in
    -h|--help|help) usage; exit 0 ;;
esac
if [[ $# -lt 2 || ( "$1" != native && "$1" != managed ) ]]; then
    usage >&2
    exit 2
fi

runner="$1"
repo="$2"
shift 2
config="${NewAge_Config:-Debug}"
args=()
while (($#)); do
    case "$1" in
        -h|--help|help) usage; exit 0 ;;
        Debug|debug) config=Debug ;;
        Release|release) config=Release ;;
        --select)
            (($# >= 2)) || { echo "Missing test identity after --select" >&2; exit 2; }
            args+=("$1" "$2")
            shift
            ;;
        --build)
            [[ "$runner" == managed ]] || { echo "--build requires the managed runner." >&2; exit 2; }
            args+=("$1") ;;
        --list|--json|--include-interactive) args+=("$1") ;;
        *) printf 'Unknown option: %s\n' "$1" >&2; usage >&2; exit 2 ;;
    esac
    shift
done

: "${NewAge:?Enter a configured NewAge workspace first}"
shared="$NewAge/JWCEssentials"
. "$shared/Dev/NewAge.dev.sh"
repo=$(newage_to_unix_path "$repo")
if [[ "$repo" != /* ]]; then
    repo="$NewAge/$repo"
fi
if [[ ! -d "$repo" ]]; then
    printf 'Repository directory not found: %s\n' "$repo" >&2
    exit 1
fi
set_lane_environment "$config" "${NewAge_Lane:-}" >&2
python=python3
if ! command -v "$python" >/dev/null; then
    python=python
fi
if ! command -v "$python" >/dev/null; then
    echo "Python 3.9 or later is required for NewAge test discovery and execution." >&2
    exit 1
fi

if [[ "$runner" == native ]]; then
    inventory="$repo/Dev/native-test-roots.lst"
    if [[ ! -f "$inventory" ]]; then
        printf 'No native test root inventory: %s\n' "$inventory" >&2
        exit 1
    fi
    while IFS= read -r root || [[ -n "$root" ]]; do
        root=${root%$'\r'}
        [[ -z "$root" ]] && continue
        build=$(newage_native_build_path "$repo/$root")
        args+=(--root "$root" "$(newage_to_windows_path "$build")")
    done < "$inventory"
fi
exec "$python" "$(newage_to_windows_path "$shared/Tools/NewAgeTesting/catalog.py")" \
    "$runner" "$(newage_to_windows_path "$repo")" "$config" "${args[@]}"
