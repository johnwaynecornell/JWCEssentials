#!/usr/bin/env bash
set -euo pipefail

usage() {
    printf '%s\n' 'Usage: newage_panic.sh [--dry-run] [Debug|Release|Both] [--fresh] [--clean]'
}

fail() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }

dry_run=0
build_args=()
for arg in "$@"; do
    case "$arg" in
        -h|--help) usage; exit 0 ;;
        --dry-run) dry_run=1 ;;
        Debug|debug|Release|release|Both|both|All|all|--fresh|--clean|--target-clean)
            build_args+=("$arg") ;;
        *) fail "Unknown argument: $arg" ;;
    esac
done

: "${NewAge:?Enter a configured NewAge workspace first}"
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
    local state
    branch=$(git -C "$1" symbolic-ref --quiet --short HEAD) || fail "Detached HEAD: $1"
    state=$(git -C "$1" status --porcelain --untracked-files=normal) || fail "Cannot inspect $1"
    [[ -z "$state" ]] || fail "Dirty working tree: $1"
    upstream=$(git -C "$1" rev-parse --symbolic-full-name '@{upstream}') ||
        fail "Missing upstream: $1 ($branch)"
}

repos=()
branches=()
upstreams=()
while IFS= read -r record; do
    repo=$(repo_path "$record") || exit 1
    inspect "$repo"
    printf '%s [%s] tracks %s\n' "$repo" "$branch" "$upstream"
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
    repo=${repos[i]}
    remote=$(git -C "$repo" config --get "branch.${branches[i]}.remote") ||
        fail "Missing upstream remote: $repo"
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
    heads+=("$head")
    targets+=("$target")
done

for i in "${!repos[@]}"; do
    repo=${repos[i]}
    inspect "$repo"
    [[ "$branch" == "${branches[i]}" && "$upstream" == "${upstreams[i]}" &&
        "$(git -C "$repo" rev-parse HEAD)" == "${heads[i]}" ]] ||
        fail "Checkout changed during synchronization: $repo"
    # Complete the pull using the exact commit checked during preflight.
    if [[ "${heads[i]}" != "${targets[i]}" ]]; then
        git -C "$repo" merge --ff-only --no-autostash "${targets[i]}" ||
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

bash "$source_tools/newage_all_configure.sh" || fail "Configuration failed"
printf '%s\n' 'Configuration complete.'
bash "$NewAge/bin/newage_all_build_coordinated.sh" "${build_args[@]}" || fail "Coordinated build failed"
printf '%s\n' 'Coordinated build complete.'
