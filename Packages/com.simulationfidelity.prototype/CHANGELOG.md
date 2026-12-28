# Changelog

## Unreleased

- Show weighted dimension coverage and preserve confirmed mandatory failures when other evidence in the same dimension is missing. Incomplete scores remain pending.

- Report application acceptance separately from weighted XFAM. Capture mandatory dimension verdicts, optional dimension floors and an overall floor with the profile used for each assessment.

- Use the lower of frequency and normalized RMS severity credit for new timing windows. The report includes both credits, worst interval and longest late streak.
- Retain ordered intervals and timing thresholds. Old frequency-only device packets retain their scoring rule.
- Add optional interval and streak limits for timing verdicts and require consistent timing settings across benchmark launches.

## [0.1.0]

### Added

- Unity 2022.3 package with a Bench Assembly example for visual, interaction, procedural, and performance checks.
- Edit Mode profile generation for a selected scene, with configurable input, gameplay, visual, and geometry checks.
- Editor and Development Player capture workflows, report import, and XFAM scoring against approved requirements.
- Serialized scene bindings and explicit registration for spawned procedure participants. Existing profiles retain path-based lookup for unbound entries.
