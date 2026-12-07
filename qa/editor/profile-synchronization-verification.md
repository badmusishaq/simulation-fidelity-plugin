# Procedure profile synchronization verification — 8 December 2026

- Shared Editor model now binds saved outcome checks and replay steps to the selected profile rather than reusing an unrelated window list.
- Save/Discard/Cancel protects unsaved edits on switching, loading, generating and starting capture. Clean buffers follow Inspector/Undo edits. Conflicting saved definitions are not overwritten silently. Unsaved drafts survive closing/reopening within the current Editor session.
- Eight new regression tests cover independent copies, cancellation, discarding, saving to the previous profile, external changes, clearing a profile and capture-time resolution.
- Unity 2022.3.6f1: **116/116 tests passed** (`profile-synchronization-results.xml`).
- Unity 6000.0.29f1, SampleScene: `NewFidelityProfile` automatically loaded **four outcome checks, zero replay steps** after package reload. XFAM's validation reported **8/8 configuration/prerequisite checks valid**. Existing lock/unlock and Animator rules were loaded without recreating them.
- Scene and gameplay script hashes remain unchanged across the 73-file inventory for both test projects.
- Live branch capture is pending tester playback; no gameplay outcome is claimed from configuration validation alone.

## Live tester-led result

Finished through XFAM on 8 December at 00:27:05 local time. The selected profile remained `NewFidelityProfile` with the four saved checks.

- Unlock: Pass (3/3 occurrences).
- Lock: Pass (3/3).
- Animator opens: Pass (3/3).
- Locked re-approach remains closed: Untested (3 incomplete observation windows). Saved evidence: actor left the approach trigger before the state window completed; observed Animator value was False, which alone does not satisfy the required continuous two-second window.
- Coverage 3/4 automated; 0/4 tester-assessed; 1/4 untested.
- Configuration 11/14: Pressure Cube (2) lacks an enabled Collider; (5) has Untagged instead of PickCube; (4) is on layer 0 excluded by mask 4096. Valid alternatives still allowed the three verified outcomes to pass.
- Procedural Fidelity **81.43/100**; total XFAM displayed **91.89/100**.
- Matching companion measurements from this profile: Visual **93.75/100**, Interaction **92.76/100**, Performance **100/100**. Weights 15/35/25/25.

The remaining locked re-approach verdict is not a verified pass. No scene changes or project scripts were introduced.
