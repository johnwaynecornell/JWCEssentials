#!/usr/bin/env bash
set -euo pipefail


usage() {
    cat <<EOF
Usage:
  ./newage_build_native.sh REPO_DIR [Debug|Release|Both|All] [--fresh] [--clean]

Examples:
  ./newage_build_native.sh JWCEssentials Debug
  ./newage_build_native.sh JWCCommandSpawn Release
  ./newage_build_native.sh CrystalCatalystLibrary Both --fresh
  ./newage_build_native.sh JWCCommandSpawn All --fresh --clean

Arguments:
  REPO_DIR
      Repo to build natives for.

Build mode:
  Debug
      Build Debug only. This is the default.

  Release
      Build Release only.

  Both, All
      Build Debug and Release.

Options:
  
  --fresh
      Remove CMake configure/cache files before configuring each native build.

  --clean, --target-clean
      Run the generated build system's clean target before building.

Notes:
  natives from REPO_DIR will be created.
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
            echo "[newage_build_native] ERROR: Unknown option: $1" >&2
            usage >&2
            exit 1
            ;;

        *)
            if [ -z "$REPO_DIR" ]; then
                REPO_DIR="$1"
            else
                echo "[newage_build_native] ERROR: Unexpected argument: $1" >&2
                usage >&2
                exit 1
            fi
            ;;
    esac
    shift
done

if [ -z "$REPO_DIR" ]; then
    echo "[newage_build_native] ERROR: REPO_DIR is required." >&2
    usage >&2
    exit 1
fi

if [ -z "$BUILD_MODE" ]; then
    if [ -n "${NewAge_Config:-}" ]; then
        BUILD_MODE="$NewAge_Config"
        echo "[newage_build_native] [$REPO_DIR] Inferred BUILD_MODE from NewAge_Config: $BUILD_MODE"
    elif [ -n "${NewAge_Lane:-}" ]; then
        # Check if NewAge_Lane still contains config (legacy)
        case "${NewAge_Lane%%/*}" in
            Debug|debug|Release|release)
                BUILD_MODE="${NewAge_Lane%%/*}"
                echo "[newage_build_native] [$REPO_DIR] Inferred BUILD_MODE from legacy NewAge_Lane: $BUILD_MODE"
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

        # In-place CMake builds can preserve stale cache/configuration state
        # across Debug/Release transitions, so make Both/All safe by default.
        FRESH="1"
        ;;
    *)
        echo "[newage_build_native] [$REPO_DIR] ERROR: Unknown build mode: $BUILD_MODE" >&2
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
    echo "[newage_build_native] ERROR: Repository directory is missing: $repo_path" >&2
    exit 1
fi
if [[ ! -f "$repo_path/Dev/build_native.sh" &&
      ! -s "$repo_path/Dev/enabled_futures.lst" ]]; then
    echo "[newage_build_native] ERROR: $REPO_DIR has no native build hook or enabled futures. Use its standalone build or add a build hook." >&2
    exit 1
fi


for config in "${BUILD_CONFIGS[@]}"; do
    echo
    echo "[newage_build_native] [$REPO_DIR] Building configuration: $config"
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

    if [ -f "Dev/build_native.sh" ]; then
      Dev/build_native.sh "$config" "${EXTRA_ARGS[@]}"
    else
      echo "[newage_build_native] Skip: $REPO_DIR (no Dev/build_native.sh)"
    fi

    newage_futures.sh "$REPO_DIR" build all native "$config" "${EXTRA_ARGS[@]}"

done

echo
echo "[newage_build_native] [$REPO_DIR] Complete."
echo
echo "NewAge:"
echo "  $NewAge"
echo
echo "Build configurations:"
for config in "${BUILD_CONFIGS[@]}"; do
    echo "  $config"
done
