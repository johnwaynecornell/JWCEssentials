#!/usr/bin/env bash
set -euo pipefail

# beta expect platform agnostic wrapping around portable runnable dll
# and removal of dotnet platform specific executables in
# collect_managed_bins_from_repo_list

SCRIPT_NAME="newage_collect.sh"

usage() {
    cat <<EOF
Usage:
  $SCRIPT_NAME [Options] SOURCE_NEWAGE PACKAGE_ROOT [Config...]

Options:
  --clone
      Dereference symlinks when copying (create real copies instead of symlinks).
      Useful for making the package self-contained.

  --repo-includes
      Also collect the include directory from each repository listed in
      NewAgeRepo.lst. These are copied to PACKAGE_ROOT/repo_path/include.

  --bash, --script, -bash, -script
      Populate the package bin directory with scripts from \$SOURCE_NEWAGE/bin
      excluding newage_ and dev_ scripts, retaining compiled newage_csproj wrappers.

  --no-include
      Skip collecting the staged include surface (\$NewAge/include).

  --no-native
      Skip collecting native artifact lanes (\$NewAge/bin and \$NewAge/lib).

  --native-lane OS/ARCH/TOOLCHAIN
      Collect only this native lane for each requested configuration.
      Fail before copying if a requested lane has no staged files.

  --no-managed
      Skip collecting managed project bin directories from repositories.

  --no-dotnet-libs
      Skip collecting staged DotNet libraries (\$NewAge/DotNet/Libs/lib).

Examples:
  $SCRIPT_NAME "\$NewAge" /tmp/MyEnterableDependencies.NewAge
  $SCRIPT_NAME --clone "\$NewAge" /tmp/CommandSpawnPackage.NewAge Debug Release
  $SCRIPT_NAME --repo-includes "\$NewAge" /tmp/MyPackage.NewAge Debug

Arguments:
  SOURCE_NEWAGE
      Existing NewAge workspace containing built repos and staged outputs.

  PACKAGE_ROOT
      Target directory to populate as a NewAge-shaped package/dependency root.

  Config
      Optional build configurations to collect. Defaults to Debug.
      Examples: Debug, Release.

Behavior:
  - Creates a NewAge-shaped PACKAGE_ROOT.
  - Copies include, bin, lib, and DotNet/Libs/lib surfaces.
  - Copies whole managed project bin directories, independently of Config,
    while preserving repo-relative paths.
  - Uses SOURCE_NEWAGE/NewAgeRepo.lst to discover repos.
EOF
}

log() {
    printf '[%s] %s\n' "$SCRIPT_NAME" "$*"
}

warn() {
    printf '[%s] WARNING: %s\n' "$SCRIPT_NAME" "$*" >&2
}

fail() {
    printf '[%s] ERROR: %s\n' "$SCRIPT_NAME" "$*" >&2
    exit 1
}

copy_dir_contents() {
    local source_dir="$1"
    local dest_dir="$2"

    if [ ! -d "$source_dir" ]; then
        warn "Skipping missing directory: $source_dir"
        return 0
    fi

    mkdir -p "$dest_dir"

    local cp_args="-a"
    if [ "${CLONE_MODE:-0}" = "1" ]; then
        cp_args="-aL"
    fi

    # Use cp -a (or -aL) for the first simple version.
    # The trailing '/.' copies contents into the existing destination directory.
    cp $cp_args "$source_dir/." "$dest_dir/"

    log "Copied:"
    log "  $source_dir"
    log "  -> $dest_dir"
}

copy_dir_replace() {
    local source_dir="$1"
    local dest_dir="$2"

    if [ ! -d "$source_dir" ]; then
        warn "Skipping missing directory: $source_dir"
        return 0
    fi

    local cp_args="-a"
    if [ "${CLONE_MODE:-0}" = "1" ]; then
        cp_args="-aL"
    fi

    rm -rf "$dest_dir"
    mkdir -p "$(dirname "$dest_dir")"
    cp $cp_args "$source_dir" "$dest_dir"

    log "Copied:"
    log "  $source_dir"
    log "  -> $dest_dir"
}

install_newage_root_context_wrapper_from_source() {
    local source="$1"
    local root="$2"
    local wrapper="$root/in_this_context.sh"

    if [ ! -f "$source" ]; then
        fail "Missing context wrapper source: $source"
        return 1
    fi

    mkdir -p "$root"
    cp "$source" "$wrapper"
    chmod +x "$wrapper"

    log "Installed root context wrapper: $wrapper"
}

ensure_package_newage_shape() {
    local package_root="$1"

    mkdir -p "$package_root"
    mkdir -p "$package_root/include"
    mkdir -p "$package_root/bin"
    mkdir -p "$package_root/lib"
    mkdir -p "$package_root/DotNet/Libs/lib"

    touch "$package_root/include/.anchor"
    touch "$package_root/bin/.anchor"
    touch "$package_root/lib/.anchor"
    touch "$package_root/DotNet/Libs/lib/.anchor"

    if [ ! -f "$package_root/NewAgeRepo.lst" ]; then
        {
            echo "# NewAgeRepo.lst"
            echo "# Relative repository paths included in this package root."
            echo
        } > "$package_root/NewAgeRepo.lst"
    fi
}

add_package_repo_entry() {
    local package_root="$1"
    local repo_rel="$2"
    local list_file="$package_root/NewAgeRepo.lst"

    if ! grep -Fxq "$repo_rel" "$list_file"; then
        echo "$repo_rel" >> "$list_file"
        log "Added package repo entry: $repo_rel"
    fi
}

collect_include_surface() {
    local source_newage="$1"
    local package_root="$2"

    copy_dir_contents "$source_newage/include" "$package_root/include"
}

collect_dotnet_lib_surface() {
    local source_newage="$1"
    local package_root="$2"

    copy_dir_contents "$source_newage/DotNet/Libs/lib" "$package_root/DotNet/Libs/lib"
}

collect_bin_scripts() {
    local source_newage="$1"
    local package_root="$2"

    local source_bin="$source_newage/bin"
    local dest_bin="$package_root/bin"

    if [ ! -d "$source_bin" ]; then
        return 0
    fi

    local cp_args="-a"
    if [ "${CLONE_MODE:-0}" = "1" ]; then
        cp_args="-aL"
    fi

    local scripts=()
    for item in "$source_bin"/*; do
        [ -f "$item" ] || continue
        local name="${item##*/}"
        case "$name" in
            newage_csproj|newage_csproj.bat) ;; # compiled managed command
            newage_*|dev_*) continue ;;
        esac
        scripts+=("$item")
    done

    if [ ${#scripts[@]} -gt 0 ]; then
        cp $cp_args "${scripts[@]}" "$dest_bin/"
        log "Collected ${#scripts[@]} bin scripts to $dest_bin"
    fi
}

collect_native_lanes() {
    local source_newage="$1"
    local package_root="$2"
    shift 2

    local configs=("$@")
    local config

    for config in "${configs[@]}"; do
        local selection="$config${NATIVE_LANE:+/$NATIVE_LANE}"
        if [ -d "$source_newage/bin/$selection" ]; then
            copy_dir_contents "$source_newage/bin/$selection" "$package_root/bin/$selection"
        else
            warn "No staged bin directory: $source_newage/bin/$selection"
        fi

        if [ -d "$source_newage/lib/$selection" ]; then
            copy_dir_contents "$source_newage/lib/$selection" "$package_root/lib/$selection"
        else
            warn "No staged lib directory: $source_newage/lib/$selection"
        fi
    done
}

transform_bin_dir() {
    local repo_root="$1"
    local repo_rel="$2"
    local package_root="$3"
    local project_dir="$4"

    local source_bin="$project_dir/bin"

    if [ ! -d "$source_bin" ]; then
        return 0
    fi

    local dest_bin="$package_root/$repo_rel${project_dir#"$repo_root"}/bin"

    copy_dir_replace "$source_bin" "$dest_bin"
}

collect_repo_includes_for_repo() {
    local source_newage="$1"
    local package_root="$2"
    local repo_rel="$3"

    local repo_root="$source_newage/$repo_rel"
    local source_include="$repo_root/include"

    if [ ! -d "$source_include" ]; then
        return 0
    fi

    local dest_include="$package_root/$repo_rel/include"

    copy_dir_replace "$source_include" "$dest_include"
}

collect_managed_bins_for_repo() {
    local source_newage="$1"
    local package_root="$2"
    local repo_rel="$3"

    local repo_root="$source_newage/$repo_rel"

    local projects csproj found=0
    # Follow the registered root itself (for detached checkouts), but avoid
    # traversing directory links inside the checkout.
    projects="$(find -H "$repo_root" -type d \( -name .git -o -name bin -o -name obj \) -prune -o -name '*.csproj' -type f -print)"
    while IFS= read -r csproj; do
        [[ -n "$csproj" ]] || continue
        local project_dir
        project_dir="$(dirname "$csproj")"

        if [[ -d "$project_dir/bin" ]]; then
            transform_bin_dir "$repo_root" "$repo_rel" "$package_root" "$project_dir"
            found=1
        fi
    done <<< "$projects"
    if [[ -n "$projects" && "$found" == 0 ]]; then
        warn "No project bin directories in $repo_rel. Build its managed projects or supply their output separately."
    fi
}

collect_managed_bins_from_repo_list() {
    local source_newage="$1"
    local package_root="$2"
    local repo_list="$source_newage/NewAgeRepo.lst"

    if [ ! -f "$repo_list" ]; then
        fail "Missing repo list: $repo_list"
    fi

    while IFS= read -r repo_rel || [[ -n "$repo_rel" ]]; do
        repo_rel="${repo_rel%%|*}"
        # Trim simple whitespace.
        repo_rel="$(printf '%s' "$repo_rel" | sed 's/^[[:space:]]*//;s/[[:space:]]*$//')"

        [ -z "$repo_rel" ] && continue

        case "$repo_rel" in
            \#*) continue ;;
        esac

        case "/$repo_rel/" in
            //*|*/../*|*/./*|*//*|*\\*) fail "Invalid workspace-relative repository path: $repo_rel" ;;
        esac
        add_package_repo_entry "$package_root" "$repo_rel"

        if [[ ! -d "$source_newage/$repo_rel" ]]; then
            if ((COLLECT_MANAGED || REPO_INCLUDES)); then
                warn "Missing registered checkout: $source_newage/$repo_rel"
            fi
            continue
        fi

        if [ "${COLLECT_MANAGED:-1}" = "1" ]; then
            collect_managed_bins_for_repo "$source_newage" "$package_root" "$repo_rel"
        fi

        if [ "${REPO_INCLUDES:-0}" = "1" ]; then
            collect_repo_includes_for_repo "$source_newage" "$package_root" "$repo_rel"
        fi
    done < "$repo_list"
}

write_package_note() {
    local package_root="$1"
    shift
    local configs=("$@")

    {
        echo "NewAge package root"
        echo
        echo "Requested native configurations (managed bins are copied whole):"
        for config in "${configs[@]}"; do
            echo "  $config"
        done
        echo
        echo "Native lane selection: ${NATIVE_LANE:-all available}"
        echo "Created:"
        date
    } > "$package_root/PACKAGE-INFO.txt"
}

case "${1:-}" in -h|--help) usage; exit 0 ;; esac

if [ "$#" -lt 2 ]; then
    usage >&2
    exit 1
fi

CLONE_MODE=0
REPO_INCLUDES=0
COLLECT_SCRIPTS=0
COLLECT_INCLUDE=1
COLLECT_NATIVE=1
NATIVE_LANE=""
COLLECT_MANAGED=1
COLLECT_DOTNET_LIBS=1

while [ "$#" -gt 0 ]; do
    case "$1" in
        --clone)
            CLONE_MODE=1
            ;;
        --repo-includes)
            REPO_INCLUDES=1
            ;;
        --bash|--script|-bash|-script)
            COLLECT_SCRIPTS=1
            ;;
        --no-include)
            COLLECT_INCLUDE=0
            ;;
        --no-native)
            COLLECT_NATIVE=0
            ;;
        --native-lane)
            [[ "${2:-}" =~ ^[a-zA-Z0-9_-]+/[a-zA-Z0-9_-]+/[a-zA-Z0-9_-]+$ ]] ||
                fail "Specify --native-lane OS/ARCH/TOOLCHAIN (for example Linux/x86_64/gcc)."
            NATIVE_LANE="$2"
            shift
            ;;
        --no-managed)
            COLLECT_MANAGED=0
            ;;
        --no-dotnet-libs)
            COLLECT_DOTNET_LIBS=0
            ;;
        --*)
            echo "[$SCRIPT_NAME] ERROR: Unknown option: $1" >&2
            usage >&2
            exit 1
            ;;
        *)
            break
            ;;
    esac
    shift
done

if [ "$#" -lt 2 ]; then
    echo "[$SCRIPT_NAME] ERROR: SOURCE_NEWAGE and PACKAGE_ROOT are required." >&2
    usage >&2
    exit 1
fi

SOURCE_NEWAGE="$1"
PACKAGE_ROOT="$2"
shift 2

if [ "$#" -eq 0 ]; then
    CONFIGS=("Debug")
else
    CONFIGS=("$@")
fi

[[ -d "$SOURCE_NEWAGE" ]] || fail "SOURCE_NEWAGE does not exist: $SOURCE_NEWAGE"
SOURCE_NEWAGE="$(cd "$SOURCE_NEWAGE" && pwd -P)"
PACKAGE_ROOT="$(realpath -m -- "$PACKAGE_ROOT")"
if [[ "$PACKAGE_ROOT" == "$SOURCE_NEWAGE" || "$PACKAGE_ROOT" == "$SOURCE_NEWAGE/"* ||
      "$SOURCE_NEWAGE" == "${PACKAGE_ROOT%/}/"* ]]; then
    fail "Choose a package root outside the source workspace."
fi
[[ -f "$SOURCE_NEWAGE/NewAgeRepo.lst" ]] || fail "Missing repo list: $SOURCE_NEWAGE/NewAgeRepo.lst"
[[ -f "$SOURCE_NEWAGE/JWCEssentials/Bash/in_this_context_Package.sh.src" ]] ||
    fail "Missing context wrapper source. Keep JWCEssentials available in the source workspace."

for config in "${CONFIGS[@]}"; do
    [[ "$config" =~ ^[a-zA-Z0-9_-]+$ ]] || fail "Invalid configuration name: $config"
done

if [[ -n "$NATIVE_LANE" ]]; then
    ((COLLECT_NATIVE)) || fail "--native-lane cannot be used with --no-native."
    for config in "${CONFIGS[@]}"; do
        lane="$config/$NATIVE_LANE"
        artifact="$(find -L "$SOURCE_NEWAGE/bin/$lane" "$SOURCE_NEWAGE/lib/$lane" -type f -print -quit 2>/dev/null)" || true
        [[ -n "$artifact" ]] ||
            fail "No staged native files in $lane. Build or supply that exact lane."
    done
fi

if [[ -d "$PACKAGE_ROOT" && -n "$(ls -A -- "$PACKAGE_ROOT")" ]]; then
    warn "Package root already contains files. Collection can retain stale artifacts. Use a fresh directory for distribution."
fi

log "Source NewAge: $SOURCE_NEWAGE"
log "Package root:  $PACKAGE_ROOT"
log "Configurations: ${CONFIGS[*]}"
log "Options: CLONE=$CLONE_MODE, REPO_INCLUDES=$REPO_INCLUDES, SCRIPTS=$COLLECT_SCRIPTS, INCLUDE=$COLLECT_INCLUDE, NATIVE=$COLLECT_NATIVE, MANAGED=$COLLECT_MANAGED, DOTNET_LIBS=$COLLECT_DOTNET_LIBS"

ensure_package_newage_shape "$PACKAGE_ROOT"
install_newage_root_context_wrapper_from_source \
    "$SOURCE_NEWAGE/JWCEssentials/Bash/in_this_context_Package.sh.src" \
    "$PACKAGE_ROOT"

if [ "$COLLECT_INCLUDE" = "1" ]; then
    collect_include_surface "$SOURCE_NEWAGE" "$PACKAGE_ROOT"
fi

if [ "$COLLECT_DOTNET_LIBS" = "1" ]; then
    collect_dotnet_lib_surface "$SOURCE_NEWAGE" "$PACKAGE_ROOT"
fi

if [ "$COLLECT_NATIVE" = "1" ]; then
    collect_native_lanes "$SOURCE_NEWAGE" "$PACKAGE_ROOT" "${CONFIGS[@]}"
fi

if [ "$COLLECT_SCRIPTS" = "1" ]; then
    collect_bin_scripts "$SOURCE_NEWAGE" "$PACKAGE_ROOT"
fi

collect_managed_bins_from_repo_list "$SOURCE_NEWAGE" "$PACKAGE_ROOT"

write_package_note "$PACKAGE_ROOT" "${CONFIGS[@]}"

log "Finished copying available package surfaces. Verify the application requirements before distributing."
