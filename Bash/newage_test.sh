#!/usr/bin/env bash
set -euo pipefail

runner="$1"
repo="$2"
shift 2
config="${NewAge_Config:-Debug}"
args=()
while (($#)); do
    case "$1" in
        Debug|debug) config=Debug ;;
        Release|release) config=Release ;;
        --select)
            (($# >= 2)) || { echo "Missing test identity after --select" >&2; exit 2; }
            args+=("$1" "$2")
            shift
            ;;
        *) args+=("$1") ;;
    esac
    shift
done

: "${NewAge:?Enter a configured NewAge workspace first}"
shared="$NewAge/JWCEssentials"
. "$shared/Dev/NewAge.dev.sh"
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
    while IFS= read -r root || [[ -n "$root" ]]; do
        root=${root%$'\r'}
        [[ -z "$root" ]] && continue
        build=$(newage_native_build_path "$repo/$root")
        args+=(--root "$root" "$(newage_to_windows_path "$build")")
    done < "$repo/Dev/native-test-roots.lst"
fi
exec "$python" "$(newage_to_windows_path "$shared/Tools/NewAgeTesting/catalog.py")" \
    "$runner" "$(newage_to_windows_path "$repo")" "$config" "${args[@]}"
