# NewAge workspace revision navigation

Reconfigure a current JWCEssentials checkout to install `newage_seek.sh` for this workspace. The command uses Git and Python 3.9 or later.

Use `newage_seek.sh read Release.json` to record exact Git revisions and `newage_seek.sh seek Release.json --dry-run` to preview a visit. Use `newage_seek.sh status` while pinned and `newage_seek.sh restore` before updating development branches. Configuration, build, test and collection remain available while visiting pinned revisions.

Run `bash in_this_context.sh status` from a workspace or package root to see its native lanes. The [revision navigation guide](docs/NewAge-Seek.md) includes the SlideScramble release workflow and recovery using ordinary Git commands.
