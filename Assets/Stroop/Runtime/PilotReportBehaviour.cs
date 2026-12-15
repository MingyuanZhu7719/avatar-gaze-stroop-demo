#if !UNITY_5_3_OR_NEWER
using System;
using System.Linq;

namespace AvatarStroop.Runtime
{
    internal sealed partial class PilotReport
    {
        static string Ordinal(PilotAnalysisTrial t, int position)
        {
            var n = PilotStudyAnalysis.Number(t.Get("trial_index"));
            return n >= 0 && n == Math.Floor(n.Value) ? N(n + 1) : N(position + 1);
        }
        static string Outcome(PilotAnalysisTrial t)
        {
            if (t.Flags.Count > 0)
                return "Review";
            switch (t.Get("outcome"))
            {
                case "Censored":
                    return "Censored";
                case "Interrupted":
                    return "Interrupted";
                case "TimedOut":
                    return "Timed out";
                case "Pending":
                    return "Pending";
                case "Responded":
                    return t.Correct == true ? "Correct" : "Incorrect";
                default:
                    return "Unknown";
            }
        }
        void Behaviour(PilotStudyAnalysis a, PilotBlockAudit b)
        {
            var trials = a.Trials.Where(t => t.Block == b).ToArray();
            if (trials.Length == 0)
            {
                Note("No formal trials were recorded. Check the block audit for interruptions.", true);
                return;
            }
            Add("<h4>Formal task performance</h4>");
            Begin("Trial type", "Planned", "Correct / scored", "Accuracy", "Censored", "Correct RTs", "Median (ms)", "Q1–Q3 (ms)", "Mean (ms)");
            foreach (var g in b.Behaviour.OrderBy(x => x.Difficulty))
                Row(LevelName(g.Difficulty), g.Trials.Length, g.Correct + " / " + g.AccuracyN, P(g.Accuracy),
                    g.Trials.Count(x => x.Get("outcome") == "Censored"),
                    g.Times.Length, Ms(g.Median), Ms(g.Q1) + " – " + Ms(g.Q3), Ms(g.Mean));
            End();
            var low = b.Behaviour.FirstOrDefault(g => g.Difficulty == "Congruent" || g.Difficulty == "SetSize12");
            var high = b.Behaviour.FirstOrDefault(g => g.Difficulty == "Incongruent" || g.Difficulty == "SetSize24");
            if (low != null && high != null && low.Median.HasValue && high.Median.HasValue)
            {
                var median = high.Median - low.Median;
                var mean = high.Mean - low.Mean;
                string caution = median * mean < 0
                    ? " The median and mean differences have opposite signs. Check the longest reaction times."
                    : "";
                Note(LevelName(high.Difficulty) + " minus " + LevelName(low.Difficulty).ToLowerInvariant() +
                    " within this block. The median correct RT difference was " + Diff(median) +
                    " ms and the mean difference was " + Diff(mean) + " ms." + caution +
                    " See contrasts.csv for paired Live–Yoked differences.");
            }
            Add("<h4>Reaction time by trial <small> · Presentation order · ms</small></h4>");
            Plot(trials, b);
            var tail = trials.Select((t, i) => new { t, i }).Where(x => x.t.LongTail).ToList();
            if (tail.Count > 0)
            {
                string indices = String.Join(", ", tail.Select(x => Ordinal(x.t, x.i)));
                Add("<p>", tail.Count == 1 ? "Trial " : "Trials ", H(indices), " exceeded 5 s. The longest RT was ",
                    N(tail.Max(x => x.t.ReactionSeconds), 3), " s. Long RTs remain in the descriptive statistics.</p>");
            }
            Add("<p class='sub'>Reaction time (RT) runs from software confirmation of stimulus presentation to input capture. It includes display and controller latency. Trials unfinished at the block cutoff are censored and excluded from accuracy and RT. Explicit visual search timeouts count as incorrect.</p>",
                "<details><summary>Responses and inclusion by trial (", trials.Length, ")</summary>");
            Begin("Trial", "Trial type", "Response", "Outcome", "RT (ms)", "Descriptive RT", "Primary RT", "Notes");
            for (int i = 0; i < trials.Length; i++)
            {
                var t = trials[i];
                Row(Ordinal(t, i), LevelName(PilotBehaviour.Level(t)), t.Get("response"), Outcome(t), Ms(t.ReactionSeconds),
                    t.DescriptiveRtIncluded ? "Included" : "Excluded", t.RtIncluded ? "Included" : "Excluded",
                    t.LongTail ? "Over 5 s" : t.Flags.Count > 0 ? String.Join(", ", t.Flags) : t.Get("reason"));
            }
            End();
            Add("</details>");
        }

        static string Axis(double n) => n.ToString("0.##", Inv);
        void Plot(PilotAnalysisTrial[] trials, PilotBlockAudit b)
        {
            bool search = b.Task == "VisualSearch", colour = b.Task == "InkColour" || b.Task == "WordMeaning";
            Add("<div class='key'><span class='dot'>● ", search ? "12 backpacks" : colour ? "Congruent" : "Correct", "</span>",
                search || colour ? "<span class='square'>■ " + (search ? "24 backpacks" : "Incongruent") + "</span>" : "",
                "<span class='cross'>× Incorrect</span><span>◇ Censored, timed out or missing RT</span><span>Dashed line at 5 s for reference</span></div>");
            double max = trials.Where(t => t.Flags.Count == 0 && t.Get("outcome") == "Responded" && t.ReactionSeconds > 0).
                Select(t => t.ReactionSeconds.Value).DefaultIfEmpty(0).Max();
            double step = max <= 8 ? 2 : Math.Max(2, Math.Ceiling(max / 4));
            double ceiling = 4 * step;
            Func<double, double> y = s => 222 - 196 * s / ceiling;
            Func<int, double> x = i => 72 + 858 * (i + .5) / trials.Length;
            Add("<div class='plot' tabindex='0'><svg role='img' aria-label='Reaction time in milliseconds by trial. The table below lists the same observations.' viewBox='0 0 955 280'>",
                "<rect x='72' y='18' width='858' height='204' rx='5' fill='#f6f9fa'/>");
            for (int i = 0; i <= 4; i++)
            {
                double v = i * step;
                Add("<path d='M72 ", Axis(y(v)), "H930' stroke='#dae5ea'/><text x='62' y='", Axis(y(v) + 5),
                    "' text-anchor='end'>", N(v * 1000), "</text>");
            }
            Add("<path d='M72 ", Axis(y(5)), "H930' stroke='#aa6026' stroke-dasharray='5 5'/>");
            int interval = Math.Max(1, (int) Math.Ceiling(trials.Length / 10d));
            for (int i = 0; i < trials.Length; i++)
            {
                var t = trials[i];
                string level = PilotBehaviour.Level(t);
                string index = Ordinal(t, i);
                bool valid = t.Flags.Count == 0 && t.Get("outcome") == "Responded" && t.ReactionSeconds > 0;
                string cx = Axis(x(i)), cy = valid ? Axis(y(t.ReactionSeconds.Value)) : "237";
                Add("<g transform='translate(", cx, " ", cy, ")'><title>Trial ", index, " · ", H(LevelName(level)), " · ", Outcome(t),
                    valid ? " · " + Ms(t.ReactionSeconds) + " ms" : "", "</title>");
                if (!valid)
                    Add("<path d='M0 -6L6 0L0 6L-6 0Z' fill='white' stroke='#53677c' stroke-width='2'/>");
                else if (t.Correct != true)
                    Add("<path d='M-5 -5L5 5M-5 5L5 -5' stroke='#ae4927' stroke-width='2.7'/>");
                else if (level == "Incongruent" || level == "SetSize24")
                    Add("<rect x='-4.6' y='-4.6' width='9.2' height='9.2' rx='1' fill='#3756b1'/>");
                else
                    Add("<circle r='5' fill='#057c76'/>");
                if (t.LongTail)
                    Add("<text y='-11' text-anchor='middle'>", index, "</text>");
                Add("</g>");
                if (i == 0 || i == trials.Length - 1 || ((i + 1) % interval == 0 && i > 1 && i + 2 < trials.Length))
                    Add("<text x='", cx, "' y='261' text-anchor='middle'>", index, "</text>");
            }
            Add("</svg></div>");
        }

        void Ratings(PilotBlockAudit b)
        {
            string[] names = { "Feeling watched", "Feeling evaluated", "Worry about negative evaluation", "Observer responsiveness",
                "Social presence", "Mental effort" };
            Add("<div class='panel'><h3>Ratings · ", H(TaskName(b.Task)), " / ", H(ConditionName(b.Condition)), " · ", H(Identity(b)), "</h3>",
                "<p class='sub'>Each item uses a 1–5 scale. Unanswered items, “Cannot judge” and items that do not apply without an avatar are listed separately. No composite score is calculated.</p>");
            Begin("Item", "Source field", "Rating", "Status");
            for (int i = 0; i < b.Items.Count; i++)
            {
                var item = b.Items[i];
                string state = item.Status == "valid" ? "Valid" : item.Status == "CannotJudge" ? "Cannot judge" :
                    item.Status == "NotApplicableNoAvatar" ? "N/A without an avatar" : item.Status == "unanswered" ? "Unanswered" :
                    item.Status == "out_of_range" ? "Out of range" : item.Status == "duplicate" ? "Duplicate" : "Review";
                Row(names[i], item.Item, N(item.Value), state);
            }
            End();
            Add("</div>");
        }
    }
}
#endif
