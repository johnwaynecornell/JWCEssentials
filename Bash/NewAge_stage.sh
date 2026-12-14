#!/bin/bash

Project="$1"
MyReferencePath="$(cygpath "$2")"
SourceDir="$(cd "$3" && pwd)" || exit 1

if [ ! -d "$MyReferencePath" ]; then
    mkdir -p "$MyReferencePath"
    if [  $? -ne 0 ]; then
        echo ERROR directory \"$MyReferencePath\" doesn\'t exist and couldn\'t be created 1>&2
        exit -1
    fi

fi

try_link() {
    echo _______________________________

    O="$MyReferencePath/$1"
    pth="${2:-$SourceDir}"
    I="$pth/$1"
    if [[ -d "$O" && ! -L "$O" ]]; then
        echo "Cannot stage over directory: $O" >&2
        exit 1
    fi

    
    echo "O=$O"
    echo "pth=$pth"
    echo "I=$I"

    pwd


    # A valid existing link already exposes the current output. Replacing
    # it can invalidate downstream reference checks on an unchanged build.
    if [[ -f "$I" && "$I" -ef "$O" ]]; then
        return
    fi

    # Check if the output path already exists as a file or symbolic link and remove it if necessary
    if [ -f "$O" ] || [ -L "$O" ]; then
        verbose.sh rm "$O" || exit 1
    fi

    # Check if the input path exists and create a symbolic link
    if [ -f "$I" ]; then
	echo input exists
        verbose.sh create_symlink.sh "$I" "$O" || exit 1
    fi

    echo _______________________________
}

# A solution can publish an aggregate without claiming any binary names.
if [[ "${4:-}" == --manifest-only ]]; then
    try_link "$Project.cs_proj.json"
    exit $?
fi

try_link "$Project"
try_link "$Project.exe"
try_link "$Project.dll"
try_link "$Project.pdb"
try_link "$Project.deps.json"

# Exec runs in the project directory. Use the authored file directly so
# obsolete copies in bin cannot keep an offering alive after removal.
if [[ -f "$Project.csproj" || -f "$Project.cs_proj.json" ]]; then
    try_link "$Project.cs_proj.json" "$PWD"
else
    try_link "$Project.cs_proj.json"
fi

echo $Project staged

