# Five-extra-Rathalos live check

The user loaded the solo Ancient Forest test and stayed at camp. Read-only inspection of PID8712 found76actor/AI pairs with matching mutual ownership, a stable pool and zero skipped entries.

Six base Rathalos were present: the original em002_00_000 and all five expected msp_00000000 through msp_00000004 tags. All six actors and their AI pointers were distinct; all five added actors changed position between the two reads. One moved far from the initial cluster. This supports five additional live actors at this map-load count, not a universal large-monster limit or dynamic spawning API.

Evidence: artifacts/live/b586e1be34754c1193785e7ec288e905/five-rathalos-result.json, plus its two hashed raw ownership reads. scripts/InspectLiveMonsters.py uses VM_READ/query rights only, verifies the executable and constructor signature and writes no game memory. Its field layouts come from the locally pinned SDK and earlier verified tag-copy research.

The user subsequently confirmed: "Yes they were all there and everything worked fine." Visual presence/behavior is confirmed at this count. Quest-exit cleanup remains pending. The next test is the deferred-slot dynamic proof described in DYNAMIC-PROOF.md; do not repeat a capture-only visit or claim unlimited capacity from this result.
