using NUnit.Framework;
using UnityEngine;

namespace SimulationFidelity.Tests
{
    public sealed class BooleanHandoffTestReceiver : MonoBehaviour
    {
        public bool locked;
        public Animator graphics;
    }
    public sealed class BooleanHandoffDiscoveryTests
    {
        GameObject item;
        BooleanHandoffTestReceiver receiver;
        GameObject actor;
        [SetUp] public void Setup() { item = new GameObject("Receiver"); receiver = item.AddComponent<BooleanHandoffTestReceiver>(); receiver.graphics = item.AddComponent<Animator>(); }
        [TearDown] public void Cleanup() { Object.DestroyImmediate(item); if (actor != null) Object.DestroyImmediate(actor); }
        [Test] public void TimedColliderGateIsDistinctFromItsUnlockField()
        {
            actor = new GameObject("Actor"); actor.tag = "Player"; actor.AddComponent<CapsuleCollider>();
            item.AddComponent<BoxCollider>().isTrigger = true;
            string source = "const float pause = 0.6f; void Change(bool active) { if(!locked) { graphics.SetBool(\"Visible\", active); } } " +
                "void OnTriggerStay(Collider visitor) { if(locked) return; if(!visitor.CompareTag(\"Player\")) return; elapsed += Time.deltaTime; if(elapsed >= pause) { elapsed = pause; Change(true); } }";
            var result = InteractionDiscovery.InferTimedApproach(receiver, source,
                new GameplayProcedureTrace.OutcomeCheck { trigger="unlock event",member="locked",expected=false });
            Assert.That(result, Is.Not.Null); Assert.That(result.trigger, Is.EqualTo("unlock event"));
            Assert.That(result.member, Is.EqualTo("Visible")); Assert.That(result.requireTransition, Is.True);
            Assert.That(result.approachActorPath, Is.EqualTo("Actor"));
            Assert.That(result.approachTriggerPath, Is.EqualTo("Receiver"));
            Assert.That(result.seconds, Is.EqualTo(1.6f).Within(.001));
            Assert.That(InteractionDiscovery.InferTimedApproach(receiver, source.Replace("elapsed += Time.deltaTime;", "OtherLogic();"),
                new GameplayProcedureTrace.OutcomeCheck { member="locked",expected=false }), Is.Null);
        }
        [TestCase("true", true)] [TestCase("false", false)]
        public void FlatAssignmentIsAFieldOutcomeNotAnOpenAnimation(string value, bool expected)
        {
            var check = InteractionDiscovery.InferBooleanReceiver(receiver, "Change", "void Change() { locked = " + value + "; }", null);
            Assert.That(check.member, Is.EqualTo("locked")); Assert.That(check.expected, Is.EqualTo(expected));
            Assert.That(check.animatorParameter, Is.False); Assert.That(check.methodTrigger, Is.Null);
        }
        [TestCase(true)] [TestCase(false)] public void BoundBooleanArgumentAndGuardAreCarriedIntoAnimatorOutcome(bool braces)
        {
            string statement = "graphics.SetBool(\"Open\", state);";
            var check = InteractionDiscovery.InferBooleanReceiver(receiver, "Change", "void Change(bool state) { if(!locked) " + (braces ? "{" + statement + "}" : statement) + " }", true);
            Assert.That(check.member, Is.EqualTo("Open")); Assert.That(check.expected, Is.True);
            Assert.That(check.eventGuardMember, Is.EqualTo("locked")); Assert.That(check.eventGuardExpected, Is.False);
            Assert.That(check.animatorParameter, Is.True);
        }
        [TestCase("void Change() { if(locked) locked = false; }")]
        [TestCase("void Change() { locked = true; locked = false; }")]
        [TestCase("void Change() { /* locked = false; */ }")]
        [TestCase("void Change(bool state) { graphics.SetBool(\"Open\", state); }")]
        public void AmbiguousConditionalOrUnboundValuesAreNotCertified(string source) =>
            Assert.That(InteractionDiscovery.InferBooleanReceiver(receiver, "Change", source, null), Is.Null);
        [Test] public void EventMergePreservesReviewedDefinitionWithoutDuplicatingIt()
        {
            var saved = new GameplayProcedureTrace.OutcomeCheck { trigger="source",targetPath="Receiver",component="Example",member="locked",seconds=7 };
            var discovered = new GameplayProcedureTrace.OutcomeCheck { discoveryId="Event outcome · source",trigger="source",targetPath="Receiver",component="Example",member="locked",seconds=0 };
            var merged = InteractionDiscovery.MergeOutcomeChecks(new[]{saved},new[]{discovered});
            Assert.That(merged.Length, Is.EqualTo(1)); Assert.That(merged[0].seconds, Is.EqualTo(7));
        }
    }
}
