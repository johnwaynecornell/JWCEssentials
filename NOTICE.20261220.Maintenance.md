# Maintenance — managed project tooling and interop

This maintenance update clarifies nullable contracts in the CSProj tools,
reports missing required XML structure, and checks for a zero native hasher
handle before using it. Optional values and null UTF-8 input retain their
existing meaning. No native ABI change or project-manifest migration is
required. Recompile managed consumers to pick up nullable annotations.

After updating an independent checkout in a configured NewAge shell:

```bash
newage_build_managed.sh JWCEssentials Debug
```

Existing current native JWCEssentials and Mercury builds may be reused.
Rebuild downstream managed consumers as needed.

For a complete configured NewAge workspace, check that participating
repositories are on the intended branches, then run:

```bash
newage_refresh.sh &&
newage_all_build_coordinated.sh Debug
```

Substitute Release or Both for the lanes you consume. Keep staged artifacts
consistent with the checked-out revisions. The maintainer verified the
maintenance branches on Windows and Linux under Wayland.
