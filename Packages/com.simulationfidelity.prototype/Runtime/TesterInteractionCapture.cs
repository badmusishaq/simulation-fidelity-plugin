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
            public double inputEarliest,inputLatest,responseEarliest,responseLatest;
            public string timingSource;
            public float quiet, baseline, peak;
            public bool pressed, running, blocked;
            public int attempts;
            public PlayerInputObservation result;
            public InteractionStateEvidence attribution;
        }
        private Window[] windows = Array.Empty<Window>();
        private string scenePath;
        private InteractionInputClock inputClock;
        public void Configure(string scene, MovementReplay[] checks)
        {
            scenePath=scene;
            windows=(checks ?? Array.Empty<MovementReplay>()).Where(c=>c!=null && c.expectation!=ReplayExpectation.InputDelivery).Select(c=>new Window {
                check=c, result=new PlayerInputObservation { label=$"{c.name} · {c.targetPath} · {c.input}",route=c.GameplayRoute,actionRoute=c.ActionRoute,
                    status="untested",detail="No isolated tester input and response observed yet." } }).ToArray();
            inputClock?.Dispose();inputClock=new InteractionInputClock(windows.Select(w=>w.check));
        }
        private void OnDestroy()=>inputClock?.Dispose();
        private void OnDisable()=>inputClock?.Dispose();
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
                    if(item!=null) { w.target=item.transform; w.previous=w.target.position;w.previousRotation=w.target.rotation;w.previousTime=now;w.attribution=new InteractionStateEvidence(scene,c,now); }
                }
                if(w.target==null || !w.target.gameObject.activeInHierarchy || states[i]<0)
                { Reset(w); if(w.attempts==0)w.result.detail="Target inactive/missing or input control unavailable; no verdict inferred.";continue; }
                float frameChange=Change(w,w.previous,w.previousRotation);
                bool down=states[i]==1;
                bool overlap=windows.Where((other,j)=>j!=i && states[j]==1 && other.check.targetPath==c.targetPath && other.check.expectation==c.expectation)
                    .Any(other=>other.check.input!=c.input);
                if(overlap) { w.running=false;w.blocked=true;w.quiet=0; }
                if(c.responsePhase!=InteractionResponsePhase.Press)
                {
                    SamplePhase(w,now,down,overlap,frameChange);
                    w.pressed=down;w.previous=w.target.position;w.previousRotation=w.target.rotation;w.previousTime=now;
                    continue;
                }
                if(((down && !w.pressed)||inputClock.HasEdge(c,true,w.previousTime,now)) && !overlap && w.quiet>=.12f && InteractionResponseScore.StableBaseline(w.baseline,c.minimumDistance))
                {
                    w.running=true;w.blocked=false;w.origin=w.previous;w.rotation=w.previousRotation;
                    w.started=w.previousTime;w.peak=0;w.latency=double.PositiveInfinity;
                    inputClock.Bounds(c,true,w.previousTime,now,out w.inputEarliest,out w.inputLatest,out w.timingSource);
                }
                if(w.running)
                {
                    w.attribution?.Sample(now);
                    w.peak=Mathf.Max(w.peak,Mathf.Max(0,Change(w,w.origin,w.rotation)-w.baseline));
                    if(w.peak>=Mathf.Min(.005f,c.minimumDistance) && double.IsPositiveInfinity(w.latency))
                    {w.latency=Math.Max(.001,(now-w.started)*1000);w.responseEarliest=w.previousTime;w.responseLatest=now;}
                    bool complete = c.impulseResponse ? w.peak >= c.minimumDistance || now-w.started >= c.responseDeadlineMilliseconds/1000 :
                        !down || now-w.started>=Mathf.Max(.05f,c.holdSeconds);
                    if(complete)
                    {
                        bool responded=!double.IsPositiveInfinity(w.latency);
                        if(w.attribution!=null&&w.attribution.HasRequirements&&w.attribution.Verified)
                        {w.responseEarliest=Math.Max(w.responseEarliest,w.attribution.ConfirmedEarliest);w.responseLatest=Math.Max(w.responseLatest,w.attribution.ConfirmedLatest);}
                        var timing=InteractionTimingEvidence.Evaluate(c,w.inputEarliest,w.inputLatest,responded?w.responseEarliest:now,responded?w.responseLatest:now,
                            responded?Mathf.Clamp01(w.peak/c.minimumDistance):0,w.timingSource);
                        RecordTiming(w,timing,$"Response {w.peak:F3}/{c.minimumDistance:F3}. Input/response correlation is not proof of script-level causation.");
                        w.running=false;w.blocked=true;
                    }
                }
                if(!down && !overlap)
                {
                    w.attribution=new InteractionStateEvidence(scene,c,now);
                    if(Mathf.Abs(frameChange)<Mathf.Min(.001f,c.minimumDistance*.05f)*Mathf.Max(0,(float)(now-w.previousTime))) { w.quiet+=(float)(now-w.previousTime);w.baseline=Mathf.Max(w.baseline,Mathf.Abs(frameChange)); }
                    else { w.quiet=0;w.baseline=0; }
                    w.blocked=false;
                }
                else if(!w.running)w.quiet=0;
                w.pressed=down;w.previous=w.target.position;w.previousRotation=w.target.rotation;w.previousTime=now;
            }
        }
        private void SamplePhase(Window w,double now,bool down,bool overlap,float frameChange)
        {
            var c=w.check;double dt=Math.Max(.000001,now-w.previousTime);
            float speed=Mathf.Abs(frameChange)/(float)dt;
            if(((down&&!w.pressed)||inputClock.HasEdge(c,true,w.previousTime,now))&&!overlap&&w.quiet>=.12f)
            {
                w.running=true;w.blocked=false;w.peak=0;w.origin=w.previous;w.rotation=w.previousRotation;w.latency=double.PositiveInfinity;
                inputClock.Bounds(c,true,w.previousTime,now,out w.inputEarliest,out w.inputLatest,out w.timingSource);
                w.started=w.inputLatest;
            }
            if(w.running&&!overlap)
            {
                if(!w.blocked)w.peak=Mathf.Max(w.peak,Mathf.Max(0,Change(w,w.origin,w.rotation)));
                if(c.responsePhase==InteractionResponsePhase.Release)
                {
                    if((!down&&w.pressed)||inputClock.HasEdge(c,false,w.previousTime,now))
                    {
                        if(w.peak<.005f){w.running=false;w.result.unexercisedAttempts++;}
                        else {inputClock.Bounds(c,false,w.previousTime,now,out w.inputEarliest,out w.inputLatest,out w.timingSource);w.started=w.inputLatest;w.blocked=true;w.quiet=0;}
                    }
                    if(w.running&&w.blocked)
                    {
                        if(down){w.running=false;w.result.unexercisedAttempts++;return;}
                        if(speed<=c.responseSpeedThreshold)
                        {
                            if(double.IsPositiveInfinity(w.latency)){w.responseEarliest=w.previousTime;w.responseLatest=now;w.latency=0;}
                            w.quiet+=(float)dt;
                            if(w.quiet>=.05f){RecordTiming(w,InteractionTimingEvidence.Evaluate(c,w.inputEarliest,w.inputLatest,w.responseEarliest,w.responseLatest,1,w.timingSource),"Stopping response confirmed for 50 ms.");w.running=false;}
                        }
                        else {w.quiet=0;w.latency=double.PositiveInfinity;}
                    }
                }
                else
                {
                    double eligible=w.started+c.requiredHoldSeconds;
                    if(!down){w.running=false;w.result.unexercisedAttempts++;}
                    else if(now>=eligible&&frameChange/(float)dt>=c.responseSpeedThreshold)
                    {
                        RecordTiming(w,InteractionTimingEvidence.Evaluate(c,w.inputEarliest+c.requiredHoldSeconds,w.inputLatest+c.requiredHoldSeconds,
                            Math.Max(eligible,w.previousTime),now,1,w.timingSource),"Continuing movement observed after configured hold eligibility.");w.running=false;w.blocked=true;
                    }
                }
                double origin=c.responsePhase==InteractionResponsePhase.Hold?w.started+c.requiredHoldSeconds:w.started;
                if(w.running&&(c.responsePhase==InteractionResponsePhase.Hold||w.blocked)&&now-origin>=c.responseDeadlineMilliseconds/1000)
                {RecordTiming(w,InteractionTimingEvidence.Evaluate(c,origin,origin,now,now,0,w.timingSource),"Required response did not occur before the deadline.");w.running=false;w.blocked=true;}
            }
            if(!down&&!w.running&&!overlap)w.quiet=speed<=c.responseSpeedThreshold?w.quiet+(float)dt:0;
            else if(down&&!w.running)w.quiet=0;
        }
        private static void RecordTiming(Window w,InteractionTimingEvidence timing,string detail)
        {
            if(w.check.responsePhase==InteractionResponsePhase.Press)
            {
                w.attribution?.Sample();
                if(w.attribution!=null)
                {detail+=" "+w.attribution.Apply(ref timing.status,ref timing.score);if(!w.attribution.Verified)timing.correctness=0;}
            }
            else if((w.check.responseStates?.Length??0)>0)
            {timing.status="untested";timing.score=0;detail+=" State attribution for release/hold is not supported; no state-verification credit inferred.";}
            InteractionTimingEvidence.Append(w.result,timing);
            if(timing.status=="untested"){w.result.unexercisedAttempts++;if(w.attempts==0)w.result.detail="Timing inconclusive: uncertainty or invalid configuration. "+detail;return;}
            w.result.score=(w.result.score*w.attempts+timing.score)/(w.attempts+1);w.attempts++;
            w.result.status=w.result.status=="fail"||timing.status=="fail"?"fail":"pass";
            w.result.detail=$"Tester-led · {w.attempts} scored {w.check.responsePhase} attempts; latest {timing.status}. "+detail;
        }
        private static float Change(Window w,Vector3 position,Quaternion rotation) => w.check.expectation==ReplayExpectation.Rotation
            ? Quaternion.Angle(rotation,w.target.rotation) : w.check.Displacement(w.target.position-position,rotation);
        private static void Reset(Window w) { w.running=false;w.quiet=0;w.pressed=true;w.target=null; }
        internal static bool Read(MovementReplay replay,out bool supported)
        {
            supported=false; string path=ControlPath(replay);
            if(path==null)return false;
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Application.isPlaying && replay.backend == ReplayBackend.WindowsKeyboard &&
                Enum.TryParse(replay.input, true, out KeyCode key) && key != KeyCode.None)
            {
                supported = true;
                if (UnityEngine.Input.GetKey(key) || UnityEngine.Input.GetKeyDown(key)) return true;
            }
#endif
            try
            {
                using(var controls=InputSystem.FindControls(path))
                {
                    supported |= controls.Count>0;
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
        public static string ControlPath(MovementReplay replay)
        {
            string path=replay.input;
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
                    default:return null;
                }
            }
            else if(replay.backend!=ReplayBackend.InputSystem)return null;
            return path;
        }
        public static ScoredCheck ScorePlayer(DevicePerformanceCapture.Report report)
        {
            var required=report.requiredInteractionRoutes;
            bool currentPolicy = report.measurementManifest?.scoringModel == MeasurementManifest.CurrentScoringModel;
            bool legacy = !currentPolicy && (required == null || required.Length == 0);
            if(legacy)required=(report.inputObservations ?? Array.Empty<PlayerInputObservation>()).Select(row=>row.route)
                .Concat(report.unverifiedTargetInputRoutes ?? Array.Empty<string>()).Where(route=>!string.IsNullOrEmpty(route)).Distinct().ToArray();
            var result=Score(report.inputObservations,required,report.missingTargetInputRoutes,currentPolicy);
            if(legacy)result.observed+=" Legacy tester packet: route requirements recovered from captured binding identities and outstanding routes; measurements are unchanged.";
            return result;
        }
        public static ScoredCheck Score(PlayerInputObservation[] rows,string[] requiredRoutes,string[] missingRoutes=null,bool requireCompleteEvidence=false)
        {
            var result=new ScoredCheck("Observed tester input produces the configured gameplay response within its response budget.");
            rows=(rows??Array.Empty<PlayerInputObservation>()).Where(r=>r!=null).ToArray();
            requiredRoutes=(requiredRoutes??Array.Empty<string>()).Where(r=>!string.IsNullOrWhiteSpace(r)).Distinct().ToArray();
            var routes=requiredRoutes.Select(route=>
            {
                var evidence=rows.Where(r=>r.route==route).ToArray();
                var measured=evidence.Where(r=>(r.status=="pass"||r.status=="fail") &&
                    (!requireCompleteEvidence || InteractionTimingEvidence.Finite(r.score))).ToArray();
                string action=evidence.Select(r=>r.actionRoute).FirstOrDefault(a=>!string.IsNullOrEmpty(a))??route;
                if(action==route)foreach(string suffix in new[]{" · Release"," · Hold"})if(action.EndsWith(suffix,StringComparison.Ordinal))action=action.Substring(0,action.Length-suffix.Length);
                float credit=measured.Length==0?0:measured.Average(r=>InteractionTimingEvidence.Finite(r.score)?Mathf.Clamp01(r.score):0);
                return (route,action,credit,verified:measured.Length>0,pass:measured.Length>0&&measured.All(r=>r.status=="pass"));
            }).ToArray();
            int unverified=routes.Count(r=>!r.verified);
            result.confirmedFailure = routes.Any(r => r.verified && !r.pass);
            if (requireCompleteEvidence)
            {
                result.verificationCoverage = $"{routes.Length - unverified}/{routes.Length} approved routes adjudicated";
                result.evidenceConfidence = unverified == routes.Length ? "No qualifying response evidence" :
                    "Engine-observed input and gameplay response within the capture window";
            }
            if (requireCompleteEvidence && (routes.Length == 0 || unverified > 0))
                result.observed = routes.Length == 0 ? "Approve interaction routes before scoring." :
                    "At least one approved route lacks a compatible response verdict.";
            else if(!requireCompleteEvidence && missingRoutes?.Length>0)result.Record(false,0,"Required target input routes are missing; target compatibility fails.");
            else if(routes.Length>0)
            {
                float quality = routes.GroupBy(r => r.action).Average(action => action.Select(r => r.credit).Average());
                result.Record(routes.All(r => r.pass), quality,
                    requireCompleteEvidence ? "All approved routes have response evidence. Credit is averaged by logical action and phase." :
                    $"Interaction coverage {routes.Length-unverified}/{routes.Length} verified routes; {unverified} unverified routes contribute zero. Unverified is missing evidence, not an observed gameplay failure. Logical actions have equal weight; phases share their action's weight and alternative bindings retain separate evidence. Same scoring in Editor and player.");
            }
            else result.observed="No required interaction routes configured; score unavailable.";
            result.observations=routes.Select(r=>new ReportObservation($"{r.route} · {(r.verified?$"Verified contribution {r.credit:P1}":(requireCompleteEvidence ? "Pending response evidence" : "Unverified — 0% contribution (no scored response evidence)"))}",r.verified?(r.pass?"pass":"fail"):"unverified"))
                .Concat(rows.Select(r=>new ReportObservation(r.label+" · "+r.ReportDetail,r.status))).ToArray();return result;
        }
    }
}
