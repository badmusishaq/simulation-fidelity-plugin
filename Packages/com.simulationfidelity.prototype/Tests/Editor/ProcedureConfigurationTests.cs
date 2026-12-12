using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace SimulationFidelity.Tests
{
    [AttributeUsage(AttributeTargets.Field)] public sealed class RequiredAttribute:Attribute { }
    public sealed class ConfigurationReferenceOwner:MonoBehaviour
    {
        [Required] public GameObject requiredTarget;
        public GameObject optionalTarget;
        public Collider2D colliderTarget;
        public GameObject[] targets;
        [NonSerialized] public GameObject transient;
        public GameObject Getter=>throw new Exception("Configuration validation must not invoke getters");
        public UnityEvent signal=new UnityEvent();public bool ready;
        public void Receive() { }
    }
    public sealed class ProcedureConfigurationTests
    {
        private GameObject a,b;
        private ConfigurationReferenceOwner owner;
        private GameplayProcedureTrace.Participant participant;
        private Scene Scene=>SceneManager.GetActiveScene();
        [SetUp] public void Setup()
        {
            a=new GameObject("Generic configuration source");b=new GameObject("Generic configuration partner");owner=a.AddComponent<ConfigurationReferenceOwner>();
            participant=new GameplayProcedureTrace.Participant {path=a.name};
            UnityEditor.Events.UnityEventTools.AddPersistentListener(owner.signal,owner.Receive);
        }
        [TearDown] public void Cleanup(){UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);}
        private string[] Issues()=>ProcedureConfigurationRules.Validate(Scene,a,participant);
        private void Pair(bool twoD,ProcedureCollisionMode mode=ProcedureCollisionMode.Trigger)
        {
            if(twoD){a.AddComponent<BoxCollider2D>().isTrigger=true;b.AddComponent<BoxCollider2D>();a.AddComponent<Rigidbody2D>();}
            else {a.AddComponent<BoxCollider>().isTrigger=true;b.AddComponent<BoxCollider>();a.AddComponent<Rigidbody>();}
            participant.collisions=new[]{new ProcedureCollisionRequirement {otherPath=b.name,dimension=twoD?ProcedurePhysicsDimension.TwoD:ProcedurePhysicsDimension.ThreeD,mode=mode}};
        }
        [TestCase(true)][TestCase(false)] public void CollisionPairRequiresEnabledCompatibleBodies(bool twoD)
        {
            Pair(twoD);Assert.That(Issues(),Is.Empty);
            if(twoD)a.GetComponent<Rigidbody2D>().simulated=false;else a.GetComponent<Rigidbody>().detectCollisions=false;
            Assert.That(Issues().Single(),Does.Contain("no compatible"));
        }
        [TestCase(true)][TestCase(false)] public void IgnoredColliderPairFailsWithoutChangingLayerMatrix(bool twoD)
        {
            Pair(twoD);
            if(twoD)Physics2D.IgnoreCollision(a.GetComponent<Collider2D>(),b.GetComponent<Collider2D>(),true);
            else Physics.IgnoreCollision(a.GetComponent<Collider>(),b.GetComponent<Collider>(),true);
            Assert.That(Issues(),Is.Not.Empty);
        }
        [TestCase(true)][TestCase(false)] public void ExcludedLayerPairCannotPassCollisionCompatibility(bool twoD)
        {
            Pair(twoD);a.layer=8;b.layer=9;
            bool previous=twoD?Physics2D.GetIgnoreLayerCollision(8,9):Physics.GetIgnoreLayerCollision(8,9);
            try
            {
                if(twoD)Physics2D.IgnoreLayerCollision(8,9,true);else Physics.IgnoreLayerCollision(8,9,true);
                Assert.That(Issues(),Is.Not.Empty);
                if(twoD)Physics2D.IgnoreLayerCollision(8,9,false);else Physics.IgnoreLayerCollision(8,9,false);
                Assert.That(Issues(),Is.Empty);
            }
            finally {if(twoD)Physics2D.IgnoreLayerCollision(8,9,previous);else Physics.IgnoreLayerCollision(8,9,previous);}
        }
        [TestCase(true)][TestCase(false)] public void CollisionModeAndMissingPartnerAreExplicitFailures(bool twoD)
        {
            Pair(twoD,ProcedureCollisionMode.Contact);Assert.That(Issues(),Is.Not.Empty);
            participant.collisions[0].mode=ProcedureCollisionMode.Trigger;Assert.That(Issues(),Is.Empty);
            participant.collisions[0].otherPath="Missing partner";Assert.That(Issues().Single(),Does.Contain("missing"));
        }
        [TestCase(true)][TestCase(false)] public void RequiredColliderCannotPassOnStaticStaticPair(bool twoD)
        {
            Pair(twoD);
            if(twoD)UnityEngine.Object.DestroyImmediate(a.GetComponent<Rigidbody2D>());else UnityEngine.Object.DestroyImmediate(a.GetComponent<Rigidbody>());
            Assert.That(Issues(),Is.Not.Empty);
        }
        [Test] public void Required2DBodyAndColliderRejectNonSimulatedBody()
        {
            a.AddComponent<BoxCollider2D>();var body=a.AddComponent<Rigidbody2D>();body.simulated=false;
            participant.requiredComponents="Rigidbody2D, Collider2D";
            Assert.That(Issues().Any(s=>s.Contains("simulated = true")),Is.True);
            Assert.That(Evaluate(new[]{Check()}).objectConfigurationReport.Single().status,Is.EqualTo("fail"));
            body.simulated=true;Assert.That(Evaluate(new[]{Check()}).objectConfigurationReport.Single().status,Is.EqualTo("pass"));
        }
        private void Reference(string field="requiredTarget")=>participant.references=new[]{new ProcedureReferenceRequirement {component=typeof(ConfigurationReferenceOwner).FullName,field=field}};
        [Test] public void RequiredReferenceNeedsAssignmentAndExactExpectedTarget()
        {
            Reference();Assert.That(Issues().Single(),Does.Contain("missing"));
            owner.requiredTarget=b;Assert.That(Issues(),Is.Empty);
            participant.references[0].expectedTargetPath=a.name;Assert.That(Issues().Single(),Does.Contain("expected object"));
            participant.references[0].expectedTargetPath=b.name;Assert.That(Issues(),Is.Empty);
        }
        [TestCase("Getter")][TestCase("transient")][TestCase("absent")]
        public void UnsupportedReferenceMemberCannotPassOrInvokeCode(string field)
        {Reference(field);Assert.That(Issues().Single(),Does.Contain("not a supported serialized field"));}
        [Test] public void RequiredReferenceArrayMustBeNonEmptyAndHaveNoMissingEntries()
        {
            Reference("targets");owner.targets=Array.Empty<GameObject>();Assert.That(Issues().Single(),Does.Contain("empty"));
            owner.targets=new[]{b,(GameObject)null};Assert.That(Issues(),Is.Not.Empty);
            owner.targets=new[]{b};Assert.That(Issues(),Is.Empty);
        }
        [Test] public void EnabledTargetIsExplicitNotAssumedForEveryReference()
        {
            Reference("colliderTarget");owner.colliderTarget=b.AddComponent<BoxCollider2D>();owner.colliderTarget.enabled=false;
            Assert.That(Issues(),Is.Empty);participant.references[0].requireEnabledTarget=true;Assert.That(Issues(),Is.Not.Empty);
            owner.colliderTarget.enabled=true;Assert.That(Issues(),Is.Empty);
        }
        [Test] public void DiscoveryKeepsOptionalReferencesOptionalAndRequirementsEditable()
        {
            var check=Check();ProcedureConfigurationDiscovery.Populate(Scene,new[]{check});
            Assert.That(participant.references.Select(r=>r.field),Is.EqualTo(new[]{"requiredTarget"}));
            participant.references[0].expectedTargetPath=b.name;ProcedureConfigurationDiscovery.Populate(Scene,new[]{check});
            Assert.That(participant.references.Length,Is.EqualTo(1));Assert.That(participant.references[0].expectedTargetPath,Is.EqualTo(b.name));
        }
        [TestCase(true)][TestCase(false)] public void EditorAndTransportedPlayerProfileHaveIdenticalConfigurationAndScores(bool valid)
        {
            Pair(true);Reference();owner.requiredTarget=valid?b:null;
            var definition=new[]{Check()};var packet=ScriptableObject.CreateInstance<DevicePerformanceSettings>();
            try
            {
                packet.procedureChecks=definition;
                var transported=JsonUtility.FromJson<ConfigurationPacket>(JsonUtility.ToJson(new ConfigurationPacket {checks=packet.procedureChecks}));
                var editor=Evaluate(definition);var player=Evaluate(transported.checks);
                Assert.That(player.objectConfigurationReport.Single().status,Is.EqualTo(valid?"pass":"fail"));
                Assert.That(player.objectConfigurationReport.Single().text,Is.EqualTo(editor.objectConfigurationReport.Single().text));
                Assert.That(player.procedural.score,Is.EqualTo(editor.procedural.score));
                var restored=JsonUtility.FromJson<GameplayProcedureTrace.Capture>(JsonUtility.ToJson(player));
                Assert.That(restored.procedural.score,Is.EqualTo(editor.procedural.score));
            }
            finally {UnityEngine.Object.DestroyImmediate(packet);}
        }
        [Test] public void InvalidAlternativeLowersConfigurationButDoesNotBlockValidExecution()
        {
            var invalid=new GameplayProcedureTrace.Participant {path=a.name,alternativeGroup="choices",references=new[]{new ProcedureReferenceRequirement {
                component=typeof(ConfigurationReferenceOwner).FullName,field="requiredTarget"}}};
            var valid=new GameplayProcedureTrace.Participant {path=b.name,alternativeGroup="choices"};
            var check=Check();check.participants=new[]{invalid,valid};
            var result=Evaluate(new[]{check});
            Assert.That(result.objectConfigurationReport.Count(r=>r.status=="fail"),Is.EqualTo(1));
            Assert.That(result.outcomes.Single().status,Is.EqualTo("pass"));
            Assert.That(result.procedural.score,Is.LessThan(1));
        }
        [Serializable] private sealed class ConfigurationPacket {public GameplayProcedureTrace.OutcomeCheck[] checks;}
        private GameplayProcedureTrace.OutcomeCheck Check()=>new GameplayProcedureTrace.OutcomeCheck {
            trigger=a.name+" · ConfigurationReferenceOwner.signal",targetPath=a.name,component=typeof(ConfigurationReferenceOwner).FullName,
            member="ready",expected=true,seconds=0,participants=new[]{participant}};
        private GameplayProcedureTrace.Capture Evaluate(GameplayProcedureTrace.OutcomeCheck[] checks)
        {
            owner.ready=false;using var trace=new GameplayProcedureTrace(Scene,checks);trace.StartEvaluation("StandaloneWindows64");
            owner.ready=true;owner.signal.Invoke();trace.FinishEvaluation();return trace.report;
        }
    }
}
