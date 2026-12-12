using System;
using System.Linq;
using UnityEngine;

namespace SimulationFidelity
{
    [Serializable] public sealed class InteractionTimingEvidence
    {
        public InteractionResponsePhase phase;
        public string source,status;
        public double minimumMilliseconds,maximumMilliseconds;
        public float goodMilliseconds,deadlineMilliseconds,intentionalHoldSeconds,correctness,responsiveness,score;
        public int frame;
        public static InteractionTimingEvidence Evaluate(MovementReplay check,double inputEarliest,double inputLatest,
            double responseEarliest,double responseLatest,float correctness,string source)
        {
            var e=new InteractionTimingEvidence {phase=check.responsePhase,source=source,frame=Time.frameCount,
                goodMilliseconds=check.maximumResponseMilliseconds,deadlineMilliseconds=check.responseDeadlineMilliseconds,
                intentionalHoldSeconds=check.responsePhase==InteractionResponsePhase.Hold?check.requiredHoldSeconds:0,
                correctness=Mathf.Clamp01(correctness)};
            e.minimumMilliseconds=Math.Max(0,(responseEarliest-inputLatest)*1000);
            e.maximumMilliseconds=Math.Max(e.minimumMilliseconds,(responseLatest-inputEarliest)*1000);
            if(!Finite(inputEarliest)||!Finite(inputLatest)||!Finite(responseEarliest)||!Finite(responseLatest)||
                inputEarliest>inputLatest || responseEarliest>responseLatest || responseLatest<inputEarliest ||
                !Finite(correctness)||!Finite(e.goodMilliseconds)||!Finite(e.deadlineMilliseconds)||e.goodMilliseconds<=0 || e.deadlineMilliseconds<=e.goodMilliseconds)
            {e.status="untested";e.source+=" · invalid timing bounds or budgets";return e;}
            float best=Credit(e.minimumMilliseconds,e.goodMilliseconds,e.deadlineMilliseconds);
            e.responsiveness=Credit(e.maximumMilliseconds,e.goodMilliseconds,e.deadlineMilliseconds);
            e.score=e.correctness*e.responsiveness;
            e.status=e.correctness<1?"fail":best==1 && e.responsiveness<1?"untested":e.responsiveness==1?"pass":"fail";
            return e;
        }
        internal static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
        public static float Credit(double delay,float good,float deadline)=>!Finite(delay)||good<=0||deadline<=good?0:
            Mathf.Clamp01((float)((deadline-delay)/(deadline-good)));
        public static void Append(PlayerInputObservation row,InteractionTimingEvidence evidence)
        {
            // Keep bounded episode detail; scored attempt aggregates are retained by the owning observer.
            row.responseTimings=(row.responseTimings??Array.Empty<InteractionTimingEvidence>()).Concat(new[]{evidence}).TakeLast(128).ToArray();
        }
        public static string Summary(InteractionTimingEvidence[] values)
        {
            if(values==null || values.Length==0)return "";
            var e=values[values.Length-1];
            return $" · {e.phase} responsiveness: {e.minimumMilliseconds:F1}–{e.maximumMilliseconds:F1} ms; full credit ≤ {e.goodMilliseconds:F0} ms, zero at {e.deadlineMilliseconds:F0} ms; correctness {e.correctness:P0} × timing {e.responsiveness:P0} = {e.score:P1}. {e.source}"+
                (e.phase==InteractionResponsePhase.Hold?$"; intentional hold {e.intentionalHoldSeconds:F2}s excluded":"")+
                $". Latest timing {e.status}; {values.Length} recent episodes retained (maximum 128). Engine-observed, frame-sampled response estimate; not physical input-to-display latency.";
        }
    }
}
