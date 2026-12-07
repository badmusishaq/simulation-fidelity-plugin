using System;
using System.Linq;

namespace SimulationFidelity
{
    public sealed class ActivationOrderEvidence
    {
        private bool[] previous;
        private readonly long[] seen;
        private bool invalidOrder, ambiguous;
        public bool InitiallyActive { get; }
        public int Passed { get; private set; }
        public bool Finished => InitiallyActive || invalidOrder || ambiguous || Passed == seen.Length;
        public string Status => InitiallyActive || ambiguous || seen.All(value => value == 0) ? "untested" : Passed == seen.Length && !invalidOrder ? "pass" : "fail";
        public ActivationOrderEvidence(bool[] initial)
        {
            previous=(bool[])initial.Clone(); seen=new long[initial.Length]; InitiallyActive=initial.Any(value=>value);
        }
        public void Sample(bool[] active,long frame)
        {
            if(Finished)return;
            for(int i=0;i<seen.Length;i++) if(active[i]&&!previous[i]&&seen[i]==0)seen[i]=frame+1;
            previous=(bool[])active.Clone();
            for(int i=1;i<seen.Length;i++)
                if(seen[i]>0 && (seen[i-1]==0||seen[i]<seen[i-1]))invalidOrder=true;
                else if(seen[i]>0&&seen[i]==seen[i-1])ambiguous=true;
            while(Passed<seen.Length&&seen[Passed]>0&&(Passed==0||seen[Passed]>seen[Passed-1]))Passed++;
        }
    }
}
