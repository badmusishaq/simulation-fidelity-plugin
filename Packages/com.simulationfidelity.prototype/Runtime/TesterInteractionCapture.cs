using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    // Passive observation only: no virtual devices, injected controls or gameplay mutations.
    public sealed class TesterInteractionCapture : MonoBehaviour
    {
        private sealed class Window
        {
            public MovementReplay check;
            public Transform target;
            public Vector3 previous, origin;
            public Quaternion previousRotation, rotation;
            public double previousTime, started, latency;
            public float quiet, baseline, peak;
            public bool pressed, running, blocked;
            public int attempts;
            public PlayerInputObservation result;
        }
        private Window[] windows = Array.Empty<Window>();
        private string scenePath;
        public void Configure(string scene, MovementReplay[] checks)
        {
            scenePath=scene;
            windows=(checks ?? Array.Empty<MovementReplay>()).Where(c=>c!=null && c.expectation!=ReplayExpectation.InputDelivery).Select(c=>new Window {
                check=c, result=new PlayerInputObservation { label=$"{c.name} · {c.targetPath} · {c.input}",route=c.GameplayRoute,
                    status="untested",detail="No isolated tester input and response observed yet." } }).ToArray();
        }
        public PlayerInputObservation[] Snapshot() => windows.Select(w=>JsonUtility.FromJson<PlayerInputObservation>(JsonUtility.ToJson(w.result))).ToArray();
        public string Progress => $"Interaction responses · {windows.Count(w=>w.result.status=="pass" || w.result.status=="fail")}/{windows.Length} bindings measured";
        private void LateUpdate() => Sample(SceneManager.GetActiveScene(),Time.realtimeSinceStartupAsDouble,Application.isFocused);
        internal void Sample(Scene scene,double now,bool focused)
        {
            if(scene.path!=scenePath || !focused)
            { foreach(var w in windows) Reset(w); return; }
            var states=windows.Select(w=>Read(w.check,out bool supported) ? 1 : supported ? 0 : -1).ToArray();
            for(int i=0;i<windows.Length;i++)
            {
                var w=windows[i]; var c=w.check;
                if(w.target==null)
                {
                    var item=VisualOutputCapture.FindUnique(scene,c.targetPath);
                    if(item!=null) { w.target=item.transform; w.previous=w.target.position;w.previousRotation=w.target.rotation;w.previousTime=now; }
                }
                if(w.target==null || !w.target.gameObject.activeInHierarchy || states[i]<0)
                { Reset(w); if(w.attempts==0)w.result.detail="Target inactive/missing or input control unavailable; no verdict inferred.";continue; }
                float frameChange=Change(w,w.previous,w.previousRotation);
                bool down=states[i]==1;
                bool overlap=windows.Where((other,j)=>j!=i && states[j]==1 && other.check.targetPath==c.targetPath && other.check.expectation==c.expectation)
                    .Any(other=>other.check.input!=c.input);
                if(overlap) { w.running=false;w.blocked=true;w.quiet=0; }
                if(down && !w.pressed && !overlap && w.quiet>=.12f && InteractionResponseScore.StableBaseline(w.baseline,c.minimumDistance))
                {
                    w.running=true;w.blocked=false;w.origin=w.previous;w.rotation=w.previousRotation;
                    w.started=w.previousTime;w.peak=0;w.latency=double.PositiveInfinity;
                }
                if(w.running)
                {
                    w.peak=Mathf.Max(w.peak,Mathf.Max(0,Change(w,w.origin,w.rotation)-w.baseline));
                    if(w.peak>=Mathf.Min(.005f,c.minimumDistance) && double.IsPositiveInfinity(w.latency))w.latency=Math.Max(.001,(now-w.started)*1000);
                    if(!down || now-w.started>=Mathf.Max(.05f,c.holdSeconds))
                    {
                        string status=InteractionResponseScore.Evaluate(c,true,true,w.baseline,w.peak,w.latency,out float score);
                        w.result.score=(w.result.score*w.attempts+score)/(w.attempts+1);
                        w.result.status=w.result.status=="fail" || status=="fail" ? "fail" : status;
                        w.attempts++;w.result.detail=$"Tester-led · {w.attempts} isolated attempts; latest {status}. Baseline {w.baseline:F3}; response {w.peak:F3}/{c.minimumDistance:F3}; onset {(double.IsInfinity(w.latency)?"not observed":w.latency.ToString("F1")+" ms")}. Latency is bounded by frame sampling; input/response correlation is not proof of script-level causation.";
                        w.running=false;w.blocked=true;
                    }
                }
                if(!down && !overlap)
                {
                    if(Mathf.Abs(frameChange)<Mathf.Min(.001f,c.minimumDistance*.05f)*Mathf.Max(0,(float)(now-w.previousTime))) { w.quiet+=(float)(now-w.previousTime);w.baseline=Mathf.Max(w.baseline,Mathf.Abs(frameChange)); }
                    else { w.quiet=0;w.baseline=0; }
                    w.blocked=false;
                }
                else if(!w.running)w.quiet=0;
                w.pressed=down;w.previous=w.target.position;w.previousRotation=w.target.rotation;w.previousTime=now;
            }
        }
        private static float Change(Window w,Vector3 position,Quaternion rotation) => w.check.expectation==ReplayExpectation.Rotation
            ? Quaternion.Angle(rotation,w.target.rotation) : w.check.Displacement(w.target.position-position,rotation);
        private static void Reset(Window w) { w.running=false;w.quiet=0;w.pressed=true;w.target=null; }
        internal static bool Read(MovementReplay replay,out bool supported)
        {
            supported=false; string path=replay.input;
            if(replay.backend==ReplayBackend.WindowsKeyboard)
            {
                string key=(path??"").Replace(" ","").ToLowerInvariant();
                if(key=="spacebar")key="space";
                if(key=="leftarrow" || key=="left")key="leftArrow";if(key=="rightarrow" || key=="right")key="rightArrow";
                if(key=="uparrow" || key=="up")key="upArrow";if(key=="downarrow" || key=="down")key="downArrow";
                path="<Keyboard>/"+key;
            }
            else if(replay.backend==ReplayBackend.WindowsMouse)
            {
                switch((path??"").ToLowerInvariant())
                {
                    case "mouse 0":path="<Mouse>/leftButton";break;
                    case "mouse 1":path="<Mouse>/rightButton";break;
                    case "mouse 2":path="<Mouse>/middleButton";break;
                    case "mouse delta x":path="<Mouse>/delta/x";break;
                    case "mouse delta y":path="<Mouse>/delta/y";break;
                    case "mouse scroll":path="<Mouse>/scroll/y";break;
                    default:return false;
                }
            }
            else if(replay.backend!=ReplayBackend.InputSystem)return false;
            try
            {
                using(var controls=InputSystem.FindControls(path))
                {
                    supported=controls.Count>0;
                    foreach(var control in controls)
                    {
                        if(control is ButtonControl button && button.isPressed)return true;
                        if(control is AxisControl axis && (replay.backend==ReplayBackend.WindowsMouse ? Mathf.Abs(axis.ReadValue()) : axis.ReadValue()*Mathf.Sign(replay.controlValue.x))>.1f)return true;
                        if(control is Vector2Control vector && Vector2.Dot(vector.ReadValue(),replay.controlValue.normalized)>.1f)return true;
                    }
                }
            }
            catch(ArgumentException) { supported=false; }
            return false;
        }
        public static ScoredCheck ScorePlayer(DevicePerformanceCapture.Report report)
        {
            var required=report.requiredInteractionRoutes;
            bool legacy=required==null || required.Length==0;
            if(legacy)required=(report.inputObservations ?? Array.Empty<PlayerInputObservation>()).Select(row=>row.route)
                .Concat(report.unverifiedTargetInputRoutes ?? Array.Empty<string>()).Where(route=>!string.IsNullOrEmpty(route)).Distinct().ToArray();
            var result=Score(report.inputObservations,required,report.missingTargetInputRoutes);
            if(legacy)result.observed+=" Legacy tester packet: route requirements recovered from captured binding identities and outstanding routes; measurements are unchanged.";
            return result;
        }
        public static ScoredCheck Score(PlayerInputObservation[] rows,string[] requiredRoutes,string[] missingRoutes=null)
        {
            var result=new ScoredCheck("Observed tester input produces the configured gameplay response within its response budget.");
            rows=rows ?? Array.Empty<PlayerInputObservation>();requiredRoutes=(requiredRoutes ?? Array.Empty<string>()).Distinct().ToArray();
            if(missingRoutes?.Length>0)result.Record(false,0,"Required target input routes are missing.");
            else if(requiredRoutes.Length==0 || requiredRoutes.Any(route=>!rows.Any(r=>r.route==route && (r.status=="pass" || r.status=="fail"))))
                result.observed=$"Incomplete interaction coverage: {requiredRoutes.Count(route=>rows.Any(r=>r.route==route && (r.status=="pass" || r.status=="fail")))}/{requiredRoutes.Length} routes measured. "+
                    $"{rows.Count(r=>r.status=="untested" && (r.detail??"").StartsWith("Unsupported",StringComparison.Ordinal))} unsupported binding observations; other unmeasured bindings remain untested. See each observation for source evidence; no final interaction score is claimed.";
            else
            {
                var measured=rows.Where(r=>requiredRoutes.Contains(r.route) && (r.status=="pass" || r.status=="fail")).ToArray();
                float routeAverage=requiredRoutes.Average(route=>measured.Where(r=>r.route==route).Average(r=>r.score));
                result.Record(measured.All(r=>r.status=="pass"),routeAverage,"Same tester-led response evaluator in Editor and player; logical routes have equal weight, alternative bindings retain separate evidence, and failed attempts remain visible.");
            }
            result.observations=rows.Select(r=>new ReportObservation(r.label+" · "+r.ReportDetail,r.status)).ToArray();return result;
        }
    }
}
