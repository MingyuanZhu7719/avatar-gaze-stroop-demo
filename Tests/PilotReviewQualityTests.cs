#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AvatarStroop.Runtime;

namespace AvatarStroop.Tests
{
    public static partial class PilotReviewTests
    {
        static Dictionary<string, string> Pose(string clock = "clock-a", string seq = "4", string rtt = "0.25", string age = "0.31")
        {
            return Fields("task", "InkColour", "block_index", "0", "block_attempt", "1", "condition", "Live",
                "phase", "Formal", "source_phase", "Formal", "source_clock_id", clock, "source_sequence", "8", "pose_age_seconds", age,
                "echo_sequence", seq, "application_round_trip_seconds", rtt, "participant_eye_valid", "true", "operator_eye_valid", "true");
        }
        static Dictionary<string, string> Edge(string id, bool active, string when)
        {
            return Fields("record_kind", "live_eye_fallback", "condition", "Live", "phase", "Formal", "episode", id,
                "active", active.ToString(), active ? "start_seconds" : "end_seconds", when, "reason",
                active ? "participant_eye_unavailable" : "recovered");
        }
        static PilotFallbackReview Review(params Dictionary<string, string>[] rows)
        {
            var f = new PilotFallbackReview();
            f.Inspect(new PilotBlockAudit { Start = 0, End = 6 }, rows);
            return f;
        }
        static void QualityTests(TestSuite suite)
        {
            suite.Run("Pilot network nonadjacent echoes scoped to source clock connection and block", () =>
            {
                var a = new PilotGazeAnalysis();
                a.Accept("live_pose", 0, Pose());
                a.Accept("live_pose", .01, Pose(seq: "5", rtt: "0.3"));
                a.Accept("live_pose", .02, Pose());
                a.Accept("live_pose", .03, Pose("clock-b"));
                var f = Pose();
                f["connection_id"] = "reconnect";
                a.Accept("live_pose", .04, f);
                f["source_phase"] = "Countdown";
                a.Accept("live_pose", .05, f);
                f = Pose();
                f["block_index"] = "1";
                a.Accept("live_pose", .06, f);
                var l = a.GetBlock("InkColour", "0", "1", "Live").Live;
                Check.Equal(4, l.Echoes.Length);
                Check.Equal(1, l.SkippedPhase);
                Check.Equal(1, a.GetBlock("InkColour", "1", "1", "Live").Live.Echoes.Length);
                Check.Near(.25, l.Quantile(.5).Value);
                Check.Near(.2925, l.Quantile(.95).Value);
                Check.Near(.2985, l.Quantile(.99).Value);
            });
            suite.Run("Pilot first echo is preserved while conflicting clocks or undocumented RTTs are excluded", () =>
            {
                var l = new PilotLiveQuality();
                var f = Pose();
                f["echo_sent_seconds"] = "1";
                f["receipt_seconds"] = "1.25";
                l.Observe(1.26, f);
                f["receipt_seconds"] = "1.3";
                f["application_round_trip_seconds"] = ".3";
                l.Observe(1.32, f);
                Check.Near(.25, l.Echoes.Single());
                Check.Equal(1, l.FirstReplies[0].LaterReplies);
                f["echo_sent_seconds"] = "1.2";
                f["receipt_seconds"] = "1.5";
                l.Observe(1.54, f);
                l.Observe(1.6, Pose(seq: "5"));
                l.Observe(1.7, Pose(seq: "5", rtt: ".1"));
                l.Observe(1.8, Pose(seq: "6", rtt: "-1"));
                l.Observe(1.9, Pose(seq: "7", rtt: "NaN"));
                Check.Equal(0, l.Echoes.Length);
                Check.Equal(2, l.FirstReplies.Count(x => x.Conflict));
                Check.Equal(2, l.MissingEcho);
                Check.True(!l.Quantile(.95).HasValue);
            });
            suite.Run("Pilot pose thresholds distinguish observations source reuse runs and unmeasured fields", () =>
            {
                var l = new PilotLiveQuality();
                for (int i = 0; i < 4; i++)
                    l.Observe(i * .01, Pose());
                Check.Equal(4, l.Holds[1].Rows.Value);
                Check.Equal(1, l.Holds[1].Sources.Value);
                Check.Equal(1, l.Holds[1].SameSourceRuns.Value);
                Check.Equal(0, l.Holds[2].Rows.Value);
                var f = Pose();
                f["source_sequence"] = "9";
                l.Observe(.04, f);
                l.Observe(.25, f);
                Check.Equal(2, l.Holds[1].Sources.Value);
                Check.Equal(2, l.Holds[1].Runs.Value);
                Check.Equal(3, l.Holds[1].SameSourceRuns.Value);
                l.Observe(.26, Pose(age: ".300"));
                Check.Equal(6, l.Holds[1].Rows.Value);
                l.Observe(.27, Pose(age: ".5"));
                Check.Equal(0, l.Holds[2].Rows.Value);
                l.Observe(.28, Pose(age: ".501"));
                Check.Equal(1, l.Holds[2].Rows.Value);
                l.Observe(.29, Pose(age: ""));
                Check.True(!l.Holds[0].Rows.HasValue && !l.Holds[2].Sources.HasValue);
            });
            suite.Run("Network holds preserve local pose age and source provenance but never measured gaze or echo", () =>
            {
                var l = new PilotLiveQuality();
                var held = Pose(seq: "2", rtt: ".1");
                held["participant_eye_valid"] = held["operator_eye_valid"] = "true";
                held["network_hold"] = held["held_over_500ms"] = "true";
                held["pose_age_seconds"] = ".85";
                l.Observe(2, held);
                Check.Equal(1, l.NetworkHoldRows);
                Check.Equal(0, l.UnknownHoldRows);
                Check.Equal(1, l.Operator.Invalid);
                Check.Equal(1, l.Joint.Invalid);
                Check.Equal(1, l.Participant.Valid);
                Check.Equal(0, l.FirstReplies.Count);
                Check.Equal(1, l.Provenance.Count);
                Check.Equal(1, l.Holds[2].Rows.Value);
                held.Remove("network_hold");
                l.Observe(2.01, held);
                Check.Equal(1, l.UnknownHoldRows);
                Check.Equal(1, l.NetworkHoldRows);
            });
            suite.Run("Pilot Live measured false and missing signals have distinct denominators", () =>
            {
                var l = new PilotLiveQuality();
                var f = Pose();
                l.Observe(0, f);
                f.Remove("operator_eye_valid");
                l.Observe(.02, f);
                f["participant_eye_valid"] = "false";
                l.Observe(.03, f);
                Check.Equal(1, l.Joint.Valid);
                Check.Equal(1, l.Joint.Invalid);
                Check.Equal(1, l.Joint.Unknown);
                Check.Equal(2, l.Participant.Valid);
                Check.Equal(2, l.Operator.Unknown);
            });
            suite.Run("Pilot fallback reason switches do not create extra episodes", () =>
            {
                var p = Fields("record_kind", "eye_availability", "condition", "Live", "phase", "Formal", "available", "false", "reason",
                    "participant_eye_unavailable");
                var o = new Dictionary<string, string>(p);
                o["reason"] = "both_eyes_unavailable";
                var f = Review(p, Edge("1", true, "1"), o, Edge("1", false, "1.7"), Edge("2", true, "2"), Edge("2", false, "3"));
                Check.Equal(1, f.ReasonChanges);
                Check.Equal(2, f.Episodes.Count);
                Check.Near(1.7, f.Union.Value);
                Check.Near(.85, f.Median.Value);
                Check.Near(1, f.Maximum.Value);
            });
            suite.Run("Pilot fallback missing duplicated and overlapping boundaries never inflate time", () =>
            {
                var s = Edge("1", true, "1");
                var e = Edge("1", false, "2");
                foreach (var f in new[] { Review(s), Review(e), Review(s, s, e), Review(s, e, e), Review(s, Edge("1", false, ".5")) })
                {
                    Check.True(!f.Union.HasValue);
                    Check.Equal("boundary_errors", f.Status);
                }
                var overlap = Review(s, Edge("2", true, "1.5"), e, Edge("2", false, "2.5"));
                Check.Near(1.5, overlap.Union.Value);
                Check.Equal(1, overlap.Overlaps);
                Check.True(!overlap.Median.HasValue);
                Check.True(!Review().Union.HasValue);
            });
            suite.Run("Pilot native sequence gaps repeats reversals and calibration runs are separately audited", () =>
            {
                var q = new PilotEyeReview();
                foreach (int n in new[] { 1, 2, 2, 4, 5, 1 })
                    q.Add(Fields("native_frame", n.ToString(CultureInfo.InvariantCulture), "device_connected", "true"), n == 2 ||
                        n == 5 ? "Required" : "ReportedReady");
                Check.Equal(1L, q.Native.Repeats);
                Check.Equal(1L, q.Native.GapCount);
                Check.Equal(1L, q.Native.Resets);
                Check.Equal(2, q.RequiredRuns);
                Check.Equal(3, q.Required);
                Check.Equal(6, q.Connected.Valid);
                Check.Equal(6, q.NoUser.Unknown);
            });
            suite.Run("Pilot ordinal ratings do not turn missing structural NA invalid and repeated answers into zeros", () =>
            {
                var a = new PilotStudyAnalysis();
                var b = new PilotBlockAudit { Task = "InkColour", Index = "0", Attempt = "1", Condition = "Live", Terminal = "block_completed" };
                var f = Fields("task", "InkColour", "condition", "Live", "block_index", "0", "block_attempt", "1", "item", "watched", "value", "2");
                a.Ratings.Add(f);
                a.Ratings.Add(f);
                var bad = new Dictionary<string, string>(f);
                bad["item"] = "evaluated";
                bad["value"] = "6";
                a.Ratings.Add(bad);
                var cannot = new Dictionary<string, string>(f);
                cannot["item"] = "contingency";
                cannot["value"] = "";
                cannot["missing_reason"] = "CannotJudge";
                a.Ratings.Add(cannot);
                PilotRatingReview.Inspect(a, b);
                Check.Equal(6, b.Items.Count);
                Check.True(b.Items.All(x => !x.Value.HasValue));
                Check.Equal("duplicate", b.Items[0].Status);
                Check.Equal("out_of_range", b.Items[1].Status);
                Check.Equal("unanswered", b.Items[2].Status);
                Check.Equal("CannotJudge", b.Items[3].Status);
                cannot["condition"] = "NoAvatar";
                cannot["missing_reason"] = "NotApplicableNoAvatar";
                Check.Equal("NotApplicableNoAvatar", PilotRatingReview.Classify(cannot));
                cannot["value"] = "3";
                Check.Equal("contradictory", PilotRatingReview.Classify(cannot));
            });
        }
    }
}
#endif
