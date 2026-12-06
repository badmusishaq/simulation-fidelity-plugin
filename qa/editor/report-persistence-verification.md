# Report persistence verification

XFAM stores the latest and previous procedure captures, tester-assessment audit trails, and project-result measurements/weights in each Unity project's `UserSettings/XFAM/Reports` folder. This is outside Assets and Library, so report storage neither changes gameplay assets nor depends on retaining Unity's Library cache.

Each profile has an isolated directory identified by a SHA-256 of its profile ID. Documents are versioned and checksummed. Saves write a temporary file, flush it and atomically replace latest.json, retaining a backup of a valid previous document. Immutable revisions are kept under history. Loading rejects unsupported schemas, mismatched identities and corrupt payloads; a valid backup can be restored with an explicit message. A newer schema is not overwritten by this version.

Existing session-only reports migrate when XFAM opens them. Completed captures, checkpoints and tester-assessment changes save automatically. Loading does not rerun gameplay, apply profile settings or modify a scene. Stored observations, scores, weights, target, scene and procedure definitions are restored together. A capture from another scene/target is not silently used as compatible evidence for the displayed project result.

The report window displays whether history was saved or restored. Storage failures are visible in red. Back up UserSettings/XFAM/Reports to retain evidence when moving the project; deleting this folder intentionally removes that local report history. Immutable history files are retained on disk. The subsequent [report history browser](report-history-verification.md) exposes those saved versions and comparisons directly in XFAM.

## Automated verification

Unity 2022.3.6f1: 66/66 tests passed. `report-persistence-results.xml` includes fresh-store round-trip of exact capture/context JSON, automated/manual/untested coverage, tester identity, unchanged weighted total, backup recovery, profile isolation, foreign context rejection, unknown schema/checksum rejection, future-version overwrite protection and safe directory identities. Existing procedural/scoring/collision/animation/respawn tests remain passing.

## Awesome Platformer restart verification

Before shutdown, XFAM migrated the existing capture and Tester_One assessment through the plugin. Stored evidence was inspected read-only:

- Automated 4/12; tester assessed 1/12; untested 7/12.
- Configuration 15/21; Procedural Fidelity 65.238094329834/100.
- Total XFAM 91.3095235824585/100, using stored project measurements and weights 15/35/25/25.
- Tester_One's manual Pass, notes, timestamp and attempt retained; previous capture stored too.

Gameplay had pre-existing unsaved changes. The user resolved those themselves before the restart; the agent neither saved nor discarded that scene work. The on-disk scene hash was recorded after the user confirmed readiness. Unity was closed through File > Exit and reopened in the same project.

After restart, the XFAM window reopened with the same profile and explicitly displayed **Restored saved report history from this project**. The latest capture showed:

| Measurement | Before shutdown | After restart |
| --- | --- | --- |
| Automated coverage | 4/12 | 4/12 |
| Tester-assessed coverage | 1/12 | 1/12 |
| Untested coverage | 7/12 | 7/12 |
| Configuration | 15/21 | 15/21 |
| Procedural Fidelity | 65.24/100 | 65.24/100 |
| Total XFAM | 91.31/100 | 91.31/100 |

The restored attempt still showed automatic passes for coin, damage and frog hand-off; the no-code beetle state check remained automated; unexercised boss damage remained untested. Snail remained **Tester assessed · manual evidence · Pass**, with Tester_One, the original 11:21:13 AM local assessment timestamp, attempt 1, acceptance criteria and original observation notes. The automatic snail observation remained untested, preserving the distinction from human evidence.

The previous four-definition capture restored too, with its original 100/100 score. XFAM retained the warning that its definitions differ from the latest 12-definition capture, so the scores are not directly comparable.

The report archive checksum and capture timestamp were identical before and after restart. The Gameplay file's SHA-256 hash was unchanged across the shutdown/reopen boundary. No scene edits, custom scripts, baseline approvals or gameplay reruns were performed for restoration. The Editor main-window handle changed from 724188 to 134386, confirming a new UI process session rather than a Play Mode or domain reload. The report is left open in Unity.
