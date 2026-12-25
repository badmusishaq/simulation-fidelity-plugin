using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SimulationFidelity
{
    public static class GameplayCaptureHistory
    {
        // Reuse recorded observations only. Never inspect the current scene or synthesize missing evidence.
        public static GameplayProcedureTrace.Capture Recalculate(GameplayProcedureTrace.Capture original)
        {
            var copy = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(JsonUtility.ToJson(original));
            if (copy.attempts?.Count > 0)
            {
                foreach (var attempt in copy.attempts)
                {
                    var evidence = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(attempt.evidenceJson);
                    foreach (var outcome in evidence.outcomes) GameplayProcedureTrace.RescoreOccurrenceSummary(outcome);
                    GameplayProcedureTrace.Score(evidence, evidence.outcomes.Count);
                    attempt.evidenceJson = JsonUtility.ToJson(evidence);
                }
                var combined=Combine(copy.attempts);CopyInteractionEvidence(copy,combined); combined.scoringPolicy = MeasurementManifest.CurrentScoringModel; combined.revisionOf = copy.revisionOf; combined.revisionReason = copy.revisionReason; return combined;
            }
            foreach (var outcome in copy.outcomes) GameplayProcedureTrace.RescoreOccurrenceSummary(outcome);
            GameplayProcedureTrace.Score(copy, copy.outcomes.Count);
            copy.scoringPolicy = MeasurementManifest.CurrentScoringModel;
            return copy;
        }
        // Explicit new configuration observation. Keeps execution evidence; original is archived by the caller.
        public static GameplayProcedureTrace.Capture WithConfiguration(GameplayProcedureTrace.Capture original,
            ReportObservation[] configuration,ReportObservation[] objects,string source)
        {
            var copy=Recalculate(original);string utc=DateTime.UtcNow.ToString("O");
            void Apply(GameplayProcedureTrace.Capture capture)
            {capture.configurationReport=configuration;capture.objectConfigurationReport=objects;capture.configurationRefreshedUtc=utc;capture.configurationSource=source;GameplayProcedureTrace.Score(capture,capture.outcomes.Count);}
            if(copy.attempts?.Count>0)
            {
                foreach(var attempt in copy.attempts)
                {var evidence=JsonUtility.FromJson<GameplayProcedureTrace.Capture>(attempt.evidenceJson);Apply(evidence);attempt.evidenceJson=JsonUtility.ToJson(evidence);}
                var combined=Combine(copy.attempts);CopyInteractionEvidence(copy,combined);combined.scoringPolicy=copy.scoringPolicy;copy=combined;
            }
            Apply(copy);return copy;
        }
        private static void CopyInteractionEvidence(GameplayProcedureTrace.Capture source,GameplayProcedureTrace.Capture target)
        {target.interactionApprovalJson=source.interactionApprovalJson;target.testerInteractionObservations=source.testerInteractionObservations;target.testerInteractionRoutes=source.testerInteractionRoutes;target.missingTesterInteractionRoutes=source.missingTesterInteractionRoutes;}
        public static GameplayProcedureTrace.Capture RecoverArchivedInteractionEvidence(GameplayProcedureTrace.Capture current,GameplayProcedureTrace.Capture archived)
        {
            var copy=JsonUtility.FromJson<GameplayProcedureTrace.Capture>(JsonUtility.ToJson(current));
            if((copy.testerInteractionObservations?.Length??0)>0||(copy.testerInteractionRoutes?.Length??0)>0||(archived?.testerInteractionObservations?.Length??0)==0||string.IsNullOrEmpty(copy.capturedUtc)||
                copy.capturedUtc!=archived.capturedUtc||copy.scene!=archived.scene||copy.editorTarget!=archived.editorTarget||copy.procedureDefinition!=archived.procedureDefinition)return copy;
            var source=JsonUtility.FromJson<GameplayProcedureTrace.Capture>(JsonUtility.ToJson(archived));CopyInteractionEvidence(source,copy);return copy;
        }
        // Outcomes are evaluated within fresh traces. Aggregation never executes prerequisites.
        public static GameplayProcedureTrace.Capture Combine(IEnumerable<GameplayProcedureTrace.AttemptRecord> history)
        {
            var records = history.ToArray();
            var reports = records.Select(record => JsonUtility.FromJson<GameplayProcedureTrace.Capture>(record.evidenceJson)).ToArray();
            var result = new GameplayProcedureTrace.Capture { attempts = records.ToList() };
            if (reports.Length == 0) return result;
            var first = reports[0];
            if (reports.Any(report => report.scene != first.scene || report.editorTarget != first.editorTarget ||
                report.procedureDefinition != first.procedureDefinition || report.outcomes.Count != first.outcomes.Count))
                throw new ArgumentException("Attempts must use the same scene, target and outcome definitions.");
            result.sceneDependencyHash = first.sceneDependencyHash;
            result.scene = first.scene; result.capturedUtc = first.capturedUtc;
            result.editorTarget = first.editorTarget; result.procedureDefinition = first.procedureDefinition;
            result.configurationRefreshedUtc=first.configurationRefreshedUtc;result.configurationSource=first.configurationSource;
            result.replayStatus = first.replayStatus; result.replayDetail = first.replayDetail;
            result.plannedInteractions = first.plannedInteractions; result.completedReplaySteps = first.completedReplaySteps;
            result.configurationReport = WorstByIndex(reports.Select(report => report.configurationReport));
            result.objectConfigurationReport = WorstByIndex(reports.Select(report => report.objectConfigurationReport));
            result.connectivityReport = WorstByIndex(reports.Select(report => report.connectivityReport));
            for (int index = 0; index < first.outcomes.Count; index++)
            {
                var candidates = reports.Select((report, attempt) => (value: report.outcomes[index], number: records[attempt].number)).ToArray();
                string status = candidates.Any(item => item.value.status == "fail") ? "fail" :
                    candidates.Any(item => item.value.status == "pass") ? "pass" : "untested";
                var chosen = candidates.LastOrDefault(item => item.value.status == status).value ?? candidates[0].value;
                var outcome = JsonUtility.FromJson<GameplayProcedureTrace.OutcomeResult>(JsonUtility.ToJson(chosen));
                var design = candidates.Select(item => item.value).Where(value => value.approvedRequirement?.IsApproved == true).ToArray();
                if (design.Length > 0)
                {
                    var designEvidence = design.FirstOrDefault(value => value.requirementVerdict == "fail") ??
                        design.FirstOrDefault(value => value.requirementVerdict == "pass") ?? design[0];
                    outcome.approvedRequirement = designEvidence.approvedRequirement;
                    outcome.requirementVerdict = designEvidence.requirementVerdict;
                    outcome.requirementEvidence = designEvidence.requirementEvidence;
                }
                outcome.assessments = candidates.SelectMany(item => item.value.assessments ?? new List<TesterAssessment>()).ToList();
                outcome.detail = string.Join("; ", candidates.Select(item => $"Attempt {item.number}: {item.value.status}")) +
                    ". Outcomes and prerequisites were evaluated separately in each attempt.";
                result.outcomes.Add(outcome);
            }
            for (int attempt = 0; attempt < reports.Length; attempt++)
            {
                var report = reports[attempt]; var record = records[attempt];
                result.orderViolations += report.orderViolations;
                result.timeouts += report.timeouts; result.runtimeErrors += report.runtimeErrors; result.omitted += report.omitted;
                var connectionMap = new Dictionary<int, int>();
                for (int index = 0; index < report.connections.Count; index++)
                {
                    var connection = report.connections[index];
                    int mapped = result.connections.FindIndex(existing => existing.MatchesSource(connection.source, connection.bindingId, connection.bindingMember) &&
                        (string.IsNullOrEmpty(existing.bindingId) == string.IsNullOrEmpty(connection.bindingId)) && existing.kind == connection.kind &&
                        existing.receivers.SequenceEqual(connection.receivers));
                    if (mapped < 0) { mapped = result.connections.Count; result.connections.Add(connection); }
                    connectionMap[index] = mapped;
                }
                foreach (var entry in report.events)
                {
                    var copy = JsonUtility.FromJson<GameplayProcedureTrace.Occurrence>(JsonUtility.ToJson(entry));
                    copy.connection = connectionMap[entry.connection]; copy.attempt = record.number;
                    copy.seconds += record.startSeconds;
                    copy.lastSeconds = Math.Max(entry.seconds, entry.lastSeconds) + record.startSeconds;
                    copy.lastFrame = Math.Max(entry.frame, entry.lastFrame); copy.count = Math.Max(1, entry.count);
                    result.events.Add(copy);
                }
            }
            result.events = ConsolidateTimeline(result.events);
            GameplayProcedureTrace.Score(result, first.outcomes.Count);
            if (result.procedural != null)
                result.procedural.observed += $" Session coverage across {records.Length} separate attempts; any failed attempt remains a failure in this summary.";
            return result;
        }

        private static ReportObservation[] WorstByIndex(IEnumerable<ReportObservation[]> sets)
        {
            var arrays = sets.Select(set => set ?? Array.Empty<ReportObservation>()).ToArray();
            int length = arrays.Length == 0 ? 0 : arrays.Max(array => array.Length);
            return Enumerable.Range(0, length).Select(index => arrays.Where(array => index < array.Length).Select(array => array[index])
                .OrderBy(item => item.status == "fail" ? 0 : item.status == "pass" ? 2 : 1).First()).ToArray();
        }

        public static List<GameplayProcedureTrace.Occurrence> ConsolidateTimeline(IEnumerable<GameplayProcedureTrace.Occurrence> entries)
        {
            var rows = new List<GameplayProcedureTrace.Occurrence>();
            foreach (var original in entries)
            {
                var entry = JsonUtility.FromJson<GameplayProcedureTrace.Occurrence>(JsonUtility.ToJson(original));
                entry.count = Math.Max(1, entry.count); entry.lastFrame = Math.Max(entry.frame, entry.lastFrame);
                entry.lastSeconds = Math.Max(entry.seconds, entry.lastSeconds);
                var last = rows.LastOrDefault();
                bool same = last != null && last.attempt == entry.attempt && last.connection == entry.connection;
                bool methodPair = same && last.detail == "Method entered; precondition satisfied." &&
                    entry.detail?.StartsWith("Method returned normally", StringComparison.Ordinal) == true && entry.frame == last.lastFrame;
                bool repeated = same && entry.detail != null && entry.detail == last.detail && entry.seconds - last.lastSeconds <= .25;
                if (methodPair || repeated)
                {
                    last.lastFrame = entry.lastFrame; last.lastSeconds = entry.lastSeconds;
                    last.count += entry.count;
                    if (methodPair) last.detail = "Method entry and normal return verified. " + entry.detail;
                }
                else rows.Add(entry);
            }
            return rows;
        }
    }
}
