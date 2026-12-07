#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    public sealed partial class GameplayProcedureTrace
    {
        // Isolated verification evidence, never saved as a gameplay verdict or applied to a profile.
        public static ReportObservation[] VerifyScoringSafeguards(Scene scene)
        {
            var owner = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>())
                .FirstOrDefault(item => item != null && item.isActiveAndEnabled && item.GetType().Assembly != typeof(GameplayProcedureTrace).Assembly);
            if (owner == null) return new[]{new ReportObservation("No enabled behaviour is available for the isolated procedure verification.", "untested")};
            var check = new OutcomeCheck { trigger = "XFAM isolated verification", targetPath = PathOf(owner.transform), component = owner.GetType().FullName,
                tracking = TrackingMode.NoCode, noCodeState = NoCodeState.ComponentEnabled, expected = true, expectationReviewed = true,
                acceptanceCriteria = "Isolated evaluator test using read-only component state; synthetic observations, not gameplay coverage.",
                observeAtCaptureStart = true, seconds = 0,
                participants = new[]{new Participant { path = PathOf(owner.transform), requiredComponents = owner.GetType().FullName }} };
            using var trace = new GameplayProcedureTrace(scene,new[]{check}); trace.StartEvaluation("Isolated verification");
            int connection = trace.report.connections.FindIndex(item=>item.source==check.trigger);
            check.expected=false; trace.Record(connection); check.expected=true; trace.Record(connection); trace.FinishEvaluation();
            var repeated=trace.report.outcomes[0];
            check.participants[0].requireLayerMask=true; check.participants[0].allowedLayers=0;
            using var masked = new GameplayProcedureTrace(scene,new[]{check}); masked.StartEvaluation("Isolated verification"); masked.FinishEvaluation();
            return new[]{new ReportObservation($"Repeated observations on {check.targetPath}: {repeated.detail}", repeated.status=="fail"&&repeated.occurrences?.Length==3 ? "pass":"fail"),
                new ReportObservation($"Required layer mask Nothing: configuration {masked.report.configurationReport[0].status}; execution {masked.report.outcomes[0].status}; Procedural Fidelity {masked.report.procedural.score*100:F2}/100.",
                    masked.report.configurationReport[0].status=="fail"&&masked.report.outcomes[0].status=="pass"&&masked.report.procedural.score<1 ? "pass":"fail")};
        }
    }
}
#endif
