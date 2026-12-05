# Co-op through shared spawn files (research, 2026-12-05)

The user asked whether MonsterSpawner can ever work in multiplayer, after a
friend again saw none of the monsters spawned with regular 0.5.2 (traces of
2026-12-05 14:32Z and 14:51Z, written to the old
`Documents\MonsterHunderWorld-Mods\MonsterSpawner\artifacts\traces` because
that installed package still carried the pre-move trace path). This note
looks at the route where **every player installs the same spawn files**,
instead of the host creating monsters at runtime.

## Why runtime spawning cannot be seen by others

Lab 3 (docs/COOP-LAB-RESULT-3.md) captured the 74 `cPacketEmLateJoinSync`
bodies the host sent to a joining friend. Their identity field was
`0x05000000 | creation index` for ordinary actors, and the large-monster slot
(0, 1, 2) for the quest's own monsters. Our additions went out as creation
indices 71 to 73: the friend's game had only 71 actors, so those identities
named nothing there. This is a correlation from one capture, not a decoded
protocol, but it fits every result so far: whatever we add at runtime exists
only on the host, so the identity the host sends has no actor on the
friend's side.

## Why shared files might work

Two file-based ways put the same monsters into every player's scene before
any network traffic, in the same order:

1. **Map spawn list overlay** (MonsterSpawner 0.1, `scripts/spawner.py`,
   still in the repo). Adds entries to `quest/enemy/zako/zako_stXXX_00.sobjl`,
   the map's own list, each pointing to a copied native setter
   (`quest/enemy/boss/msp_…sobj`). Solo test: five extra Rathalos in Ancient
   Forest, all present and behaving (docs/FIVE-RATHALOS-RESULT.md). If every
   player loads the same list, the extra monsters get the same creation
   indices everywhere, so `0x05000000 | index` would name the same monster on
   every machine. Untested in multiplayer.
2. **Quest file** (`quest/questData_NNNNN.mib`, replacing an existing optional
   quest, as the pinned MHW-Randomizer does). A quest has seven monster slots
   (species, setter, size, health/attack multipliers). These use the game's
   own quest-monster path, the one that already syncs. Community evidence: a
   Nexus custom-quest pack (mod 5461) states its quests work in multiplayer
   when friends download the same files. Limit: seven monsters per quest,
   chosen in advance; the .mib is Blowfish-encrypted (the Randomizer source
   shows the format).

Both give up live spawning: the monsters are chosen before the map loads.
That is inherent: a live spawn could only match on every machine if all of
them created it in the same order at the same moment, which needs our own
sync on every client.

## Open questions only a test answers

- Do ongoing updates (position, AI, damage, death) use the same index
  identity as late join? Late join is the only packet family we captured.
- Does a large monster from a zako list get treated as a large monster for
  targeting, rewards and quest end on all machines?
- The 2026-11-07 late-join crash (drop-state list overflow, guarded only in
  lab 0.6.3) was triggered with many extra monsters; a shared-file preset can
  hit it too. Keep the first test to one or two extras.
- Whether the game reads these loose nativePC files without a plugin loader
  on the friend's side (MHW file mods normally need none; not checked here).

## Proposed single test (needs the user and a consenting friend)

Package: map spawn list overlay for Ancient Forest with **one** extra base
Rathalos, no DLL, no plugin. Same files on both machines. Its own package
pointer (like the co-op lab), never `artifacts/package.json`, so the
on-demand build and profiles are untouched.

1. Both install the overlay; the host disables MonsterSpawner's DLL so the
   test isolates the files (HunterTools may stay).
2. Host an Ancient Forest expedition or optional quest; friend joins at the
   start. Both look for two Rathalos at once: same places, same moves?
3. Hit the extra one: does the friend see the flinch/health effects, and does
   it die and carve for both?
4. Friend leaves and rejoins mid-hunt (late-join path).
5. If it works with one, a second session can try a quest file with up to
   seven chosen monsters.

## Distribution constraint

The overlay files are modified game files (a copied setter with a new tag and
the map's list with extra entries). This repository's rule is to never
distribute extracted game data. Giving them to a friend therefore needs the
user's explicit decision, or a small generator the friend runs against their
own game files (the game ships the decompressor it needs). Not decided.
