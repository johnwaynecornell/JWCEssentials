# NewAge workspace tooling update · 2026-12-09

After updating your JWCEssentials checkout, refresh the installed workspace commands from a configured shell:

```bash
bash "$NewAge/JWCEssentials/configure.sh" --newage "$NewAge"
```

Dependency acquisition now leaves existing checkouts in place. Continue using `newage_refresh.sh` for synchronization. If you collect packages, put the destination outside the source workspace and use a fresh directory for each release. The [Guest Guide](docs/NewAge-GuestGuide.md) covers optional native-lane selection and package relocation.
