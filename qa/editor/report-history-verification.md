# Saved report history — 6 December 2026

## Using the history browser

1. Open Window > Simulation Fidelity and select a project profile.
2. Under **Saved report history**, choose a dated entry in **Report history**. The report below becomes a clearly labelled read-only saved preview. Dates use local time; A/M/U denote automated, manual and untested coverage.
3. Enable **Compare saved reports** and select a second entry in **Compare with**. Report A and Report B show configuration, coverage, all four fidelity scores and weights, and total XFAM.
4. Expand the procedure trace and report details below to inspect the selected primary report. Historical tester assessments are readable but cannot be edited.
5. Choose **Current report (live)** to return to the working capture and add assessments. Starting a new capture or project run also returns the primary selection to live.
6. **Refresh history** rescans the selected profile's documents. **Open Reports Folder** reveals its folder in the OS file browser; it does not open a JSON editor.

Loading and comparing never replace latest.json, SessionState evidence, profile settings or scene assets. Duplicate copies are collapsed; changed evidence or companion project measurements remain separate versions. Invalid/unreadable documents are excluded with a visible error. Histories are isolated by project and profile.

Totals combine the selected capture's procedural score with its saved companion project measurements and weights. A historical previous-capture slot can share the newer snapshot's companion measurements; these are not represented as simultaneous measurements. The UI explains this and warns about different procedure definitions, scenes, targets or weights. Reports without sufficient compatible measurements show Pending instead of inventing a total.

## Automated checks

Unity 2022.3.6f1: **70/70 Edit Mode tests passed**, including four added history regressions: duplicate suppression while preserving assessment revisions; read-only loading with original measurement context/weights; rejection of unsafe locations and stale latest selections; empty/project-only history and corrupt-document exclusion. See report-history-results.xml.

## Awesome Platformer live verification

The existing RandFidelityProfile history contained two distinct captures. Both were selectable directly from XFAM without opening their JSON documents.

| Saved capture, local time | Automated | Manual | Untested | Configuration | Procedural | Total XFAM |
|---|---:|---:|---:|---:|---:|---:|
| 6 Dec 2026 11:18:03 | 4/12 | 1/12 | 7/12 | 15/21 | 65.24 | 91.31 |
| 6 Dec 2026 10:49:59 | 4/4 | 0/4 | 0/4 | 8/8 | 100.00 | 100.00 |

Companion Visual/Interaction/Performance measurements were 100, with weights 15/35/25/25. The comparison disclosed different definitions; these scores are not a controlled before/after quality comparison. Historical previews disabled the assessment action. UI reload repopulated the history and retained dropdown selection. Popup dates were kept free of slash characters because Unity treats slashes as submenu separators.

Open Reports Folder opened File Explorer at this profile's UserSettings/XFAM/Reports directory with latest.json selected, without opening it. The stored report checksum and Gameplay scene SHA-256 remained unchanged. No scene edits, project scripts, new gameplay runs or baseline approvals were needed for this history verification.
