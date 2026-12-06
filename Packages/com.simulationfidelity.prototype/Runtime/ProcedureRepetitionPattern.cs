#if UNITY_EDITOR
using System;
using System.Text.RegularExpressions;

namespace SimulationFidelity
{
    // A bounded source adapter, not a general C# interpreter. Reject extra branch statements.
    public static class ProcedureRepetitionPattern
    {
        public static bool TryParse(string counter, string completionBody, out RepetitionRule rule)
        {
            rule = null;
            string clean = Regex.Replace(completionBody ?? "", @"@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|/\*[\s\S]*?\*/|//[^\r\n]*", match => new string(' ', match.Length));
            var gate = Regex.Match(clean, @"\bif\s*\(\s*" + Regex.Escape(counter) + @"\s*(?<op>==|>=|<=|>|<)\s*(?<threshold>-?\d+|[A-Za-z_]\w*)\s*\)\s*\{(?<body>[^{}]*)\}");
            if (!gate.Success || Regex.Matches(clean, @"\bif\s*\(\s*" + Regex.Escape(counter) + @"\b").Count != 1) return false;
            string prefix = clean.Substring(0, gate.Index);
            if (Regex.Matches(prefix, "\\{").Count != Regex.Matches(prefix, "\\}").Count ||
                Regex.Matches(clean, @"\b" + Regex.Escape(counter) + @"\s*=(?!=)").Count != 1) return false;
            var branch = Regex.Match(gate.Groups["body"].Value, @"^\s*" + Regex.Escape(counter) + @"\s*=\s*(?<reset>-?\d+)\s*;\s*(?:(?:Vector3|var)\s+(?<scale>\w+)\s*=\s*transform\.localScale\s*;\s*\k<scale>\.x\s*\*=\s*-1(?:f)?\s*;\s*transform\.localScale\s*=\s*\k<scale>\s*;\s*)?(?<state>\w+)\s*=\s*!\s*\k<state>\s*;\s*$");
            if (!branch.Success || !int.TryParse(branch.Groups["reset"].Value, out int reset)) return false;
            string value = gate.Groups["threshold"].Value;
            bool literal = int.TryParse(value, out int threshold);
            if (!literal && !Regex.IsMatch(value, @"^[A-Za-z_]\w*$")) return false;
            rule = new RepetitionRule { enabled = true, resetValue = reset, threshold = threshold, thresholdMember = literal ? null : value,
                stateMember = branch.Groups["state"].Value, flipScaleX = branch.Groups["scale"].Success,
                comparison = gate.Groups["op"].Value == "==" ? ThresholdComparison.Equal : gate.Groups["op"].Value == ">=" ? ThresholdComparison.AtLeast :
                    gate.Groups["op"].Value == ">" ? ThresholdComparison.Greater : gate.Groups["op"].Value == "<=" ? ThresholdComparison.AtMost : ThresholdComparison.Less };
            return true;
        }
    }
}
#endif
