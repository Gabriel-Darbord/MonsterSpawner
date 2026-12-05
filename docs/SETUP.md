# MonsterSpawner setup

Python3.14/Tkinter8.6 are available on this PC. The repository contains its prepared native spawn catalog, its own local decoder/tool copies and pinned source references. It does not import another mod or call a personal deployment/profile script.

Configure.cmd edits map/species/extra-count choices. Save and build preset validates the selection and writes config.json plus a new package. Build.cmd rebuilds the saved preset. The tools do not install into the game. An external installer can consume artifacts/package.json and its referenced schema1manifest: files contain relative destinations, absolute package-local sources and SHA256 hashes. Source roots and machine-specific registry entries belong to that external personal installer, not the mod.

Original monsters remain; counts are additional copies. Native setter locations/AI data are preserved. The six ordinary locales are represented; arenas, Guiding Lands and arbitrary relocation are outside this first implementation. Native-template presence is not a guarantee for every quest/rank. Known-bad filenames and special scripted bosses are filtered. The serialization bound is not an engine capacity guarantee.

Run scripts/Build.ps1, python scripts/TestSpawner.py, python scripts/Configure.py --check and python scripts/CheckReferences.py. Tests use local data only and do not prove runtime spawning. The user's personal profile manager owns deployment tests, save backups and installed-file state. No Play/Develop/profile launcher is shipped here.

PrepareAssets.py reads installed game archives without modifying them. It selects native *_stXXX_00.sobj setters and locale lists, verifies source hashes, and records a local catalog. The extractor uses the local MIT MHWNoChunk support files and a hash-checked proprietary decompressor under .tools. Dependencies and extracted game data are ignored by source control and are not redistributable with the source. Fresh-machine dependency bootstrap is not yet automated.

Dynamic in-map spawning requires an additional runtime implementation; see DYNAMIC-SPAWNING.md. A raw SDK allocation/resource load is not a complete spawn lifecycle.
