# Dynamic in-map spawning

The requested experience is an in-game selection of species/count followed by spawning while the map is already loaded. Version0.1.0does not do this: its desktop editor writes resource overlays that the normal map loader activates. That was a reuse of an already demonstrated method, not proof of live spawning.

Current result: 0.2.1 successfully defers five native stage-owned slots and releases them individually during play, with distinct actor/AI identities and all five destruction callbacks after quest exit. See DYNAMIC-PROOF.md and artifacts/verification/dynamic-0.2.1-result.json. The remaining gap is allocation/registration of additional stage-owned slots and compatible template loading on demand. Historical unresolved lists below predate that successful bounded test. A fixed multi-species reserve could simulate a menu, but the user wants species/count decisions during the mission, not pre-launch configuration.

The repository now contains its own pinned SharpPluginLoader source at e9ebb5989e4b8288d7461ed50907ebefb2ac40d2 and local copies of the reviewed native creation evidence. scripts/ResearchDynamicSpawn.py checks/summarizes these without invoking game code.

Confirmed: ResourceManager.GetResource loads/retrieves a resource by type/path, and MtDti.CreateInstance allocates an object. Neither completes a monster's scene lifecycle. The native cEmSetter dispatch performs manager calls plus per-instance setup; actor and AI creation are separate. The dispatcher result is not established as a Monster pointer. A128entry observed pool includes small-monster AI and does not establish a large-monster capacity.

Still unresolved: stage/setter ownership, registration/update/collision setup, limits, partial-creation rollback and safe teardown. Directly calling the constructor or loading a .sobj would skip or fail to establish those steps.

Next engineering work is to trace/validate the normal setter activation and registration path, then implement one controlled spawn with cleanup before exposing species/count selection. Existing map-load preset tests cannot establish that API. No additional manual capture-only quest is requested for this static investigation.
