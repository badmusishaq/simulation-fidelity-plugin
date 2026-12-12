# Scoring alignment and zero-credit interaction coverage

13 December 2026. Verified with the live SampleScene through XFAM and the isolated Unity 2022.3.6f1 regression project.

## Corrected policies

- Unsupported procedural candidates no longer contribute failed participant/configuration checks. They remain visible as unsupported/untested coverage. Field-only observations without reviewed execution expectations are likewise not configuration failures.
- CharacterController/trigger eligibility no longer requires an extra Rigidbody. Approach actors can explicitly include child components/colliders, consistent with the runtime approach observer. Real disabled colliders, tag and layer exclusions remain failures.
- Every configured required interaction route remains in the scoring denominator. Unverified routes contribute zero with an explicit **Unverified — 0% contribution** row; raw untested observations and coverage are retained. This is a coverage penalty, not a claim of observed gameplay failure.
- Logical actions retain equal weight; response phases share action weight. Unverified alternatives do not multiply the penalty when another binding verifies the same route. An empty requirement set remains unscored; known platform-incompatible missing routes keep their compatibility failure.
- Editor replay, tester-led capture and current player report scoring use the shared interaction scorer. Current player replay packets carry route identities and required routes.

## Saved evidence and live verification

Used **Revalidate configuration and recalculate scores (Edit Mode)** in the live XFAM window. Configuration was read from the current scene without scene mutations. The report explicitly timestamps this new configuration observation separately from the retained gameplay capture. Visual/performance values came from the existing compatible project-profile run; no new gameplay or device run was claimed.

A history bug found during verification dropped session-level interaction arrays when recombining procedure attempts. Recalculation now preserves those arrays. Recovery uses archived input evidence only when capture timestamp, scene, target and exact procedure definition match; it does not borrow evidence from another run. Original versions remain in report history.

| Measurement | Verified result |
| --- | --- |
| Configuration | 41/47 evaluated checks valid, 87.23% |
| Unsupported/review configuration findings excluded | 17 |
| Interaction coverage | 21/35 routes verified, 14 unverified and scored zero |
| Visual automated score, existing run | 93.75/100, 15% weight |
| Interaction Fidelity | 50.31/100, 35% weight |
| Procedural Fidelity | 65.56/100, 25% weight |
| Performance, existing run | 100/100, 25% weight |
| Total XFAM | **73.06/100** |

Procedure execution coverage remains 8/30: 5 supported untested behaviours and 17 unsupported candidates remain uncovered. Recalculation did not manufacture new outcome passes.

Remaining object failures concern Pressure Cube (2)'s disabled/missing collider and contact eligibility, Pressure Cube (5)'s Untagged/PickCube mismatch, and Pressure Cube (4)'s excluded layer. Some appear in distinct configured relationships; each retained row represents its configured requirement. The false Review-candidate paths and Player collision eligibility failures are absent.

## Regression results

**266/266 passed**, zero failures. Machine-readable results: `scoring-alignment-results.xml`.

Regressions cover zero-credit missing/unsupported routes with unchanged labels, action/phase weighting, alternative bindings, Editor/player transport, unsupported participant exclusion, CharacterController and compound actors, configuration refresh without changing original execution evidence, preservation of inputs stored outside attempt packets and strict same-capture archive recovery.

No scene assets or game scripts were edited. Live scoring was applied through XFAM's window and the final numeric report was visibly confirmed in Unity.

Reference for CharacterController's Rigidbody-independent movement and trigger-message support: [Unity CharacterController API](https://docs.unity.cn/Documentation/ScriptReference/CharacterController.html). Pair eligibility remains a configuration check; it does not prove a contact occurred.
