# Existing mod references — 2026-11-06

Implementation update: MonsterSpawner0.1.0now uses the native preset approach described below. PrepareAssets.py adapts native ID/name facts and known-bad filename filtering from the pinned Randomizer; spawner.py generates deterministic overlays using the sibling's demonstrated method.136native combinations across6maps/59species variants build successfully; that is not runtime compatibility proof. Default two-extra-Rathalos preset installed, first runtime check pending. Historical investigation notes follow; current operation is in README.md/docs/SETUP.md.

The user authorized cloning public mod sources as references after asking whether an existing spawner could avoid new development. These sources are local research inputs, not installed mods. No upstream program/build has been executed.

## ElusiveFluffy/MHW-Randomizer

Pinned commit af6126ff5252633a908fb6b8af9d7f811506f16c. Local checkout vendor/references/MHW-Randomizer. [Repository](https://github.com/ElusiveFluffy/MHW-Randomizer), [mod author's source link/credits](https://www.nexusmods.com/monsterhunterworld/mods/6124).

Relevant source:

- [ExpeditionRandomizer.cs](https://github.com/ElusiveFluffy/MHW-Randomizer/blob/af6126ff5252633a908fb6b8af9d7f811506f16c/MHW%20Randomizer/Randomizers/ExpeditionRandomizer.cs): enumerates native quest/enemy/boss .sobj files, filters known problematic entries, edits discoverEmSet.dems expedition selections. This is data generation, not an in-game spawn-any-count API.
- [QuestRandomizer.cs](https://github.com/ElusiveFluffy/MHW-Randomizer/blob/af6126ff5252633a908fb6b8af9d7f811506f16c/MHW%20Randomizer/Randomizers/QuestRandomizer.cs): quest parsing and monster/SOBJ selection. Its MID/MSobj/spawn-chance arrays and parsing loop have seven entries. That is this editor's quest representation; it does NOT establish seven simultaneous actors or an engine-wide capacity limit.
- [QuestData.cs](https://github.com/ElusiveFluffy/MHW-Randomizer/blob/af6126ff5252633a908fb6b8af9d7f811506f16c/MHW%20Randomizer/Data/Quest/QuestData.cs): known-bad spawn-file lists, maps and species identifiers. These are useful investigation leads, not a current-build safety guarantee.
- [Alnk.cs](https://github.com/ElusiveFluffy/MHW-Randomizer/blob/af6126ff5252633a908fb6b8af9d7f811506f16c/MHW%20Randomizer/Monster%20Utility/Alnk.cs): area-link/path manipulation for randomized map support. [Maps.cs](https://github.com/ElusiveFluffy/MHW-Randomizer/blob/af6126ff5252633a908fb6b8af9d7f811506f16c/MHW%20Randomizer/Monster%20Utility/Maps.cs) modifies map blockades. This supports keeping initial MonsterSpawner choices within native locations instead of trying to remove terrain restrictions.
- Viewmodels/RandomizerViewModel.cs credits Aradi147 for Quest Editor source, Synthlight for templates/editor and other tooling authors. We have this derived quest code locally; a standalone Aradi147 repository was not verified during this pass.

No LICENSE/COPYING filename exists in the pinned tree. The Nexus description asks for credit, but that does not by itself settle all code/dependency reuse permissions. Reference only until applicable file-level terms or permission are established.

## Synthlight/MHW-Editor

Pinned commit3c7b46c310d16bc505ab7c6262860e20c2b9ce00. Local checkout vendor/references/MHW-Editor. [Repository](https://github.com/Synthlight/MHW-Editor).

The README identifies a game-data-file editor. Structs, generated templates and010 Templates provide format/serialization reference. It is not the Aradi147 Quest Editor, nor a runtime monster spawner. No LICENSE/COPYING filename was found in the pinned tree; inspect individual notices before incorporating code.

## Existing sibling research

BeTheMonster already has pinned source references for SharpPluginLoader, DaveuRrr/MHW_Research(c9714a9; SOBJ/SOBJL/cEmSetter), JodoZT/MHWNoChunk(427fced; extraction, MIT) and action research. Relevant creation evidence and SDK references have been copied/pinned locally; this repository does not depend on another mod folder. Avoid claiming these were newly discovered or installing a different loader. Its successful spawn fixture modifies a native small-enemy list to reference one distinct Rathalos setter, preserving native spawn data. More instances/species and capacity still need validation.

## Decision checkpoint

There is useful existing quest/spawn-file code to study. No inspected source establishes a drop-in World tool offering arbitrary live monster choice and unrestricted counts. Next investigate whether deterministic selection of native spawn resources plus unique instance tags can meet the simple preset use case; compare that with using an existing quest editor directly. Do not begin a new runtime injection framework merely because the old walking diagnostic was difficult.

