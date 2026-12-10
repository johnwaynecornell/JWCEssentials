#!/usr/bin/env bash
set -euo pipefail

usage() {
    if ((sync_only)); then
        printf '%s\n' 'Usage: newage_refresh.sh [--dry-run]'
    else
        printf '%s\n' 'Usage: newage_panic.sh [--dry-run] [Debug|Release|Both] [--fresh] [--clean]'
    fi
}

fail() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }

dry_run=0
sync_only=0
if [[ "${1:-}" == --sync-only ]]; then
    sync_only=1
    shift
fi
build_args=()
for arg in "$@"; do
    case "$arg" in
        -h|--help) usage; exit 0 ;;
        --dry-run) dry_run=1 ;;
        Debug|debug|Release|release|Both|both|All|all|--fresh|--clean|--target-clean)
            ((sync_only == 0)) || fail "Refresh only synchronizes repositories: $arg"
            build_args+=("$arg") ;;
        *) fail "Unknown argument: $arg" ;;
    esac
done

: "${NewAge:?Enter a configured NewAge workspace first}"

check_seek_session() {
    local state="$NewAge/.newage/seek-state.json"
    if [[ -e "$state" || -L "$state" ]]; then
        cat >&2 <<'EOF'
[NewAge] An active seek session was detected. Synchronization is blocked.
  newage_seek.sh status    Inspect the pinned revisions
  newage_seek.sh restore   Return to ordinary development
  newage_refresh.sh        Update development branches after restoring
EOF
        exit 1
    fi
}

check_seek_session
source_tools="$NewAge/JWCEssentials/Bash"
records=$("$source_tools/newage_dep_sort.sh") || fail "Dependency sorting failed"
[[ -n "$records" ]] || fail "Workspace inventory is empty"

repo_path() {
    local name="${1%%|*}" root
    [[ -n "$name" && -d "$NewAge/$name" ]] || fail "Missing repository: $name"
    root=$(git -C "$NewAge/$name" rev-parse --show-prefix) &&
        [[ -z "$root" ]] || fail "Expected a Git checkout at $NewAge/$name"
    printf '%s\n' "$NewAge/$name"
}

inspect() {
    local operation path unmerged
    for operation in MERGE_HEAD CHERRY_PICK_HEAD REVERT_HEAD rebase-apply rebase-merge sequencer; do
        path=$(git -C "$1" rev-parse --path-format=absolute --git-path "$operation") ||
            fail "Cannot inspect Git state: $1"
        [[ ! -e "$path" ]] || fail "Git operation in progress ($operation): $1"
    done
    unmerged=$(git -C "$1" ls-files --unmerged) || fail "Cannot inspect the index: $1"
    [[ -z "$unmerged" ]] || fail "Unresolved index conflicts: $1"
    branch=$(git -C "$1" symbolic-ref --quiet --short HEAD) || fail "Detached HEAD: $1"
    upstream=$(git -C "$1" rev-parse --symbolic-full-name '@{upstream}') ||
        fail "Missing upstream: $1 ($branch)"
}

repos=()
branches=()
upstreams=()
while IFS= read -r record; do
    repo=$(repo_path "$record") || exit 1
    inspect "$repo"
    printf '[sync] Inspecting %s [%s] tracks %s\n' "$repo" "$branch" "$upstream"
    state=$(git -C "$repo" status --porcelain --untracked-files=normal) || fail "Cannot inspect $repo"
    if [[ -n "$state" ]]; then
        printf 'Local changes in %s:\n%s\n' "$repo" "$state"
    fi
    repos+=("$repo")
    branches+=("$branch")
    upstreams+=("$upstream")
done <<< "$records"

if [[ "${dry_run:-0}" == 1 ]]; then
    printf '%s\n' 'Dry run. Remote ancestry will be checked after fetching during synchronization.'
    exit 0
fi

for i in "${!repos[@]}"; do
    if [[ "${branches[i]}" != main ]]; then
        [[ -t 0 ]] || fail "Branch confirmation requires a terminal: ${repos[i]}"
        read -r -p "Update ${repos[i]} on ${branches[i]}? [y/N] " answer || exit 1
        [[ "$answer" == y || "$answer" == Y ]] || fail "Synchronization declined"
    fi
done

# Fetch and check all tracked histories before changing any working tree.
heads=()
targets=()
for i in "${!repos[@]}"; do
    check_seek_session
    repo=${repos[i]}
    remote=$(git -C "$repo" config --get "branch.${branches[i]}.remote") ||
        fail "Missing upstream remote: $repo"
    printf '[sync] Fetching %s [%s] from %s\n' "$repo" "${branches[i]}" "$remote"
    git -C "$repo" fetch --prune -- "$remote" || fail "Fetch failed: $repo"
    head=$(git -C "$repo" rev-parse HEAD)
    target=$(git -C "$repo" rev-parse --verify "${upstreams[i]}^{commit}") ||
        fail "Upstream disappeared: $repo"
    if git -C "$repo" merge-base --is-ancestor "$head" "$target"; then
        :
    elif git -C "$repo" merge-base --is-ancestor "$target" "$head"; then
        printf 'Preserving local commits ahead of upstream: %s\n' "$repo"
        target=$head
    else
        fail "Diverged history: $repo"
    fi
    if [[ "$head" != "$target" ]]; then
        # Use Git's fast-forward tree update checks without updating the index or checkout.
        git -C "$repo" read-tree --dry-run -m -u "$head" "$target" ||
            fail "Fast-forward would conflict with local state: $repo"
    fi
    heads+=("$head")
    targets+=("$target")
done

for i in "${!repos[@]}"; do
    check_seek_session
    repo=${repos[i]}
    printf '[sync] Updating %s [%s] against %s\n' "$repo" "${branches[i]}" "${upstreams[i]}"
    inspect "$repo"
    [[ "$branch" == "${branches[i]}" && "$upstream" == "${upstreams[i]}" &&
        "$(git -C "$repo" rev-parse HEAD)" == "${heads[i]}" ]] ||
        fail "Checkout changed during synchronization: $repo"
    # Complete the pull using the exact commit checked during preflight.
    if [[ "${heads[i]}" != "${targets[i]}" ]]; then
        git -C "$repo" merge --ff-only --no-autostash --no-overwrite-ignore "${targets[i]}" ||
            fail "Fast-forward failed: $repo. See the preceding synchronization results."
    fi
    printf 'Synchronized: %s\n' "$repo"
done

records=$("$source_tools/newage_dep_sort.sh") || fail "Updated dependency sorting failed"
while IFS= read -r record; do
    repo=$(repo_path "$record") || exit 1
    for synced in "${repos[@]}"; do
        [[ "$repo" == "$synced" ]] && break
    done
    [[ "$repo" == "$synced" ]] || fail "New dependency needs synchronization: $repo"
done <<< "$records"

printf '%s\n' 'Workspace synchronization complete.'
if ((sync_only)); then
    exit 0
fi

bash "$source_tools/newage_all_configure.sh" || fail "Configuration failed"
printf '%s\n' 'Configuration complete.'
bash "$NewAge/bin/newage_all_build_coordinated.sh" "${build_args[@]}" || fail "Coordinated build failed"
printf '%s\n' 'Coordinated build complete.'
