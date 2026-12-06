# No-code procedure tracking and tester evidence

## Evidence model

XFAM keeps supported automatic outcomes, user-configured no-code outcomes, tester assessments and unresolved discoveries in the same procedure report, with separate evidence labels.

Coverage uses one denominator: the definitions in the captured profile. Each definition appears in exactly one category:

- Automated: a recorded automatic pass or fail, including user-configured no-code checks.
- Tester assessed: no automatic verdict exists, but the definition has acceptance criteria and a valid tester assessment.
- Untested: neither type of verified evidence exists. Discovered candidates default to Needs review and remain visible.

Coverage measures which definitions have evidence, not which ones passed. It is not proof that every procedure in the game was discovered.

The implementation never replaces an automatic verdict with a manual one. Tester name, notes, evidence reference, UTC timestamp (displayed locally), session, attempt and credit are stored alongside the original observation. An assessment is appended to a completed attempt; it does not manufacture an event, runtime order or prerequisite pass. A failed assessment remains in the session audit and is retained for scoring.

## First use

1. In XFAM, open Gameplay procedure setup and optional replay > Discovered procedure steps > Refresh discovery. Save to profile if retaining the generated list.
2. Open Gameplay outcome checks > Configure discovered tracking. Choose a discovered behaviour. The source evidence explains why it was found and whether XFAM supports automatic execution verification.
3. For a no-code check, choose No Code, select the scene object and component, then choose the state and expected value. Supported states include boolean fields, integer equality/bounds, object activity, component enabled state and Animator state names. Define precise acceptance criteria, select capture start or a supported event, choose the window and optional hold requirement, then review and save the expectation.
4. For an assessment that requires a person, choose Tester and enter acceptance criteria before capture. Save tracking to profile. Leave other candidates as Needs review.
5. Start tester-led capture, exercise the intended behaviour, then use Finish gameplay capture in XFAM.
6. In Gameplay procedure trace, choose Assess unverified behaviours (manual evidence). Select the attempt and eligible behaviour, enter tester name and actual observations, choose Pass, Partial or Fail and optionally add an evidence reference. Record the assessment. Leaving without saving keeps it untested.
7. Inspect Automated / Tester assessed / Untested coverage and the evidence label on each outcome. Per-attempt records remain available.

A no-code state predicate is only as broad as its configured acceptance criterion. Checking that a script is enabled does not establish that its entire collision procedure is correct. More complex procedures need additional outcome definitions or a tester assessment.

## Scoring

The existing procedural model remains 40% configuration + 20% prerequisite validation + 40% execution, with the existing execution penalties. Execution credit is now the sum of automatic passes (1), automatic failures (0), and valid tester credits (Pass 1; Fail 0; Partial explicitly selected between 0 and 1), divided by all captured definitions. Untested definitions receive no execution credit. Reports explicitly disclose when a score includes manual evidence. The usual project weights then determine its contribution to total XFAM.

Prerequisite validation checks the configured graph; a graph with no prerequisite edges is not evidence that all gameplay hand-offs are connected. Manual evidence cannot satisfy automated prerequisite order checks. Unconfigured candidates remain untested in configuration too, rather than being silently treated as valid.

## Regression verification

Unity 2022.3.6f1: **60/60 tests passed**, 6 December 2026. Artifact: procedure-evidence-results.xml. New cases cover no-code state readers, failed predicates, manual pass/partial/fail scoring, required assessment notes, immutable automatic failures, unresolved candidates, exclusive mixed coverage, JSON round-trip and manual/automatic prerequisite isolation. Existing collision, coroutine, animation, scoring and respawn regressions also passed.

## Live Awesome Platformer verification

Verified through XFAM on **6 December 2026**, Unity 2022.3.6f1 / Direct3D11 / StandaloneWindows64 in Editor Play Mode. Profile definitions were configured and saved through the new tracking window. No scene edits or project scripts were used.

Discovery produced 12 definitions: the existing four supported outcomes plus eight unsupported callback/coroutine candidates. Snail.OnTriggerEnter2D was configured for tester assessment with criteria: first bullet stuns/stops the snail; second bullet deactivates it. Beetle.OnTriggerEnter2D was configured as a narrower no-code check: SnailScript remains enabled throughout the first two seconds of capture. Six remaining candidates were left Needs review.

The capture displays **12/6/2026 11:18:03 AM local time**, one attempt lasting 126.63 seconds and 1,056 underlying event observations. XFAM ended it through Finish gameplay capture.

| Measurement | Before tester assessment | After tester assessment |
| --- | --- | --- |
| Automated coverage | 4/12 (33.33%) | 4/12 (33.33%) |
| Tester-assessed coverage | 0/12 | 1/12 (8.33%) |
| Untested coverage | 8/12 (66.67%) | 7/12 (58.33%) |
| Configuration | 15/21 (71.43%) | 15/21 (71.43%) |
| Prerequisite validation | 100% | 100% |
| Procedural Fidelity | 61.90/100 | 65.24/100 |
| Total XFAM | 90.48/100 | 91.31/100 |

Automated passes were coin collection (0 → 1), player damage (3 → 2), the frog jump/animation hand-off, and the no-code beetle script enabled-state check. Boss damage was not exercised during this short route and remained untested. The other six unsupported candidates also remained untested. No order violations, timeouts or runtime errors were reported.

The human tester replied: “The test passed. Tester name - Tester_One.” That result was entered through Assess unverified behaviours as a manual Pass, with notes explicitly attributing the verdict to the human tester. The report displayed Tester_One, attempt 1, 100% credit, acceptance criteria, notes and local assessment time **11:21:13 AM**. The underlying automatic observation remained untested; it was not rewritten into an automated pass.

The other fidelity scores reuse the same-day project-profile measurements (Visual 100, Interaction 100, Performance 100), weights 15/35/25/25. They were not recaptured by this tester-led procedure run. Before manual evidence, procedural score is 40% × 15/21 + 20% × 1 + 40% × 4/12. After the manual Pass, execution credit becomes 5/12. Total XFAM is 75 + 25% × the procedural percentage.

The lower configuration fraction reflects six unconfigured candidates with untested configuration, not six proven broken objects. The expanded 12-definition report is not directly comparable to the earlier four-definition 100% report; the UI now warns when compared definitions differ. Discovery increases visibility and the denominator rather than silently preserving complete-coverage claims.

At this initial verification, reports used Editor SessionState. This limitation is now superseded by automatic project-local persistence; see report-persistence-verification.md for the completed restart verification and storage location.
