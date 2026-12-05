# Lab 3 result: local creation succeeds, friend visibility fails

User reports that their unmodded friend could not see any addition. Trace: artifacts/traces/dynamic-20261107T203935360Z-449b3bf56265453988fceb1334ae376d.jsonl. This loaded 0.6.2-lab3. The preceding short 20:38 trace loaded regular 0.5.2 and contains no spawn experiment. Analysis is reproducible with scripts/AnalyzeCoopTrace.py; the JSON report is under artifacts/verification with the trace's stem.

2026-11-08 correction from user: they attempted all four routes before the friend joined, and the host crashed when the friend joined. Therefore the late-join round is crash-interrupted and cannot be treated as a completed negative-visibility test for each route. The log confirms only three actual second-round activations, as detailed below; attempts at all four routes and completed activations are different observations. Preserve both. Matching host dump recovered locally; see docs/COOP-LATEJOIN-CRASH.md.

Eight local activations were confirmed, preserving earlier tracked additions. They were not merely failed spawn requests.

| Cases | Route | Recorded join-order label | Species |
| --- | --- | --- | --- |
| 1 | A: private/unique | Friend present | Rathian |
| 2, 3 | B: private/original | Friend present | Rathian |
| 4 | C: native/unique | Friend present | Rathian |
| 5 | D: native/original | Friend present | Rathian |
| 6 | C: native/unique | Friend joins after | Rathian |
| 7 | A: private/unique | Friend joins after | Rathalos |
| 8 | C: native/unique | Friend joins after | Rathalos |

Negative visibility buttons were recorded for cases 1, 3 and 5 (5 twice). Cases without individual button markers inherit only the user's overall negative report, not a fabricated per-case trace result. Join order is a user-selected label, not proof of presence. The later native late-join notice and sync burst establish that the late-join path did run, but not the exact friend's actions. B/D were not completed in the second round: the Rathalos templates found there had empty original tags. Two extra batch requests reached resource validation without a case or activation. No repeat of this matrix is needed merely to tidy the record.

All five additions in the first quest received kill requests, death callbacks and destruction callbacks. Native-resource additions were included. Cleanup initially logged five actors remaining, then destruction callbacks followed about 44–50 ms later; that intermediate count is not evidence of a leak. This validates destruction of those killed additions on that quest exit only. The trace ends during the second quest; cleanup of its three living additions is not captured.

## New protocol evidence

At 20:50:06 UTC the lab received cPacketEmLateJoinNotice and captured 74 cPacketEmLateJoinSync serializer invocations. This is materially better evidence than the first lab. The local population after the final spawn was also 74. Serialization is not proof of delivery, acceptance or client creation.

Reviewed native code gives a useful distinction: the serializer's base writes an optional six-byte packet header, then a big-endian uint32 from packet+0x18. Of the 74 captured bodies, the first has the optional header; the remaining bodies are 94 bytes. Their raw uint32 identities are 0x05000000 through 0x05000043, then 0x00000000, 0x00000001, 0x00000002, then 0x05000047, 0x05000048, 0x05000049. No guessed packet decoding is needed for that field; helper disassemblies are saved alongside the packet evidence.

The roster before the final addition shows original large monsters at creation indices 68–70 with largeMonsterSlot 0–2; additions occupy creation indices 71–73 and all report largeMonsterSlot 3. The last three wire values numerically match those creation indices in their low bytes, whereas the three middle wire values match original large-monster slots. This is a correlation, not a proven mapping to actors or a proven interpretation of the high byte. It suggests the native identity classification/lookup deserves investigation before further template/tag variations. Do not directly overwrite actor slot fields or infer a three-monster engine cap.

Correction to an earlier research hypothesis: serializer helper 0x18D6EC0 writes three float components, not a string. Packet+0x30 and +0x40 are serialized through that helper. No template path or setter tag was observed in these late-join payloads. This does not rule out resource metadata being supplied elsewhere.

The next useful work is static tracing of how packet+0x18 is populated and how the receiving late-join handler resolves it, followed by the native quest-enemy registration/announcement path. Changing resource aliases or tags alone did not yield visible additions in this session. Unmodded-client spawning is unresolved, not proven impossible. Do not request another friend session until there is a materially different active mechanism to test.

Analysis/research files only were changed for this result. No build or deployment was needed; profiles, installed game files and stable snapshot remain untouched. The profile freeze remains active.
