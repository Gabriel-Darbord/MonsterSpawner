# Co-op lab 4: next friend session

Prepared 0.6.3-lab4. Nothing installed; profile freeze remains active. Deployment must be explicitly authorized before using these staged packages. Do not deploy both variants together. No friend-side installation is required for these diagnostic tests; visibility is still unproven.

## What changed

The last join crash has a concrete explanation, reproduced offline by scripts/ResearchLateJoinCrash.py. Native producer 0x1A60800 constructs four DropPop packets of stride 0x30, followed by a count at +0xC0. Helper 0x1BB2860 appends without checking capacity. In the dump, the outer packet batch has six entries. Its fifth entry points exactly to the DropPop counter, whose value 6 becomes the invalid vtable at fault 0xAF3F62. The saved-context address equality and byte value are verified in artifacts/crashes/latejoin-20261107T205009Z/drop-overflow-proof.json. This establishes this particular overflow; it does not establish that every join crash or replication failure has the same cause.

Both new packages guard that append at four entries, preserving ordinary appends below the boundary. Excess drop-state entries are omitted; excess monsters remain. Clients may miss drop-state information associated with omitted entries. This does not announce or synchronize extra monsters and does not reduce the world population cap. Native prefix, executable hash, sole call site and four-entry layout are checked against the reviewed game image. The actual runtime fix remains unvalidated.

Startup variants use the same DLL and differ only in CoopLab.settings.json:

| Package pointer | Added serializer hooks | Drop list guard |
| --- | --- | --- |
| artifacts/coop-lab/package.json | None | On |
| artifacts/coop-lab-observer/package.json | Seven reviewed serializer entry points | On |

The no-serializer variant still uses the ordinary spawner hooks, this new guard and the loader's managed packet callbacks. It is specifically a control for the added serializer hooks, not a completely uninstrumented game. The on-screen heading and startup trace identify the variant. Capture off does not uninstall hooks. Changing startup variants requires closing/restarting the game; do not hot-swap a loaded DLL or edit the personal registry from this repository. The observer package is staged but no new personal profile has been registered.

## Short session plan

Start with the no-serializer variant after deployment is authorized. Use a private quest, Count controls as set by the trial buttons, and a normal quest species. Default route A is the comparison route. F10 hides/reopens the window; there are no timed handoffs.

1. Host loads the quest alone. Leave your friend out of the quest initially. Select Join check: No additions and click Start join check. This spawns nothing.
2. Friend joins. Click Joined normally once they are in, or Join failed if they cannot join. If the host crashes, stop that comparison and report the crash; it will have a durable trial-start marker. Do not spend further visits spawning into a broken baseline.
3. Friend leaves the quest; host stays. Select route A and One addition, then Start join check. It sets count 1 and unpaused spawning. Wait for the persistent Friend: join now message. A refusal says not to join for that trial.
4. Friend rejoins. Record Joined normally, then Extra visible or Extra invisible after inspecting the addition. Result trial identifies the numbered trial, and a persistent line confirms the recorded result. Record visibility separately from successful joining.
5. If that completes without a crash and time permits: both leave the quest. Host enters a fresh quest alone, selects Three additions and Start join check. Friend joins after confirmation. Record join and visibility, and note whether Overflow skips increased. This exercises the identified overflow without mixing routes or guessing a monster limit. Three additions may not trigger drop-state overflow in every context; the skip counter establishes whether this run did.
6. Leave the quest normally so cleanup is recorded. Keep the game open if live inspection is requested. No restart is needed between these quest comparisons.

Only if time remains, repeat the same plan with the serializer-observer package in a second launch. This adds one startup comparison rather than a restart for every spawn route. If the no-serializer variant crashes, preserve that evidence and investigate before committing the friend's time to more variations. A three-addition trial is optional; a complete no-addition/one-addition comparison is the priority.

No need to repeat the entire A/B/C/D matrix, combine duplicate tags, raise counts arbitrarily or install the existing local-only mod on your friend's PC. The route selector remains for targeted follow-ups if the new evidence warrants them. Native shared-slot replacement and a client-side replication mod are not implemented in this build.

## Records and verification

Trial starts, spawn outcomes, received native join notices, manual join/visibility outcomes and drop-overflow skips are recorded independently. Trace files auto-flush; the last unfinished trial remains identifiable after a crash. An absent quest-exit record is not itself classified as a crash. AnalyzeCoopTrace.py now reports trials as well as individual spawns and late-join wire identities.

BuildCoopLab.ps1 creates both packages without installation. VerifyCoopLab.ps1 checks eleven callbacks against the matching staged loader Core. SlotChecks covers startup defaults, all four route policies and the drop-sync boundary including count 4 and the observed count 6. Package verification checks every payload hash and compares both variants. These are offline checks; friend visibility, drop behavior and runtime crash prevention need the session above.
