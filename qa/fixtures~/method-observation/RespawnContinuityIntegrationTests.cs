using System.Collections;
using NUnit.Framework;
using SimulationFidelity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

// Copy this QA fixture only into an isolated test project, as documented.
public sealed class RespawnContinuityIntegrationTests
{
    private const string ScenePath = "Assets/XFAMRespawnRegression.unity";
    private const string ProfileId = "xfam-respawn-regression";
    [UnityTest]
    public IEnumerator PersistentCaptureSurvivesAnActualSceneReload()
    {
        var empty = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.SaveScene(empty, ScenePath);
        SessionState.SetBool(GameplayProcedureTrace.FinishKey, false);
        SessionState.SetBool(GameplayProcedureTrace.NewAttemptKey, false);
        SessionState.SetString(ProjectTimingProbe.ProjectRunKey, JsonUtility.ToJson(new ProjectTimingProbe.ProjectRun {
            scenePath = ScenePath, profileId = ProfileId, editorTarget = "StandaloneWindows64", captureGameplayProcedure = true,
            gameplayOutcomes = new GameplayProcedureTrace.OutcomeCheck[0] }));
        yield return new EnterPlayMode();
        var observer = new GameObject("XFAM reload regression observer").AddComponent<ProjectTimingProbe>();
        yield return null;
        yield return null;
        yield return SceneManager.LoadSceneAsync(ScenePath);
        yield return null;
        yield return null;
        yield return null;
        Assert.That(observer != null, Is.True, "Capture observer must survive the scene reload.");
        var checkpoint = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(SessionState.GetString(GameplayProcedureTrace.ReportKey + ProfileId, ""));
        Assert.That(checkpoint.attempts.Count, Is.EqualTo(1));
        Assert.That(checkpoint.attempts[0].reason, Does.Contain("respawn"));
        Assert.That(EditorApplication.isPlaying, Is.True, "Respawn must not stop capture.");
        yield return new ExitPlayMode();
        var final = JsonUtility.FromJson<GameplayProcedureTrace.Capture>(SessionState.GetString(GameplayProcedureTrace.ReportKey + ProfileId, ""));
        Assert.That(final.attempts.Count, Is.EqualTo(2), "A fresh attempt must be bound after reload.");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        AssetDatabase.DeleteAsset(ScenePath);
        SessionState.EraseString(GameplayProcedureTrace.ReportKey + ProfileId);
        SessionState.EraseString(GameplayProcedureTrace.PreviousReportKey + ProfileId);
    }
}
