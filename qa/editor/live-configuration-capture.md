# SampleScene live configuration capture

Superseded scoring: the provisional configuration issues below were corrected and revalidated through XFAM on 13 December. See `scoring-alignment-verification.md`: Configuration 87.23%, Interaction 50.31, Procedural 65.56 and total XFAM 73.06. Original gameplay evidence remains archived.

Finished using XFAM's **Finish gameplay capture** action after the tester completed the route. Unity exited Play Mode and saved the capture in report history. The Configuration report is expanded in the XFAM window with object failure reasons visible in red. No scene or gameplay script edits were made.

## Recorded results — provisional

| Measurement | Recorded result |
| --- | --- |
| Required object checks | 29/47 valid |
| Combined Configuration | 38/77 valid = 49.35% |
| Connectivity | 100% |
| Automated procedural coverage | 8/30 |
| Remaining procedures | 5 supported untested; 17 unsupported |
| Procedural Fidelity | 50.41/100 |
| Procedural weighted contribution | 12.60/25 points |
| Total XFAM | Pending |

Interaction evidence has 21 scored routes out of 35 required routes; 14 outstanding routes prevent a complete Interaction score and hence the total. Examples include unresolved EventSystem actions. No missing evidence was assigned pass credit.

## Object findings

- Room 1 Pressure Cube (2): required collider missing/disabled, and therefore no eligible contact pair with the pad.
- Room 1 Pressure Cube (5): Untagged instead of required PickCube.
- Room 1 Pressure Cube (4): layer 0 excluded by mask 4096.
- Other correctly configured cubes passed and allowed the pressure-pad outcomes to pass.

Eight recorded procedural passes include Room 1 unlock, lock, open and closed state outcomes; key unlocking; keypad opening; and two level-end door-closed outcomes. This does not establish the separate fresh locked re-approach window: the corresponding approach evidence remains untested.

## Remaining XFAM issues exposed by the run

The saved report also includes invalid scene paths prefixed `Review candidate ·` as failed object requirements. Those unsupported candidates should remain outside scored configuration failures. Player/door collision eligibility also needs investigation for the project's character-controller architecture. Consequently the recorded Configuration and Procedural numbers above are not authoritative corrected scores. They are preserved as observed rather than silently rewritten.

The live scene is 3D. This capture does not verify Rigidbody2D.simulated on a live 2D object, nor does it demonstrate a missing serialized-reference failure; those capabilities were covered by the isolated regression suite. No broader live verification is claimed.
