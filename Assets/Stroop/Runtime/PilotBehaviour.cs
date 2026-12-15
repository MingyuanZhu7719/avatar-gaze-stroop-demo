#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;

namespace AvatarStroop.Runtime
{
    // One group per actual attempt and difficulty. No pooling across attempts,
    // conditions, different tasks or multiple sessions of the same participant.
    internal sealed class PilotBehaviour
    {
        internal readonly PilotAnalysisTrial[] Trials;
        internal readonly string Difficulty;
        internal readonly int AccuracyN, Correct;
        internal readonly double[] Times;
        internal double? Median => PilotStats.Quantile(Times, .5);
        internal double? Q1 => PilotStats.Quantile(Times, .25);
        internal double? Q3 => PilotStats.Quantile(Times, .75);
        internal double? Mean => Times.Length == 0 ? (double?) null : Times.Average();
        internal double? Accuracy => PilotStats.Ratio(Correct, AccuracyN);

        internal PilotBehaviour(IGrouping<string, PilotAnalysisTrial> group)
        {
            Difficulty = group.Key;
            Trials = group.ToArray();
            AccuracyN = Trials.Count(t => t.DescriptiveAccuracyIncluded);
            Correct = Trials.Count(t => t.DescriptiveAccuracyIncluded && t.Correct == true);
            Times = Trials.Where(t => t.DescriptiveRtIncluded).Select(t => t.ReactionSeconds.Value).OrderBy(t => t).ToArray();
        }

        internal static string Level(PilotAnalysisTrial t)
        {
            switch (t.Get("task"))
            {
                case "VisualSearch":
                    return "SetSize" + t.Get("set_size");
                case "InkColour":
                case "WordMeaning":
                    var congruent = PilotStudyAnalysis.Boolean(t.Get("congruent"));
                    return !congruent.HasValue || t.Flags.Contains("congruency_conflict") || t.Flags.Contains("colour_invalid")
                        ? "Unknown" : congruent.Value ? "Congruent" : "Incongruent";
                default:
                    return "NotApplicable";
            }
        }

        internal static string Explain(string descriptiveReason, string blockExclusions)
        {
            return String.Join(";", new[] { descriptiveReason, blockExclusions }.Where(x => x != ""));
        }

        internal static void Write(PilotStudyAnalysis a, StudyAnalysisFiles.Table blocks, StudyAnalysisFiles.Table differences)
        {
            foreach (var b in a.Audit)
            {
                string exclusions = PilotStudyAnalysisFiles.Exclusions(b);
                foreach (var g in b.Behaviour)
                {
                    var all = g.Trials;
                    blocks.Add(a.ParticipantId, a.SessionId, b.Task, b.Condition, b.Index, b.Attempt, b.Retest, b.Purpose,
                        b.Completed ? "Completed" : "IncompleteOrInterrupted", g.Difficulty, all.Length,
                        all.Count(x => x.Get("outcome") == "Responded"), all.Count(x => x.Get("outcome") == "TimedOut"),
                        all.Count(x => x.Get("outcome") == "Censored"), all.Count(x => x.Get("outcome") == "Interrupted"),
                        g.AccuracyN, g.Accuracy, g.Times.Length, g.Median, g.Mean, b.Primary, b.LiveDegraded, exclusions,
                        g.Q1, g.Q3, all.Count(t => t.LongTail), g.Correct, all.Count(t => t.AccuracyIncluded), all.Count(t => t.RtIncluded),
                        all.Count(t => t.Flags.Count > 0), all.Count(t => t.Get("outcome") == "Pending"));
                }
                bool search = b.Task == "VisualSearch";
                if (!search && b.Task != "InkColour" && b.Task != "WordMeaning")
                    continue;
                string low = search ? "SetSize12" : "Congruent", high = search ? "SetSize24" : "Incongruent";
                var reference = b.Behaviour.FirstOrDefault(g => g.Difficulty == low);
                var target = b.Behaviour.FirstOrDefault(g => g.Difficulty == high);
                differences.Add(a.ParticipantId, a.SessionId, b.Task, b.Condition, b.Index, b.Attempt, b.Retest, b.Purpose, b.Status, b.LiveDegraded,
                    high + "_minus_" + low, target?.Times.Length ?? 0, reference?.Times.Length ?? 0, target?.Median - reference?.Median,
                    target?.Mean - reference?.Mean, target?.Accuracy - reference?.Accuracy, b.Primary, exclusions);
            }
        }
    }
}
#endif
