# Malformed visual reference validation

12 December 2026.

VisualOutputScore now validates approved texture entries before comparing inventories. Null entries, missing/blank identities and non-positive width or height invalidate the reference. The result is Untested, with no numerical visual score, a request to capture or repair the reference, and explicit failed validation observations identifying the offending entry. Mixed valid and invalid entries cannot silently shrink the reference requirements. A genuinely empty, complete reference remains valid; existing missing-texture and UI-coverage scoring is unchanged.

Verification: 210/210 Unity 2022.3.6f1 Edit Mode regression tests passed in the isolated QA project. Cases include zero/negative dimensions, null/empty/whitespace identities, null entries mixed with valid matches, and a legitimate empty reference. Existing missing-texture and required-UI regressions also passed. Results: `visual-reference-validation-results.xml`.

This is a package scoring and test change; no project scene, visual baseline or gameplay asset was edited. Live scene/player captures were not required for this pure scoring validation change.
