#!/usr/bin/env bash
# Linux end-to-end check. Requires Git, CMake/CTest, GCC, Python and .NET 10 SDK.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
sandbox="$(mktemp -d)"
trap 'rm -rf -- "$sandbox"' EXIT
export NewAge="$sandbox/Hospitality Guest.NewAge"
export GIT_AUTHOR_NAME='NewAge fixture' GIT_AUTHOR_EMAIL='fixture@example.invalid'
export GIT_COMMITTER_NAME="$GIT_AUTHOR_NAME" GIT_COMMITTER_EMAIL="$GIT_AUTHOR_EMAIL"
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
unset NewAge_Config NewAge_Lane

fail() { printf '%s\n' "$*" >&2; exit 1; }
expect_failure() {
    if "$@"; then fail "Expected failure: $*"; fi
}

commit_fixture() {
    git -C "$1" add .
    git -C "$1" commit -qm fixture
}

make_remote() {
    mkdir -p "$1"
    git -C "$1" init -qb main
    printf '# Fixture\n' > "$1/README.md"
    commit_fixture "$1"
}

mkdir -p "$NewAge/JWCEssentials"
for item in Bash Dev Tools include configure.sh cygpath.sh.linux; do
    cp -a "$root/$item" "$NewAge/JWCEssentials/"
done
"$NewAge/JWCEssentials/configure.sh" --newage "$NewAge"
export PATH="$NewAge/bin:$PATH"

plain_remote="$sandbox/GuestPlain remote"
make_remote "$plain_remote"
git clone -q -- "$plain_remote" "$NewAge/GuestPlain"
git clone -q -- "$plain_remote" "$NewAge/Unregistered"
# Keep the fixture-wide build inventory small, while using the installed tools.
printf 'GuestPlain|%s|main\n' "$plain_remote" > "$NewAge/NewAgeRepo.lst"
git -C "$NewAge/GuestPlain" switch -qc guest-topic
printf 'local change\n' >> "$NewAge/GuestPlain/README.md"
newage_get_deps.sh
[[ "$(git -C "$NewAge/GuestPlain" branch --show-current)" == guest-topic ]]
[[ "$(git -C "$NewAge/GuestPlain" status --porcelain)" == ' M README.md' ]]
git -C "$NewAge/GuestPlain" switch -q main
git -C "$plain_remote" commit -qm update --allow-empty
newage_refresh.sh --dry-run
newage_refresh.sh
[[ "$(git -C "$NewAge/GuestPlain" rev-parse HEAD)" == "$(git -C "$plain_remote" rev-parse HEAD)" ]]
[[ "$(git -C "$NewAge/Unregistered" rev-parse HEAD)" != "$(git -C "$plain_remote" rev-parse HEAD)" ]]
[[ "$(git -C "$NewAge/GuestPlain" status --porcelain)" == ' M README.md' ]]
expect_failure newage_build_coordinated.sh GuestPlain Debug

acquired_remote="$sandbox/Provided remote"
make_remote "$acquired_remote"
expect_failure newage_get.sh 'Failed guest' "$acquired_remote" nonexistent
[[ ! -e "$NewAge/Failed guest" ]]
newage_get.sh 'Acquired guest' "$acquired_remote" main
[[ "$(grep -Fxc 'Acquired guest' "$NewAge/NewAgeRepo.lst")" == 1 ]]

native="$NewAge/Guest Native"
mkdir -p "$native/Dev"
cat > "$native/CMakeLists.txt" <<'CMAKE'
cmake_minimum_required(VERSION 3.25)
project(GuestNative C)
include(CTest)
add_library(guestnative SHARED guest.c)
add_executable(guest-probe probe.c)
target_link_libraries(guest-probe PRIVATE guestnative)
add_test(NAME guest-probe COMMAND guest-probe)
if(DEFINED ENV{NewAge} AND DEFINED ENV{NewAge_Lane})
  include("$ENV{NewAge}/include/JWCEssentials/JWCEssentials.cmake")
  newage_native_lib_path_for_target(guestnative lane_lib)
  newage_native_bin_path_for_target(guest-probe lane_bin)
  set_target_properties(guestnative PROPERTIES LIBRARY_OUTPUT_DIRECTORY "${lane_lib}")
  set_target_properties(guest-probe PROPERTIES RUNTIME_OUTPUT_DIRECTORY "${lane_bin}" SKIP_BUILD_RPATH TRUE)
endif()
CMAKE
printf 'int guest_value(void) { return 42; }\n' > "$native/guest.c"
printf 'int guest_value(void);\nint main(void) { return guest_value() != 42; }\n' > "$native/probe.c"
cat > "$native/Dev/build_native.sh" <<'HOOK'
#!/usr/bin/env bash
set -euo pipefail
. "$NewAge/JWCEssentials/Dev/NewAge.dev.sh"
for arg in "$@"; do
    case "$arg" in
        --fresh) NEWAGE_BUILD_FRESH=1 ;;
        --clean) NEWAGE_BUILD_CLEAN=1 ;;
    esac
done
newage_native_build_directory .
HOOK
chmod +x "$native/Dev/build_native.sh"
printf '.\n' > "$native/Dev/native-test-roots.lst"
printf '/build/\n' > "$native/.gitignore"
git -C "$native" init -qb main
commit_fixture "$native"
env -u NewAge cmake -S "$native" -B "$sandbox/Standalone native"
cmake --build "$sandbox/Standalone native"
ctest --test-dir "$sandbox/Standalone native" --output-on-failure

managed="$NewAge/GuestManaged"
hybrid_checkout="$sandbox/Detached GuestHybrid"
consumer="$NewAge/GuestConsumer"
for project_dir in "$managed" "$hybrid_checkout" "$consumer"; do
    mkdir -p "$project_dir/Dev"
    git -C "$project_dir" init -qb main
    printf '/bin/\n/obj/\n' > "$project_dir/.gitignore"
    cat > "$project_dir/Dev/build_managed.sh" <<'HOOK'
#!/usr/bin/env bash
set -euo pipefail
. "$NewAge/JWCEssentials/Dev/NewAge.dev.sh"
for arg in "$@"; do
    case "$arg" in
        --fresh) NEWAGE_BUILD_FRESH=1 ;;
        --clean) NEWAGE_BUILD_CLEAN=1 ;;
    esac
done
newage_managed_build_directory .
HOOK
    chmod +x "$project_dir/Dev/build_managed.sh"
done
hybrid="$NewAge/GuestHybrid"
ln -s "$hybrid_checkout" "$hybrid"
cat > "$managed/GuestManaged.csproj" <<'XML'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <Target Name="StageForNewAge" AfterTargets="Build"
          Condition="'$(NewAge_Lane)' != ''">
    <Exec Command="bash NewAge_stage.sh '$(AssemblyName)' '$(NewAge)/DotNet/Libs/lib/$(Configuration)/$(TargetFramework)' '$(OutputPath)'" />
  </Target>
</Project>
XML
printf 'public static class GuestValue { public static int Expected => 42; }\n' > "$managed/GuestValue.cs"

for app in GuestHybrid GuestConsumer; do
    app_dir="$NewAge/$app"
    cat > "$app_dir/$app.csproj" <<'XML'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup Condition="'$(NewAge_Lane)' != ''">
    <Reference Include="GuestManaged">
      <HintPath>$(NewAge)/DotNet/Libs/lib/$(Configuration)/$(TargetFramework)/GuestManaged.dll</HintPath>
    </Reference>
  </ItemGroup>
  <ItemGroup Condition="'$(NewAge_Lane)' == ''">
    <ProjectReference Include="../GuestManaged/GuestManaged.csproj" />
  </ItemGroup>
</Project>
XML
done
cat > "$hybrid/Program.cs" <<'CS'
using System.Runtime.InteropServices;
return GuestValue.Expected == Native.GuestValue() ? 0 : 1;
static class Native
{
    [DllImport("guestnative", EntryPoint = "guest_value")]
    public static extern int GuestValue();
}
CS
printf 'return GuestValue.Expected == 42 ? 0 : 1;\n' > "$consumer/Program.cs"
cat > "$hybrid/managed-tests.json" <<'JSON'
{"version": 1, "tests": [{"id": "hybrid", "project": "GuestHybrid.csproj", "runner": "dotnet-run"}]}
JSON
printf 'Guest Native\nGuestManaged\n' > "$hybrid/Dev/NewAgeDeps.lst"
printf 'GuestManaged\n' > "$consumer/Dev/NewAgeDeps.lst"
for project_dir in "$managed" "$hybrid_checkout" "$consumer"; do
    commit_fixture "$project_dir"
done
env -u NewAge dotnet run --project "$consumer/GuestConsumer.csproj"
# Reverse the list to verify ordering; leave the final record unterminated.
printf 'GuestConsumer\nGuestHybrid|%s|main\nGuestManaged\nGuest Native' "$plain_remote" >> "$NewAge/NewAgeRepo.lst"
cp "$NewAge/NewAgeRepo.lst" "$sandbox/inventory"
printf '\nMissing dependency\n' >> "$NewAge/NewAgeRepo.lst"
expect_failure newage_all_configure.sh
mv "$sandbox/inventory" "$NewAge/NewAgeRepo.lst"
order="$(newage_dep_sort.sh)"
[[ "$order" == *$'Guest Native\nGuestHybrid|'* ]]
newage_all_configure.sh
newage_all_build_coordinated.sh Debug
lane="$(uname -s)/$(uname -m)/gcc"
native_artifact="$NewAge/lib/Debug/$lane/libguestnative.so"
managed_artifact="$hybrid/bin/Debug/net10.0/GuestHybrid.dll"
managed_link="$NewAge/DotNet/Libs/lib/Debug/net10.0/GuestManaged.dll"
timestamps="$(stat -c '%y' "$native_artifact" "$managed_artifact" "$managed_link")"
for repo in "$native" "$managed" "$hybrid" "$consumer"; do
    remote="$sandbox/$(basename "$repo").git"
    git clone -q --bare -- "$repo" "$remote"
    git -C "$repo" remote add fixture "$remote"
    git -C "$repo" fetch -q fixture
    git -C "$repo" branch -q --set-upstream-to=fixture/main
done
git -C "$NewAge/GuestPlain" commit -qm ahead --allow-empty
plain_head="$(git -C "$NewAge/GuestPlain" rev-parse HEAD)"
newage_panic.sh Debug
[[ "$plain_head" == "$(git -C "$NewAge/GuestPlain" rev-parse HEAD)" ]]
[[ "$timestamps" == "$(stat -c '%y' "$native_artifact" "$managed_artifact" "$managed_link")" ]]
newage_test.sh native 'Guest Native' Debug
newage_test_invoke.sh coordinated all Debug
[[ "$timestamps" == "$(stat -c '%y' "$native_artifact" "$managed_artifact" "$managed_link")" ]]
expect_failure newage_test_invoke.sh managed GuestConsumer Debug

# A foreign lane fixture checks selection and path preservation only.
windows=Windows/AMD64/msvc
mkdir -p "$NewAge/bin/Release/$windows"
printf 'foreign fixture\n' > "$NewAge/bin/Release/$windows/guest-helper.exe"
expect_failure newage_collect.sh --native-lane "$windows" "$NewAge" "$sandbox/Missing package" Debug
[[ ! -e "$sandbox/Missing package" ]]
newage_collect.sh --clone --no-managed --native-lane "$windows" "$NewAge" "$sandbox/Foreign package" Release
[[ -f "$sandbox/Foreign package/bin/Release/$windows/guest-helper.exe" ]]
[[ ! -e "$sandbox/Foreign package/bin/Debug" ]]
newage_collect.sh --clone --no-managed "$NewAge" "$sandbox/Mixed package" Debug Release
[[ -f "$sandbox/Mixed package/lib/Debug/$lane/libguestnative.so" ]]
[[ -f "$sandbox/Mixed package/bin/Release/$windows/guest-helper.exe" ]]
newage_collect.sh --clone --no-managed --native-lane "$windows" "$NewAge" "$sandbox/Mixed package" Release
expect_failure newage_collect.sh "$NewAge" "$NewAge"
expect_failure newage_collect.sh "$NewAge" "$sandbox/Invalid package" ../Debug
newage_collect.sh --clone --native-lane "$lane" "$NewAge" "$sandbox/Guest package" Debug
mv "$sandbox/Guest package" "$sandbox/Relocated package"
mv "$NewAge" "$sandbox/Offline workspace"
mv "$hybrid_checkout" "$sandbox/Offline hybrid"
package="$sandbox/Relocated package"
env -u LD_LIBRARY_PATH "$package/in_this_context.sh" "Debug/$lane" -- guest-probe
env -u LD_LIBRARY_PATH "$package/in_this_context.sh" "Debug/$lane" --     dotnet GuestHybrid/bin/Debug/net10.0/GuestHybrid.dll
env -u LD_LIBRARY_PATH "$package/in_this_context.sh" "Debug/$lane" --     dotnet GuestConsumer/bin/Debug/net10.0/GuestConsumer.dll
[[ -f "$package/DotNet/Libs/lib/Debug/net10.0/GuestManaged.dll" ]]
[[ -z "$(find "$package" -type l -print -quit)" ]]
[[ ! -e "$package/GuestHybrid/Program.cs" ]]

# Removing the inventory entry leaves Git and local edits on disk.
workspace="$sandbox/Offline workspace"
sed -i '/^GuestPlain|/d' "$workspace/NewAgeRepo.lst"
order="$(NewAge="$workspace" "$workspace/bin/newage_dep_sort.sh" | cut -d'|' -f1)"
if grep -Fxq GuestPlain <<< "$order"; then fail "GuestPlain is still registered."; fi
grep -Fxq GuestConsumer <<< "$order"
[[ "$(git -C "$workspace/GuestPlain" status --porcelain)" == ' M README.md' ]]
printf '%s\n' 'NewAge hospitality verification passed.'
