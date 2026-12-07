using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    internal sealed class FidelitySafeguardWindow : EditorWindow
    {
        [SerializeField] private List<ReportObservation> rows=new List<ReportObservation>();
        private Vector2 scroll;
        internal static void Open(ProjectFidelityProfile profile)
        {
            var window=CreateInstance<FidelitySafeguardWindow>(); window.titleContent=new GUIContent("XFAM safeguards");
            window.minSize=new Vector2(420,300); window.Show();
            try { window.Verify(profile); } catch(Exception exception){window.rows.Add(new ReportObservation(exception.Message,"fail"));}
        }
        private void Verify(ProjectFidelityProfile profile)
        {
            var scene=SceneManager.GetSceneByPath(AssetDatabase.GetAssetPath(profile.scene));
            rows.Add(new ReportObservation("Isolated scoring verification · "+scene.name,null));
            rows.Add(new ReportObservation("These are controlled counterexamples using copies of saved visual evidence and read-only scene bindings. They are not gameplay passes. No scene, profile, reference or capture history is changed.",null));
            if(!scene.IsValid()||!scene.isLoaded)throw new InvalidOperationException("Open the profile scene before verifying safeguards.");
            string id=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(profile));
            string data=FidelityReportPersistence.ProjectResult(id);
            var run=string.IsNullOrEmpty(data)?null:JsonUtility.FromJson<ProjectTimingProbe.ProjectRun>(data);
            var reference=profile.renderedVisualReference;
            var observed=run?.renderedOutput;
            if(reference?.frames==VisualOutputCapture.ExpectedFrames&&observed?.frames==VisualOutputCapture.ExpectedFrames)
            {
                string Local(string timestamp) => DateTimeOffset.TryParse(timestamp,out var value) ? value.ToLocalTime().ToString("G") : "Unavailable";
                rows.Add(new ReportObservation($"Visual evidence (local time): reference {Local(reference.capturedUtc)}; observation {Local(observed.capturedUtc)}",null));
                if(reference.graphicCount>0)
                {
                    var missing=JsonUtility.FromJson<VisualOutputCapture>(JsonUtility.ToJson(observed));
                    missing.graphicCount=missing.graphicsVisible=0; missing.graphicSamples=Array.Empty<VisualOutputCapture.GraphicSample>();
                    var verdict=VisualOutputScore.Evaluate(reference,missing);
                    rows.Add(new ReportObservation($"Removed UI requirements from observation: {verdict.status}, Visual {verdict.score*100:F2}/100 (must not pass).",verdict.status=="fail"?"pass":"fail"));
                }
                else rows.Add(new ReportObservation("UI removal counterexample skipped: the saved reference has no required UI.","untested"));
                if(reference.textureInputs?.Length>0)
                {
                    var missing=JsonUtility.FromJson<VisualOutputCapture>(JsonUtility.ToJson(observed));
                    missing.textureInputs=Array.Empty<VisualOutputCapture.TextureInput>();missing.textureInventoryIncomplete=false;
                    var verdict=VisualOutputScore.Evaluate(reference,missing);
                    rows.Add(new ReportObservation($"Removed approved texture inputs: {verdict.status}, Visual {verdict.score*100:F2}/100 (must not pass).",verdict.status=="fail"?"pass":"fail"));
                }
                else
                {
                    var texture=scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<SpriteRenderer>())
                        .Select(renderer=>renderer.sprite?.texture).FirstOrDefault(item=>item!=null);
                    if(texture==null)rows.Add(new ReportObservation("Texture removal counterexample skipped: no saved texture requirement or scene sprite texture is available.","untested"));
                    else
                    {
                        var fixture=JsonUtility.FromJson<VisualOutputCapture>(JsonUtility.ToJson(reference));
                        fixture.textureInputs=new[]{new VisualOutputCapture.TextureInput {key=texture.name,width=texture.width,height=texture.height}};
                        var missing=JsonUtility.FromJson<VisualOutputCapture>(JsonUtility.ToJson(observed)); missing.textureInputs=Array.Empty<VisualOutputCapture.TextureInput>(); missing.textureInventoryIncomplete=false;
                        var verdict=VisualOutputScore.Evaluate(fixture,missing);
                        rows.Add(new ReportObservation($"Removed texture in isolated reference fixture using scene sprite {texture.name}: {verdict.status}, Visual {verdict.score*100:F2}/100. The saved reference has no texture requirements and was not changed.",verdict.status=="fail"?"pass":"fail"));
                    }
                }
            }
            else rows.Add(new ReportObservation("No complete saved visual reference and observation pair. Run the profile first; visual counterexamples skipped.","untested"));
            var input=new MovementReplay { minimumDistance=1,maximumResponseMilliseconds=100 };
            string absent=InteractionResponseScore.Evaluate(input,true,false,0,1,20,out _);
            string moving=InteractionResponseScore.Evaluate(input,true,true,1,1,20,out _);
            rows.Add(new ReportObservation($"Input not delivered despite motion: {absent}; automatic baseline motion: {moving}. Neither may pass.",absent=="fail"&&moving=="untested"?"pass":"fail"));
            rows.AddRange(GameplayProcedureTrace.VerifyScoringSafeguards(scene));
        }
        private void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            if(rows.Count==0)EditorGUILayout.HelpBox("Reopen Verify scoring safeguards from profile setup to run the verification.",MessageType.Info);
            foreach(var row in rows)
            {
                var style=new GUIStyle(EditorStyles.wordWrappedLabel){richText=false};
                if(row.status=="fail")style.normal.textColor=EditorGUIUtility.isProSkin?new Color(1,.42f,.42f):new Color(.68f,.08f,.08f);
                EditorGUILayout.LabelField((string.IsNullOrEmpty(row.status)?"":row.status.ToUpperInvariant()+" · ")+row.text,style);
                EditorGUILayout.Space();
            }
            EditorGUILayout.EndScrollView();
        }
    }
}
