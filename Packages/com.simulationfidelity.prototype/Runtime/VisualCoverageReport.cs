using System;

namespace SimulationFidelity
{
    [Serializable] public sealed class VisualCoverageItem
    {
        public string property, status, detail;
        public VisualCoverageItem(string property,string status,string detail)
        {this.property=property;this.status=status;this.detail=detail;}
    }

    [Serializable] public sealed class VisualCoverageReport
    {
        public const string ScopeNotice="The visual number covers automated checks of captured samples only. It is not comprehensive perceptual fidelity; assessment needs are unscored and do not receive pass credit.";
        public VisualCoverageItem[] automated=Array.Empty<VisualCoverageItem>();
        public VisualCoverageItem[] needsAssessment=AssessmentNeeds();
        public static VisualCoverageItem[] AssessmentNeeds()=>new[]
        {
            new VisualCoverageItem("Aliasing and temporal stability","untested","Assess jagged edges, shimmer and flicker during motion at the target device's viewing conditions."),
            new VisualCoverageItem("Readability and contrast","untested","Assess text size, legibility, contrast and occlusion. Canvas viewport coverage does not establish readability."),
            new VisualCoverageItem("Material and texture appearance","untested","Assess intended materials, shader appearance, UVs and texture content. Resolution and mip policy do not establish correctness."),
            new VisualCoverageItem("Required world content","untested","Assess missing or incorrect world objects against intended content. Inventory counts and low-resolution image similarity do not verify object completeness."),
            new VisualCoverageItem("Lighting correctness","untested","Assess shadows, exposure, baked/realtime appearance and probe artifacts. Lighting inventory is diagnostic; RGB similarity is a proxy, not semantic correctness."),
            new VisualCoverageItem("Geometry appearance and LOD transitions","untested","Assess silhouettes, visible detail, popping and LOD transitions. Triangle/vertex workload belongs to Performance, not an appearance verdict.")
        };
    }
}
