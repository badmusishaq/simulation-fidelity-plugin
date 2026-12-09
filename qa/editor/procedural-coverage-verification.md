# Coverage support breakdown — 9 December 2026

Implemented shared coverage classification using the definitions stored with each capture. Current profile or scene changes do not redefine archived support. Missing or mismatched definitions are labelled support unknown. The existing automated/manual/total untested counts are retained, alongside supported untested, unsupported/needs review, awaiting tester and unknown counts. Scores and verdicts are unchanged.

## SampleScene: the remaining 23

**17 unsupported / needs review**:

- 9 Door callback candidates: OnTriggerEnter, OnTriggerStay and OnTriggerExit on each of Trigger Detection/DoorTrigger, Level Entities/Level_Room_0/Double_door, and Level Entities/Level_Room_1/DoorTrigger.
- 4 PressurePad collision callback candidates: OnCollisionEnter and OnCollisionExit on PickAndDrop/Pressure Pad and Level Entities/Level_Room_1/Puzzles_Room_1/Pressure Pad.
- DoorKey.OnTriggerEnter on Level Entities/Level_Room_0/Key (1).
- LevelTrigger.OnTriggerEnter on Level_Room_1/LevelTrigger and Level_Room_2/LevelTrigger (1) (2).
- Unreviewed diagnostic Enemy.currentTarget observation on Enemies/Enemy (1) (1).

A source callback candidate is not the same check as its supported event-to-outcome adapter. Some callback internals remain unsupported even when the resulting key/door hand-off was verified.

**6 supported but untested**:

1. PickAndDrop/Pressure Pad OnCubePlaced → Trigger Detection/DoorTrigger.isLocked False: trigger not observed.
2. The same pad OnCubeRemoved → that door's isLocked True: trigger not observed.
3. The same pad's entrance/open-state check for Player → Trigger Detection/DoorParent Animator.isOpen True: trigger not observed.
4. The same entrance/open-state check for Robot: trigger not observed.
5. Room 1 pad → Exit_door open-state check for Robot: pad event observed, but no completed Robot approach/state window.
6. Managers/LevelManagers/Level_1.onLevelEnd → Room 1 Exit_door Animator.isOpen False: trigger not observed.

Awaiting tester: 0. Support unknown: 0. Automated measured: 7/30. Total remaining: 23/30. Procedural Fidelity remains **65.58/100** and total XFAM **87.93/100**.

## Verification

Unity 2022.3.6f1: **145/145 tests passed** (`procedural-coverage-results.xml`). Includes snapshot mismatch/missing definitions, supported vs unsupported classification, incomplete no-code tracking, awaiting manual assessment, retained pass/fail evidence, actor identity, trigger evidence and non-mutation.

Unity 6000.0.29f1: inspected the saved SampleScene report through XFAM. Opened Coverage breakdown, Supported but untested (6), and Unsupported / needs review (17). Verified actor-specific Player/Robot rows, Room 1 trigger-observed reason, unplayed trigger reasons, and unsupported source evidence with wrapped text. No new gameplay run or scene edits. The 73-file scene/gameplay-script hash inventory has zero changes.
