using NUnit.Framework;

namespace SimulationFidelity.Tests
{
    public sealed class InteractionResponseScoreTests
    {
        [Test] public void InitialActiveAndSameFrameMilestonesCannotProveOrder()
        {
            var initial=new ActivationOrderEvidence(new[]{true,true}); Assert.That(initial.Status,Is.EqualTo("untested"));
            var tied=new ActivationOrderEvidence(new[]{false,false}); tied.Sample(new[]{true,true},1);
            Assert.That(tied.Status,Is.EqualTo("untested"));
            var ordered=new ActivationOrderEvidence(new[]{false,false}); ordered.Sample(new[]{true,false},1); ordered.Sample(new[]{true,true},2);
            Assert.That(ordered.Status,Is.EqualTo("pass"));
            var wrong=new ActivationOrderEvidence(new[]{false,false}); wrong.Sample(new[]{false,true},1);
            Assert.That(wrong.Status,Is.EqualTo("fail"));
        }
        [TestCase(true,false,0,1,20,"fail")]
        [TestCase(false,false,0,1,20,"untested")]
        [TestCase(true,true,1,1,20,"untested")]
        [TestCase(true,true,0,1,20,"pass")]
        [TestCase(true,true,0,.5f,20,"fail")]
        [TestCase(true,true,0,1,200,"fail")]
        public void ResponseRequiresStableBaselineObservedInputAndTimelyMotion(bool observable,bool delivered,float baseline,float peak,double latency,string expected)
        {
            var replay=new MovementReplay { minimumDistance=1,maximumResponseMilliseconds=100 };
            Assert.That(InteractionResponseScore.Evaluate(replay,observable,delivered,baseline,peak,latency,out float score),Is.EqualTo(expected));
            if(expected!="pass")Assert.That(score,Is.LessThan(1));
        }
    }
}
