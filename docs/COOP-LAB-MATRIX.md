# Co-op lab 3: active identity experiments

Prepared version: 0.6.2-lab3. Not installed. Do not install or switch profiles while the user's no-install instruction remains active. The preserved 0.5.1 release is unchanged.

The first observer lab did not synchronize additions for an unmodded friend. This build adds four active local spawn routes to isolate two potential identity differences. It does not yet send native monster announcements or implement every conceivable replication approach.

| Route | Resource used | Setter identity tag |
| --- | --- | --- |
| A, control | Private catalog alias | New unique tag |
| B | Private catalog alias | Original template tag |
| C | Already registered native resource | New unique tag |
| D | Already registered native resource | Original template tag |

All routes use the existing normal whole-resource activation routine. C/D find a matching species/variant resource already registered by the current scene; they refuse if none is found. They do not silently load a substitute. Select an original quest monster for those routes. B/D may create duplicate native tags; whether those tags influence client identity resolution is an unproven hypothesis. Creation index and large-monster slot are logged read-only, never assigned or overwritten.

The route is captured when a batch starts. Native source tags temporarily changed by C are restored after synchronous activation, as in the existing private alias path. C/D retain their own AddRef and release it during cleanup, but deliberately skip whole-resource removal: that operation would remove original quest holders sharing the resource. Reclamation of the added native-resource holders is delegated to scene teardown and needs runtime observation. Do not claim native ownership/cleanup is proven by compilation. An original quest monster disappearing or changing behavior is a failed experiment worth recording.

## Next combined test, when installation is authorized

Use a private quest with a consenting friend. Count 1 is for clear case identification, not a reduced monster cap. Leave Spawn paused off.

1. With your friend present, select the original quest species and Join order: Friend already present.
2. Choose A, spawn once, ask your friend whether the extra monster is visible, then click Friend sees it or Friend cannot see it. Repeat for B, C and D. Refusals are recorded separately.
3. Ask your friend to leave. Select Friend joins after spawning and repeat the routes. Each successful spawn gets a numbered case in the trace. Note these case numbers and routes before the friend rejoins.
4. Have the friend rejoin and inspect the additions. Set Result case to each recorded number and use the visibility buttons. Use Snapshot identities after rejoining. If you cannot distinguish the extras, report that uncertainty rather than marking all cases visible.
5. Leave the quest normally. Check that original monsters remained and that added actors disappear on scene exit. Keep the game open for log inspection if requested; no repeated restart is needed between routes.

F10 hides/reopens the window; X hides it too. Native traffic capture runs independently of window visibility. The Join order menu labels the procedure for the trace; it does not make anyone join or leave. Spawned/Alive/Corpses, pause/resume, kill, recall, full catalog and existing capacity guards remain available. No population cap was lowered.

## Remaining approaches

Native quest/expedition slot activation, native enemy announcement/late-join setup, and replacement of an already shared monster identity still require a verified native entry path. They are not implemented controls in this build. The lab observes enemy/quest packet metadata and the eight reviewed serializer families, forwarding original traffic unchanged. It does not guess protocol fields, replay captured packets or send custom messages to an unmodded client.

A mod on every client is a separate possible design requiring authoritative identity, AI, damage and lifecycle synchronization. Independent copies on each machine would not establish that synchronization.

Build: scripts/BuildCoopLab.ps1. Verification: scripts/VerifyCoopLab.ps1 and tools/SlotChecks. These establish packaging, managed callback wiring and policy combinations only; visibility, native ownership and cleanup require the actual co-op test.
