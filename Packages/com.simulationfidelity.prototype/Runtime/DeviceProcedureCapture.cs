using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    // Shared runtime lifecycle: both transports receive the same captured definition and evaluator.
    public sealed class ProcedureCaptureSession : IDisposable
    {
        private readonly GameplayProcedureTrace.OutcomeCheck[] checks;
        private readonly string definition, scenePath, target;
        private readonly List<GameplayProcedureTrace.AttemptRecord> attempts = new();
        private GameplayProcedureTrace trace;
        private double start, attemptStart;
        public string Progress => trace?.ApproachProgress() ?? "Waiting for the profiled scene";
        public int Attempt => attempts.Count + (trace == null ? 0 : 1);
        public ProcedureCaptureSession(DevicePerformanceSettings settings)
        {
            definition = settings.procedureDefinition;
            checks = JsonUtility.FromJson<ProcedureDefinition>(definition ?? "{}")?.checks ?? Array.Empty<GameplayProcedureTrace.OutcomeCheck>();
            scenePath = settings.scenePath; target = Application.platform.ToString(); start = Time.realtimeSinceStartupAsDouble;
        }
        [Serializable] private sealed class ProcedureDefinition { public GameplayProcedureTrace.OutcomeCheck[] checks; }
        public void Sample(Scene scene)
        {
            if (trace == null && scene.IsValid() && scene.isLoaded && scene.path == scenePath)
            {
                trace = new GameplayProcedureTrace(scene, checks);
                trace.report.procedureDefinition = definition;
                attemptStart = Time.realtimeSinceStartupAsDouble - start;
                trace.StartEvaluation(target);
            }
            trace?.SampleOutcomes();
        }
        public void SceneUnloaded(Scene scene) { if (scene.path == scenePath) EndAttempt("Scene unloaded / respawn boundary"); }
        private void EndAttempt(string reason)
        {
            if (trace == null) return;
            trace.FinishEvaluation();
            attempts.Add(new GameplayProcedureTrace.AttemptRecord { number=attempts.Count+1, reason=reason,
                startSeconds=attemptStart,endSeconds=Time.realtimeSinceStartupAsDouble-start,evidenceJson=JsonUtility.ToJson(trace.report) });
            trace.Dispose(); trace=null;
        }
        public GameplayProcedureTrace.Capture Finish()
        {
            EndAttempt("Tester finished capture");
            if (attempts.Count > 0) return GameplayCaptureHistory.Combine(attempts);
            return new GameplayProcedureTrace.Capture { scene=scenePath,editorTarget=target,procedureDefinition=definition,
                capturedUtc=DateTime.UtcNow.ToString("O"),interruption="No profiled scene was observed." };
        }
        public void Dispose() { trace?.Dispose(); trace=null; }
    }

    public sealed class DeviceProcedureCapture : MonoBehaviour
    {
#if DEVELOPMENT_BUILD && !UNITY_EDITOR
        private DevicePerformanceSettings settings;
        private ProcedureCaptureSession session;
        private Action<GameplayProcedureTrace.Capture> save;
        private Func<bool> ready;
        private string notice;
        private int sleepTimeout;
        private TesterInteractionCapture interactions;
        private InteractionEffectCapture effects;
        internal PlayerInputObservation[] InteractionEvidence => (interactions?.Snapshot()??Array.Empty<PlayerInputObservation>()).Concat(effects?.Snapshot()??Array.Empty<PlayerInputObservation>()).ToArray();
        internal void Configure(DevicePerformanceSettings profile, Action<GameplayProcedureTrace.Capture> saveCapture, Func<bool> companionReady)
        {
            settings=profile;save=saveCapture;ready=companionReady;
            session=new ProcedureCaptureSession(settings);
            interactions=gameObject.AddComponent<TesterInteractionCapture>();
            interactions.Configure(settings.scenePath,settings.playerInteractions);
            effects=gameObject.AddComponent<InteractionEffectCapture>();effects.Configure(settings.scenePath,settings.interactionEffects);
            sleepTimeout=Screen.sleepTimeout;Screen.sleepTimeout=SleepTimeout.NeverSleep;
            SceneManager.sceneUnloaded += Unloaded;
            session.Sample(SceneManager.GetActiveScene());
        }
        private void Unloaded(Scene scene) => session?.SceneUnloaded(scene);
        private void Update()
        {
            session?.Sample(SceneManager.GetActiveScene());
            if (session != null && ready() && UnityEngine.InputSystem.Keyboard.current?.f8Key.wasPressedThisFrame == true) Finish();
        }
        private void Finish()
        {
            try { var capture=session.Finish();save(capture);interactions.enabled=false;effects.Stop();session.Dispose();session=null;notice="XFAM gameplay saved. Return to Unity to review the imported report.";
                Screen.sleepTimeout=sleepTimeout; }
            catch(Exception error) { notice=error.Message;Debug.LogException(error); }
        }
        private void OnGUI()
        {
            if (settings == null) return;
            GUILayout.BeginArea(new Rect(10,10,Mathf.Min(Screen.width-20,620),150),GUI.skin.box);
            GUILayout.Label(session != null ? $"XFAM tester-led gameplay · attempt {session.Attempt} · {session.Progress}" : notice);
            if(session!=null)GUILayout.Label(interactions.Progress);
            if(session!=null)GUILayout.Label(effects.Progress);
            if (session != null)
            {
                if (ready()) { if(GUILayout.Button("Finish gameplay and save report (F8)",GUILayout.Height(40))) Finish(); }
                else GUILayout.Label("Recording gameplay; collecting companion measurements before Finish becomes available.");
            }
            GUILayout.EndArea();
        }
        private void OnDestroy()
        {
            SceneManager.sceneUnloaded -= Unloaded;session?.Dispose();
            if (Screen.sleepTimeout==SleepTimeout.NeverSleep)Screen.sleepTimeout=sleepTimeout;
        }
#endif
    }
}
