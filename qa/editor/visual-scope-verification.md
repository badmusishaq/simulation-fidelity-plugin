# Visual scoring scope and coverage verification

Verified 12 December 2026 with Unity 2022.3.6f1 in the isolated `qa/UnityEvaluatorTemp` project.

## Changes

- Project reports label the visual number as automated checks, with a visible qualification that the numeric XFAM total does not certify unassessed visual properties.
- Structured coverage records raster density, texture resolution/mip policy, required Canvas viewport coverage, the nearly uniform output heuristic and optional matched-frame RGB similarity. Disabled, unavailable and legacy aggregate evidence are identified explicitly.
- A separate foldout lists six unassessed areas: aliasing/temporal stability, readability/contrast, material appearance, required world content, lighting correctness and geometry appearance/LOD transitions. These are assessment needs, not recorded tester verdicts; no assessment credit is added to the score.
- Geometry inventory ranges remain diagnostic. Triangle/vertex workload contributes to Performance; counts do not prove visual correctness. The hidden legacy `scoreVisualGeometry` field migrates to `includeLegacyGeometryInventory` for both profile assets and saved run JSON.
- Coverage travels with new scored reports. Historical reports without it disclose that structured coverage was not recorded rather than inventing historic observations.
- Documentation distinguishes measured properties from perceptual assessment and explains why a full automated visual score is not comprehensive Visual Fidelity.

## Verification

The Edit Mode suite passed **217/217 tests** with zero failures. Results are in `visual-coverage-results.xml`.

Regression coverage includes a full automated score with unassessed perceptual properties, unknown texture inventory versus a known mip-policy failure, missing capture data, coverage serialization, real Unity profile-asset migration, saved-run JSON migration, lighting/image-proxy limitations, nearly uniform output reporting and geometry inventory having no appearance-score effect. Existing missing-reference texture/UI regressions remain covered.

`git diff --check` found no whitespace errors. The automated visual formula and its existing weights were preserved; these changes qualify its meaning and expose evidence coverage rather than assigning arbitrary perceptual weights.

## Limits

The live Unity window returned black captures and could not be activated, so interactive layout inspection was unavailable. This verification compiled the Editor/report code and exercised scoring, serialization and migration in the isolated QA project; it did not produce a new gameplay or device capture. No SampleScene scene, gameplay script or rendering asset was modified.

These changes do not implement automatic perceptual understanding or a new tester-assessment entry workflow. The separate assessment list makes those limitations visible instead of awarding implicit passes.
