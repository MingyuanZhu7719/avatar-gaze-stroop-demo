#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using AvatarStroop.Core;
using static AvatarStroop.Runtime.PilotStudyAnalysis;

namespace AvatarStroop.Runtime
{
    // Retain every submitted row. For a per-item distribution, one completed
    // questionnaire can contribute at most once to any response category.
    internal sealed class PilotRatingReview
    {
        internal string Item, Status;
        internal int? Value;
        internal int Records;
        internal static string Classify(Dictionary<string, string> r)
        {
            string missing = Get(r, "missing_reason"), raw = Get(r, "value"), item = Get(r, "item");
            bool absent = Get(r, "condition") == "NoAvatar";
            if (!Enumerable.Range(0, PilotQuestionnaire.Count).Any(i => PilotQuestionnaire.Id(i) == item))
                return "unknown_item";
            if (Get(r, "questionnaire_version") != "" && Get(r, "questionnaire_version") != PilotQuestionnaire.Version)
                return "unknown_version";
            if (raw == "")
            {
                if (missing == "")
                    return "unanswered";
                if (item == "contingency" && ((missing == "CannotJudge" && !absent) || (missing == "NotApplicableNoAvatar" && absent)))
                    return missing;
                return "invalid_missing_reason";
            }
            double? n = Number(raw);
            if (!n.HasValue || n < 1 || n > 5 || Math.Floor(n.Value) != n)
                return "out_of_range";
            if (missing != "" || item == "contingency" && absent)
                return "contradictory";
            return "valid";
        }
        internal static void Inspect(PilotStudyAnalysis a, PilotBlockAudit b)
        {
            var items = a.Ratings.Where(x => Get(x, "task") == b.Task && Get(x, "condition") == b.Condition &&
                Get(x, "block_index") == b.Index && Get(x, "block_attempt") == b.Attempt).ToLookup(x => Get(x, "item"));
            if (!b.Completed && !items.Any())
                return;
            for (int i = 0; i < PilotQuestionnaire.Count; i++)
            {
                string key = PilotQuestionnaire.Id(i);
                var rows = items[key].ToArray();
                string status = rows.Length == 0 ? "unanswered" : rows.Length > 1 ? "duplicate" : Classify(rows[0]);
                b.Items.Add(new PilotRatingReview
                {
                    Item = key,
                    Records = rows.Length,
                    Status = status,
                    Value = status == "valid" ? (int?) Number(Get(rows[0], "value")) : null
                });
            }
        }
        internal static void Write(IEnumerable<PilotStudyAnalysis> analyses, string output)
        {
            var table = new StudyAnalysisFiles.Table("task", "condition", "purpose", "is_retest", "completion", "live_degraded",
                "item", "questionnaires", "valid_n", "rating_1", "rating_2", "rating_3", "rating_4", "rating_5",
                "CannotJudge", "NotApplicableNoAvatar", "unanswered", "out_of_range", "duplicate", "other_invalid");
            var audit = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index",
                "block_attempt", "purpose", "is_retest", "item", "records", "status", "ordinal_rating");
            var data = analyses.SelectMany(a => a.Audit.SelectMany(b => b.Items.Select(x => new { a, b, x }))).ToList();
            foreach (var v in data)
                audit.Add(v.a.ParticipantId, v.a.SessionId, v.b.Task, v.b.Condition, v.b.Index, v.b.Attempt,
                    v.b.Purpose, v.b.Retest, v.x.Item, v.x.Records, v.x.Status, v.x.Value);
            foreach (var group in data.GroupBy(v => new { v.b.Task, v.b.Condition, v.b.Purpose, v.b.Retest, v.b.Status, v.b.LiveDegraded, v.x.Item }))
            {
                var k = group.Key;
                var rows = group.Select(v => v.x).ToList();
                int valid = rows.Count(v => v.Value.HasValue), cannot = rows.Count(v => v.Status == "CannotJudge"),
                    na = rows.Count(v => v.Status == "NotApplicableNoAvatar"), missing = rows.Count(v => v.Status == "unanswered"),
                    bad = rows.Count(v => v.Status == "out_of_range"), duplicate = rows.Count(v => v.Status == "duplicate");
                table.Add(k.Task, k.Condition, k.Purpose, k.Retest, k.Status, k.LiveDegraded, k.Item, rows.Count, valid,
                    rows.Count(v => v.Value == 1), rows.Count(v => v.Value == 2), rows.Count(v => v.Value == 3), rows.Count(v => v.Value == 4),
                    rows.Count(v => v.Value == 5), cannot, na, missing, bad, duplicate, rows.Count - valid - cannot - na - missing - bad - duplicate);
            }
            table.Save(output, "rating_distribution.csv");
            audit.Save(output, "rating_audit.csv");
        }
    }
}
#endif
