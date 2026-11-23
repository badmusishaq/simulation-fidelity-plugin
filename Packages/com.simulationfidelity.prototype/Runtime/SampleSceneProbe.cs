#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace SimulationFidelity
{
    // The adapter reads the sample game's components without adding a dependency on Assembly-CSharp.
    public sealed class SampleSceneProbe : MonoBehaviour
    {
        public const string ResultKey = "SimulationFidelity.SceneResult.v2";
        public const string ImageKey = "SimulationFidelity.SceneImage";
        public const string VariantKey = "SimulationFidelity.SceneVariant";
        public const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const double BudgetMs = 1000.0 / 60;
        private const float ForwardTargetMeters = .05f;
        private const double MaxPassingOverBudgetFraction = .05;
        private const float ZeroScoreOverBudgetFraction = .20f;
        private const int GameplayReadyTimeoutSeconds = 45;
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [Serializable]
        public sealed class Result : ScoredFidelityReport
        {
            public string variant;
            public int healthReadability, gameOverVisibility;
        }

        private Result result;
        private MonoBehaviour input, health, hud;
        private GameObject gameOver;
        private Transform player;
        private bool? startedAlive;
        private bool waitingForInput;
        private string progress = "Starting the scene…";

        private IEnumerator Start()
        {
            result = new Result
            {
                target = UnityEditor.SessionState.GetString(ScenePlayModeSession.TargetKey, ""),
                unity = Application.unityVersion,
                graphics = SystemInfo.graphicsDeviceType.ToString(),
                capturedUtc = DateTime.UtcNow.ToString("O"),
                variant = UnityEditor.SessionState.GetString(VariantKey, ""),
                visual = new ScoredCheck("After the briefing, the starting health text is readable and Game Over is hidden."),
                interaction = new ScoredCheck("Press W to move forward at least 5 cm while the player is alive."),
                procedural = new ScoredCheck("Enter gameplay alive with positive health, then show zero health and Game Over after lethal damage."),
                performance = new ScoredCheck("At most 30 of 600 Editor frame intervals above 16.67 ms after the briefing.")
            };
            yield return null;
            try
            {
                var components = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                hud = components.SingleOrDefault(component => component != null && component.GetType().Name == "UIManager");
                input = components.SingleOrDefault(component => component != null && component.GetType().Name == "PlayerInput");
                health = Field(hud, "playerHealth") as MonoBehaviour;
                player = health != null ? health.transform : null;
                gameOver = Field(hud, "gameOverText") as GameObject;
            }
            catch (Exception e)
            {
                result.procedural.observed = "Could not identify the game components: " + e.Message;
            }

            progress = "Waiting for the briefing to end and gameplay to begin.";
            double readyDeadline = Time.realtimeSinceStartupAsDouble + GameplayReadyTimeoutSeconds;
            while (!GameplayReady() && Time.realtimeSinceStartupAsDouble < readyDeadline)
                yield return null;
            if (!GameplayReady())
            {
                const string reason = "Playable gameplay was not observed. The player, input, and health HUD must be active after the briefing.";
                result.visual.observed = reason;
                result.interaction.observed = reason;
                result.performance.observed = reason;
                if (result.procedural.observed == "Evidence unavailable.")
                    result.procedural.observed = reason;
                Finish();
                yield break;
            }

            // The briefing can activate the player and Canvas mid-frame. Give their Start and
            // layout callbacks a full frame before reading the HUD or capturing the Game view.
            progress = null;
            yield return null;
            yield return new WaitForEndOfFrame();
            var label = Field(hud, "txtHealth") as Behaviour;
            if (result.variant == "Hide health HUD" && label != null)
            {
                label.enabled = false;
                yield return null;
                yield return new WaitForEndOfFrame();
                Capture();
                label.enabled = true;
            }
            else
                Capture();
            CheckStartingState();

            progress = "Measuring frame pacing. Keep Game view open.";
            yield return FrameTimingProbe.Measure(result.performance, BudgetMs, MaxPassingOverBudgetFraction,
                ZeroScoreOverBudgetFraction, result.variant == "Repeated frame spikes" ? InjectFrameSpike : (Action<int>)null);

            yield return MeasureInteraction();
            waitingForInput = false;
            CheckDeath();
            Finish();
        }

        private static void InjectFrameSpike(int frame)
        {
            if (frame % 10 != 0)
                return;
            double deadline = Time.realtimeSinceStartupAsDouble + .035;
            while (Time.realtimeSinceStartupAsDouble < deadline) { }
        }

        private IEnumerator MeasureInteraction()
        {
            if (input != null && player != null && !Dead())
            {
                progress = "Click Game view, then hold W to test forward movement.";
                waitingForInput = true;
                Vector3 previousPosition = player.position;
                double deadline = Time.realtimeSinceStartupAsDouble + 25;
                float distance = 0;
                int activeFrames = 0;
                while (Time.realtimeSinceStartupAsDouble < deadline && player != null && !Dead())
                {
                    Vector3 position = player.position;
                    if (Property(input, "vertical") is float vertical && vertical > 0.01f)
                    {
                        activeFrames++;
                        Vector3 forward = Vector3.ProjectOnPlane(player.forward, Vector3.up).normalized;
                        distance += Vector3.Dot(position - previousPosition, forward);
                        if (distance >= ForwardTargetMeters)
                            break;
                    }
                    previousPosition = position;
                    yield return null;
                }
                if (distance >= ForwardTargetMeters || activeFrames >= 5)
                    result.interaction.Record(distance >= ForwardTargetMeters, distance / ForwardTargetMeters,
                        $"Forward input registered on {activeFrames} frames. Net forward travel while input was active: {distance:F3} m.");
                else
                    result.interaction.observed = "Not enough forward input was observed. Rerun and hold W when prompted.";
            }
            else
                result.interaction.observed = "The player was dead or the input adapter could not find the game components.";

        }

        private bool GameplayReady() =>
            player != null && player.gameObject.activeInHierarchy &&
            input != null && input.isActiveAndEnabled &&
            Field(hud, "txtHealth") is MonoBehaviour label && label.isActiveAndEnabled;

        private void Finish()
        {
            UnityEditor.SessionState.SetString(ResultKey, JsonUtility.ToJson(result));
            UnityEditor.EditorApplication.ExitPlaymode();
        }

        private void Capture()
        {
            Texture2D image = ScreenCapture.CaptureScreenshotAsTexture();
            if (image == null)
                return;
            try
            {
                UnityEditor.SessionState.SetString(ImageKey, Convert.ToBase64String(image.EncodeToPNG()));
                result.visual.observed = "Review the captured starting view below.";
            }
            finally { Destroy(image); }
        }

        private void CheckStartingState()
        {
            if (health == null || gameOver == null)
                return;
            var max = Field(health, "maxHealth");
            if (max is float maximum)
            {
                startedAlive = !Dead() && !gameOver.activeInHierarchy && maximum > 0 &&
                    HudText() == "Health : " + Mathf.Floor(maximum);
                result.procedural.observed = $"Gameplay start {(startedAlive.Value ? "passed" : "failed")}. Health HUD: {HudText()}. Game Over visible: {gameOver.activeInHierarchy}.";
            }
        }

        private void CheckDeath()
        {
            if (health == null || gameOver == null || !startedAlive.HasValue)
                return;
            try
            {
                bool natural = Dead();
                if (!natural)
                    health.GetType().GetMethod("DeductHealth", Members).Invoke(health, new object[] { (float)Field(health, "maxHealth") });
                bool ended = Dead() && gameOver.activeInHierarchy && HudText() == "Health : 0";
                bool transition = ended && (startedAlive.Value || !natural);
                RecordProcedure(transition,
                    $"{(natural ? "Observed death during the run" : "Applied lethal damage through the game’s health API")}. Ending HUD: {HudText()}. Game Over visible: {gameOver.activeInHierarchy}.");
            }
            catch (Exception e)
            {
                RecordProcedure(false, "The health transition could not complete: " + e.GetBaseException().Message);
            }
        }

        private void RecordProcedure(bool transition, string evidence)
        {
            int passed = (startedAlive.Value ? 1 : 0) + (transition ? 1 : 0);
            string startingEvidence = result.procedural.observed;
            result.procedural.Record(passed == 2, passed / 2f, $"{passed}/2 requirements met.");
            result.procedural.observations = new[]
            {
                new ReportObservation(startingEvidence, startedAlive.Value ? "pass" : "fail"),
                new ReportObservation(evidence, transition ? "pass" : "fail")
            };
        }

        private string HudText() => Property(Field(hud, "txtHealth"), "text") as string ?? "(missing)";
        private bool Dead() => Property(health, "isDead") is bool dead && dead;
        private static object Field(object component, string name) => component?.GetType().GetField(name, Members)?.GetValue(component);
        private static object Property(object component, string name) => component?.GetType().GetProperty(name, Members)?.GetValue(component);

        private void OnGUI()
        {
            if (progress == null)
                return;
            GUI.Box(new Rect(8, Screen.height - 36, Mathf.Min(480, Screen.width - 16), 28),
                waitingForInput ? "Test input now · Hold W" : progress);
        }
    }
}
#endif
