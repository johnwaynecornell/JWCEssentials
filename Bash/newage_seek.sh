#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
python=python3
if ! "$python" -c 'import sys; sys.exit(sys.version_info < (3, 9))' 2>/dev/null; then
    python=python
    if ! "$python" -c 'import sys; sys.exit(sys.version_info < (3, 9))' 2>/dev/null; then
        echo '[newage_seek] Python 3.9 or later is required. See docs/NewAge-Seek.md for manual recovery.' >&2
        exit 1
    fi
fi

workspace="${NewAge:-}"
case "$(uname -s)" in
    CYGWIN*|MINGW*|MSYS*)
        if [[ -n "$workspace" ]]; then workspace="$(cygpath -am -- "$workspace")"; fi ;;
esac
exec "$python" "$script_dir/newage_seek.py" "$workspace" "$@"
