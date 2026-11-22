# Simulation Fidelity for Unity

This local Unity package runs the bench assembly scenario and displays evidence for visual, interaction, procedural, and performance checks. The first release is a prototype for the bundled scenario.

## Run in Unity

1. In a Unity 2022.3 or newer project, open **Window → Package Manager**, choose **Add package from disk**, and select this folder's `package.json`. Unity 6 labels the action **Install package from disk** in some versions.
2. Open **Window → Simulation Fidelity**. Leave **Report target** on **Active build target** or choose a target for the report. The picker leaves the project's build target and settings intact.
3. Click **Run in Editor**. The package opens its bundled `Sample/BenchAssembly.unity` scene in Play Mode and runs the baseline and four variants. Keep Game view visible for screenshot capture. The suite returns to Edit Mode and opens the report.
4. For each visual check, click **View screenshot** and mark **Cue visible** if both the arrow and notch are fully visible and distinguishable, or **Cue obscured** otherwise. Visual verdicts are saved to the report. Use **Load latest Editor report** to reopen it later. Unity stores reports and screenshots under `Library/SimulationFidelity`.

Review the expected failure listed for each variant alongside the observed results. Editor interaction evidence uses a simulated key at the sample's binding boundary. To try physical keyboard input, open the generated scene and enter ordinary Play Mode. The timing check uses current Game view dimensions and Editor pacing, which the report records. It uses a provisional 16.67 ms budget and can flag the baseline if the local environment misses it. Pause, focus changes, and Editor workload can affect captures. The Editor suite is intended for a visible Game view.

## Capture on another machine

The player capture is opt-in through the sample scene. Click **Locate sample scene**, then include that scene as the launch scene in a test build (desktop is the initial intended target). Launch the player and click **Capture target baseline**. The screen shows the JSON path when capture finishes. Copy the report and its sibling PNG to the machine running Unity and use **Import player report**. The report records the observed Unity player environment. This workflow transfers report files manually. Device provisioning, network delivery, and browser or mobile export are future work.

The prototype evaluates the bundled scenario. Platform-specific project scans and authoring arbitrary project scenarios are future work. Its metrics are checks against a draft design reference and a timing budget.
