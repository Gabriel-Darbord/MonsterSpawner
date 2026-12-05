# Credits and source provenance

Monster dropdown icons are copied from the pinned MHW-Randomizer Monster Icons PNG assets, preserving their bytes. Monster artwork is Capcom's; reference packaging is not a blanket redistribution license. Generated local packages are not a public art distribution. artifacts/verification/icon-provenance.json records the exact reference commit, per-icon source path and SHA256. Missing artwork uses a neutral question-mark placeholder, not a different species' icon.

- **ElusiveFluffy/MHW-Randomizer**, commit af6126ff5252633a908fb6b8af9d7f811506f16c: native monster ID/name mappings, known-bad spawn-file facts and the native-map-first approach. PrepareAssets.py reads the pinned QuestData.cs arrays rather than copying the randomizer executable/UI. Its author credits Aradi147's Quest Editor and other tools. Preserve those credits in derivatives. No explicit LICENSE/COPYING file was found in that checkout; no blanket permissive license is asserted.
- **Synthlight/MHW-Editor**, commit3c7b46c310d16bc505ab7c6262860e20c2b9ce00: reference for game-data tooling/format inspection. No executable or editor implementation is incorporated into the package.
- **DaveuRrr/MHW_Research**, commit c9714a908f0eb7886fc94b461e1c95c6de51ebac: SOBJ/SOBJL/cEmSetter serialized-layout research underpinning the sibling's demonstrated spawn overlay. The native setter payload is preserved instead of assigning meanings to unknown fields.
- **JodoZT/MHWNoChunk**, commit427fced319f6e412a49fc5860a8eb4d634ddf10c, MIT: archive/block decoding and key data, adapted through the earlier read-only extractor. Full notice is preserved in third-party/MHWNoChunk.LICENSE. MHWNoChunk credits MHVuze/WorldChunkTool.
- **BeTheMonster**, sibling project: demonstrated extra-Rathalos spawn method, Python extraction/builder code and reversible PowerShell deployment engine. The reuse is local source adaptation; this repository does not import the earlier project or its deployment tools.

Oodle's decompressor is an existing local proprietary tool with recorded hash/URL under .tools/oodle/provenance.json. It is not included in source distribution. Extracted Capcom game resources and generated local overlays stay under ignored artifacts; no game-asset redistribution license is claimed.

