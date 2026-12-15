# NewAge native requirements and application inspection

**Rebuild the managed tools before querying updated manifests.** Older
readers reject the `native` field anywhere in the selected catalog, even
when you request an unrelated offering. Existing consumer projects and
manifests need no migration.

In a configured NewAge workspace with current native builds, first check
that participating repositories are on their intended branches tracking
the updated main branches. From the workspace context, run the following
for Debug. Substitute Release if appropriate.

```bash
newage_refresh.sh &&
newage_all_build_managed.sh Debug
```

Refresh updates the current branches. The managed build runs in dependency
order, starting with JWCEssentials before its consumers. This update alone
requires no native rebuild.

Try `newage_csproj list --native` to find offerings and `newage_csproj check --all`
to verify staged files. Mercury identifies UltraNumber.dll. AnsiEffectSniffer
inherits the JWCEssentials native library through its existing include.

See the [application packaging walkthrough](docs/CSProj-Manifests.md#plan-a-package-from-a-build-directory)
to compare build outputs, declared requirements and available staged files.
