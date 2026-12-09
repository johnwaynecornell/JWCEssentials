#!/usr/bin/env bash
set -euo pipefail


usage() {
    cat <<EOF
Usage:
  ./newage_build_managed.sh REPO_DIR [Debug|Release|Both|All] [--fresh] [--clean]

Examples:
  ./newage_build_managed.sh JWCEssentials Debug
  ./newage_build_managed.sh JWCCommandSpawn Release
  ./newage_build_managed.sh CrystalCatalystLibrary Both --fresh
  ./newage_build_managed.sh JWCCommandSpawn All --fresh --clean

Arguments:
  REPO_DIR
      Repo to build manageds for.

Build mode:
  Debug
      Build Debug only. This is the default.

  Release
      Build Release only.

  Both, All
      Build Debug and Release.

Options:

  --fresh
      Run one non-incremental managed build per selected configuration.

  --clean, --target-clean
      Run dotnet clean before building.

Notes:
  managed bins from REPO_DIR will be created.
EOF
}

REPO_DIR=""
BUILD_MODE=""
FRESH="0"
CLEAN="0"

while [ "$#" -gt 0 ]; do
    case "$1" in
        -h|--help|help)
            usage
            exit 0
            ;;

        --fresh)
            FRESH="1"
            ;;

        --clean|--target-clean)
            CLEAN="1"
            ;;

        Debug|debug|Release|release|Both|both|All|all)
            BUILD_MODE="$1"
            ;;

        --*)
            echo "[newage_build_managed] ERROR: Unknown option: $1" >&2
            usage >&2
            exit 1
            ;;

        *)
            if [ -z "$REPO_DIR" ]; then
                REPO_DIR="$1"
            else
                echo "[newage_build_managed] ERROR: Unexpected argument: $1" >&2
                usage >&2
                exit 1
            fi
            ;;
    esac
    shift
done

if [ -z "$REPO_DIR" ]; then
    echo "[newage_build_managed] [$REPO_DIR] ERROR: REPO_DIR is required." >&2
    usage >&2
    exit 1
fi

if [ -z "$BUILD_MODE" ]; then
    if [ -n "${NewAge_Config:-}" ]; then
        BUILD_MODE="$NewAge_Config"
        echo "[newage_build_managed] [$REPO_DIR] Inferred BUILD_MODE from NewAge_Config: $BUILD_MODE"
    elif [ -n "${NewAge_Lane:-}" ]; then
        # Check if NewAge_Lane still contains config (legacy)
        case "${NewAge_Lane%%/*}" in
            Debug|debug|Release|release)
                BUILD_MODE="${NewAge_Lane%%/*}"
                echo "[newage_build_managed] [$REPO_DIR] Inferred BUILD_MODE from legacy NewAge_Lane: $BUILD_MODE"
                ;;
            *)
                BUILD_MODE="Debug"
                ;;
        esac
    else
        BUILD_MODE="Debug"
    fi
fi

case "$BUILD_MODE" in
    Debug|debug)
        BUILD_CONFIGS=("Debug")
        ;;
    Release|release)
        BUILD_CONFIGS=("Release")
        ;;
    Both|both|All|all)
        BUILD_CONFIGS=("Debug" "Release")
        ;;
    *)
        echo "[newage_build_managed] [$REPO_DIR] ERROR: Unknown build mode: $BUILD_MODE" >&2
        usage >&2
        exit 1
        ;;
esac

: "${NewAge:?Enter a configured NewAge workspace first}"
if [ ! -f "$NewAge/JWCEssentials/Dev/NewAge.dev.sh" ]; then
  echo "Expected run from NewAge workspace root" >&2
  exit 1
fi

. "$NewAge/JWCEssentials/Dev/NewAge.dev.sh"

repo_path="$NewAge/$REPO_DIR"
if [[ ! -d "$repo_path" ]]; then
    echo "[newage_build_managed] ERROR: Repository directory is missing: $repo_path" >&2
    exit 1
fi
if [[ ! -f "$repo_path/Dev/build_managed.sh" &&
      ! -s "$repo_path/Dev/enabled_futures.lst" ]]; then
    echo "[newage_build_managed] ERROR: $REPO_DIR has no managed build hook or enabled futures. Use its standalone build or add a build hook." >&2
    exit 1
fi


for config in "${BUILD_CONFIGS[@]}"; do
    echo
    echo "[newage_build_managed] [$REPO_DIR] Building configuration: $config"
    echo

    lane_to_preserve=""
    if [ -n "${NewAge_Lane:-}" ]; then
        # Preserve existing lane (platform part)
        lane_to_preserve="${NewAge_Lane}"
    fi

    set_lane_environment "$config" "$lane_to_preserve"

    cd "$NewAge/$REPO_DIR"

    EXTRA_ARGS=()
    [ "$FRESH" = "1" ] && EXTRA_ARGS+=(--fresh)
    [ "$CLEAN" = "1" ] && EXTRA_ARGS+=(--clean)

    if [ -f "Dev/build_managed.sh" ]; then
      verbose.sh "Dev/build_managed.sh" "$config" "${EXTRA_ARGS[@]}"
    else
      echo "[newage_build_managed] Skip: $REPO_DIR (no Dev/build_managed.sh)"
    fi

    newage_futures.sh "$REPO_DIR" build all managed "$config" "${EXTRA_ARGS[@]}"
done

echo
echo "[newage_build_managed] [$REPO_DIR] Complete."
echo
echo "NewAge:"
echo "  $NewAge"
echo
echo "Build configurations:"
for config in "${BUILD_CONFIGS[@]}"; do
    echo "  $config"
done
