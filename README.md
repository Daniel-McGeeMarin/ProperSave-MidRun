# ProperSave MidRun

A BepInEx mod for **Risk of Rain 2** that keeps a small, host-owned timeline of run snapshots. It is based on [KingEnderBrine's ProperSave](https://github.com/KingEnderBrine/-RoR2-ProperSave), the actively maintained open-source save mod used by the Risk of Rain 2 community.

## What is saved

- Player inventories, equipment, money, stats, loadouts, and body positions.
- Chest state, including opened and unavailable chests and any pickup already rolled for an unopened chest.
- Scene director interactable credits.
- Combat director monster credits, spawn timer, refunded credits, credits spent, and wave spawn count.
- Existing ProperSave run, artifact, DLC, and modded data.

Enemy transforms are intentionally not saved. The stage is regenerated on load, so exact monster positions are not replayed. Director budgets are restored after scene population to keep future spawning bounded and avoid credit inflation after repeated loads.

## Save timeline

The host writes a snapshot in these cases:

- At the start of each stage.
- Every 90 seconds by default while a stage is active.
- Immediately before the host quits.
- Immediately before a network player leaves, while that player's master and inventory are still available.

The most recent eight snapshots are retained by default. The load tooltip and quit confirmation dialog show the timeline with local timestamps and save reasons. The server console command `ps_save_timeline` prints the same timeline.

Only the host writes snapshots. Clients do not create competing save files. A run's timeline is removed when the run ends.

## Multiplayer support

Only the host needs this mod. A load button is active when the host is in a lobby with the same player set as a compatible snapshot. A snapshot taken before a player leaves remains visible in the host's timeline, but it will only be loadable when the same player set is present.

## Config options

The original ProperSave options remain available.

- `MidRun/MidStageAutosaveIntervalSeconds` controls interval snapshots. Set it to `0` to disable interval snapshots while retaining quit and player-leave snapshots.
- `MidRun/MaxTimelineEntries` controls snapshot retention. At least one entry is always kept.
- `UseCloudStorage`, `CloudStorageSubDirectory`, `SavesDirectory`, and `Resilient` retain their original behavior.

## Building

Requires the .NET 6 SDK and a Risk of Rain 2 install with BepInEx 5.4.1905 or later.

```powershell
.\package.ps1 -GameDir "D:\SteamLibrary\steamapps\common\Risk of Rain 2"
```

## License

MIT, see [LICENSE](LICENSE).
