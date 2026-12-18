# MonsterSpawner

MonsterSpawner has an experimental in-game monster selector and on-demand spawn action. F7/F8 select a native template for the current map; F6 allocates and activates a new stage-owned holder. No species/count preset or reserved slots are used. Version 0.3.1 created six additional Rathalos, one Rathian and one Pukei-Pukei, then crashed during the next request in the AI behavior-target allocator. Version 0.3.2 adds behavior-pool preflight and allocation guards; runtime validation of those guards is pending. See docs/ON-DEMAND.md. The earlier five-slot creation/quest-exit cleanup proof succeeded.

Controller (0.5.8): L3+R3 opens and closes SharpPluginLoader's F9 menu with the controller alone (D-pad moves, A selects, B back, Y resets a slider, LB/RB fine/fast steps, View+D-pad reaches the spawner window); the game ignores the controller meanwhile. Same in BeTheMonster and HunterTools; own copy in `src/MonsterSpawner/GamepadMenu.cs` and `PadRules.cs`. See docs/CONTROLLER-MENU.md. Not tried in game.

Typed sliders (0.5.7): the opacity sliders take a typed value (double-click, or Ctrl+click) and reset on right-click, as in BeTheMonster and HunterTools (own copy in `src/MonsterSpawner/Slider.cs`).

Free cursor (0.5.5): hold < (the key left of W on AZERTY) for a free mouse cursor, to click this window or any other mod window without the F9 menu; same key and behaviour in BeTheMonster and HunterTools, own copy in `src/MonsterSpawner/FreeCursor.cs`. It never shows or hides a window. Since 0.5.6 it draws an invisible full-screen window (behind all others, focused when < goes down, one window shared by the three mods), so SharpPluginLoader's own mouse hook stops the game re-centring the cursor at the right moment; 0.5.5 wrote the centring flag from the render thread, too late, and the cursor stayed centred.

Window (0.5.3): the spawner window has the dark, amber-accented look of the user's other mods (own copy in `src/MonsterSpawner/WindowLook.cs`, no cross-repository reference). F10 or its X hides it; SharpPluginLoader's F9 menu has a MonsterSpawner > Window section with show/hide, background and text opacity and reset. Visibility, opacity and the dragged position are saved in `%APPDATA%\MonsterSpawner\window.json`, outside the game folder. Controls and spawning are unchanged. The co-op lab variant compiles with the same source but its packages were not rebuilt.

Spawn problems (0.5.4): a problem found before the game is asked to create the monster (map changed, template refused, game manager not ready, capacity) now refuses only that request; spawning stays available. If the game creates something but the result does not fully match expectations, spawning waits on that map only, until you change area or click "Allow spawning again". Earlier versions switched spawning off for the whole game session. A monster that was created and whose species/variant/tag read back differently is now counted as spawned and the difference is logged (`activation_result` has `actualType`, `actualVariant`, `actualTag`): on 2026-12-05 a Blackveil Vaal Hazak spawned in the hub was created but stopped all spawning under 0.5.3.

Live map-load result: five extra Rathalos had distinct actors/AI alongside the original. All five moved, and the user confirmed they appeared and worked fine. Cleanup remains pending; see docs/FIVE-RATHALOS-RESULT.md.

## Build a preset

Build.cmd builds the plugin and complete native template catalog. Configure.cmd shows the in-game controls and a rebuild button in on-demand mode. These tools only create this project's package; installation/profile switching is a separate personal-computer concern. Legacy map-load preset generation remains available in scripts/spawner.py for explicit non-on-demand configs.

The catalog currently has136native monster/map templates covering59species/variants across six maps. This is serialization coverage, not runtime compatibility proof. Extra counts and species require runtime validation. No unlimited simultaneous-engine capacity is claimed. Each build preserves original list entries and all setter bytes except existing nonempty identity tags; empty-tag setters remain byte-identical, with distinct resource paths per copy.

Packages are immutable folders under artifacts/builds. artifacts/package.json points to the latest package manifest, which records every output path and hash. config.json records the chosen preset; the current stress-test selection is five extra Ancient Forest Rathalos. All extracted game data, native research, dependency checkouts and tools are local to this repository. Nothing imports or calls another mod repository.

## Verification and references

Run python scripts/TestSpawner.py and python scripts/Configure.py --check. Tests verify every catalog entry, mixed species/counts, unique resources/tags, byte preservation, deterministic output and invalid-input rejection. These do not launch the game.

Pinned references are recorded in references.lock.json and verified by scripts/CheckReferences.py. THIRD-PARTY-NOTICES.md credits the Randomizer metadata, MHWNoChunk decoding and native format research. docs/REFERENCE-NOTES.md records source findings; docs/SETUP.md describes local dependencies and package use.

Mod repositories contain their own builds and data. A personal profile manager may consume their manifests, but profile code, registry paths, ownership inventories and save backups do not belong in either repository. Different spawn overlays can conflict on the same original list and must be selected exclusively or explicitly merged by the installer.
