using System;

namespace SimulationFidelity
{
    [Serializable]
    public sealed class ProcedureRequirementApproval
    {
        public string criteria, approvedBy, approvedUtc;
        public bool verifyRepetitionThreshold;
        public bool useConfiguredVerification;
        public int repetitionThreshold;
        public bool IsApproved => !string.IsNullOrWhiteSpace(criteria) && !string.IsNullOrWhiteSpace(approvedBy) &&
            DateTime.TryParse(approvedUtc, out _);
    }
}
