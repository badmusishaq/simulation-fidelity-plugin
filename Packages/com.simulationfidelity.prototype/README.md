# Simulation Fidelity for Unity

## Measure your own scene

Open **Window → Simulation Fidelity**, create a profile asset, and assign a scene in the Inspector. Write the visual, interaction, and procedural requirements to verify, then set the performance targets and XFAM weights. **Run project profile** measures timing in Game view. Play through the requirements, stop Play Mode once timing is captured, and record your verdicts in the window. Follow the [project profile workflow](../../XFAM-SCORING.md#use-the-package-in-another-unity-project) for details.

Use **Generate · Capture Baseline** to measure the assigned scene and generate editable references for texture pixels, drawn triangles, and drawn vertices. With no assigned scene, Generate uses the active saved scene. Keep Game view on the reference viewpoint until the capture finishes, then exercise the checklist and stop Play Mode. Unity saves the ranges to the profile and applies them to that same run. Generated ranges allow 5% on either side of the baseline and reach zero credit 25% of the baseline value beyond either edge, with a minimum of one unit for each distance. Use **Run project profile** to compare later captures against those saved ranges. For projects with multiple scenes or distinct camera states, use a profile per reference view.

Choose an **XFAM weight preset** in the window or profile Inspector. New profiles start at Balanced. Selecting a preset sets the four named weights, and editing a weight switches the profile to Custom. The four weights must total 100 before Generate or Run is available. Generate uses the selected weights and existing checklist. Unity evaluates numeric references and frame timing from the capture. Pass or Fail on each written checklist item records the tester's observations, which are required for the full XFAM score.

## Measure SampleScene

In the bootcamp project, choose **Window → Simulation Fidelity QA → SampleScene**, then click **Measure SampleScene**. Keep Game view visible. The profile waits for the briefing to finish and the player and HUD to activate. When the prompt appears, hold **W**, then review the screenshot and record whether the health text is readable and Game Over is hidden. The game runs in a temporary Play Mode session. The report and screenshot stay in the Editor session.

The profile scores HUD readability and Game Over visibility, net forward travel while forward input is active, the health and Game Over sequence, and the fraction of 600 Editor frame intervals above the 60 Hz budget. The transition uses the game's health API if the player is still alive. An untested check leaves the weighted total pending. The report shows each dimension's points and flags failed requirements independently of the weighted total. See [XFAM scoring](../../XFAM-SCORING.md) for the equations and thresholds.

The weight presets are starting points for the task, with editable values under **View or edit weights**. Weight values are normalized and saved locally per project. The report recalculates using the currently selected weights. Editor frame pacing refers to the observed session.

This local Unity package runs the bench assembly scenario and displays evidence for visual, interaction, procedural, and performance checks. The first release is a prototype for the bundled scenario.

## Run in Unity

1. In a Unity 2022.3 or newer project, open **Window → Package Manager**, choose **Add package from disk**, and select this folder's `package.json`. Unity 6 labels the action **Install package from disk** in some versions.
2. Open **Window → Simulation Fidelity QA → Bench Assembly**. Leave **Report target** on **Active build target** or choose a target for the report. The picker leaves the project's build target and settings intact.
3. Click **Run in Editor**. The package opens its bundled `Sample/BenchAssembly.unity` scene in Play Mode and runs the baseline and four variants. Keep Game view visible for screenshot capture. The suite returns to Edit Mode and opens the report.
4. For each visual check, click **View screenshot** and mark **Cue visible** if both the arrow and notch are fully visible and distinguishable, or **Cue obscured** otherwise. Visual verdicts are saved to the report. Use **Load latest Editor report** to reopen it later. Unity stores reports and screenshots under `Library/SimulationFidelity`.

Review the expected failure listed for each variant alongside the observed results. Editor interaction evidence uses a simulated key at the sample's binding boundary. To try physical keyboard input, open the generated scene and enter ordinary Play Mode. The timing check uses current Game view dimensions and Editor pacing, which the report records. It uses a provisional 16.67 ms budget and can flag the baseline if the local environment misses it. Pause, focus changes, and Editor workload can affect captures. The Editor suite is intended for a visible Game view.

## Capture on another machine

The player capture is opt-in through the sample scene. Click **Locate sample scene**, then include that scene as the launch scene in a test build (desktop is the initial intended target). Launch the player and click **Capture target baseline**. The screen shows the JSON path when capture finishes. Copy the report and its sibling PNG to the machine running Unity and use **Import player report**. The report records the observed Unity player environment. This workflow transfers report files manually. Device provisioning, network delivery, and browser or mobile export are future work.

The prototype evaluates the bundled scenario. Platform-specific project scans and authoring arbitrary project scenarios are future work. Its metrics are checks against a draft design reference and a timing budget.
