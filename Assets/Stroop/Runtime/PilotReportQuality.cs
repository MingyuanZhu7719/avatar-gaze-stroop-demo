#if !UNITY_5_3_OR_NEWER
using System;
using System.Linq;
using static AvatarStroop.Runtime.PilotStudyAnalysis;

namespace AvatarStroop.Runtime
{
    internal sealed partial class PilotReport
    {
        static string Heading(PilotBlockAudit b) =>
            TaskName(b.Task) + " / " + ConditionName(b.Condition) + " · " + Identity(b);

        void Capture(PilotStudyAnalysis a)
        {
            Add("<div class='panel'><h3>Native eye tracking and recording coverage</h3>",
                "<p class='sub'>Each capture ID has its own summary. Capture can include countdowns, questionnaires and breaks. The phase at write time cannot establish when the device sampled the eye.</p>");
            var native = a.Eye.Where(q => q.Kind == "eye_acquisition").ToList();
            if (native.Count == 0)
                Note("No native eye samples were recorded. Check eye_availability.csv for device status.", true);
            foreach (var q in native)
            {
                var r = q.Review;
                Add("<p class='hash'>", H(q.CaptureId), "</p><div class='stats'>");
                Stat("Native samples", N(q.Rows));
                Stat("First to last sample", N(q.Last - q.First, 3) + " s");
                Stat("Observed rate", N(q.ObservedHz, 2) + " Hz");
                Stat("Valid gaze directions", Share(q.Valid, q.Rows));
                Add("</div>");
                Begin("First frame", "Last frame", "Frame gaps", "Repeated IDs", "ID resets", "Disconnected", "No user", "Unknown validity");
                bool hasFrames = r.Native.Unknown == 0;
                Row(N(r.Native.First), N(r.Native.Last), hasFrames ? N(r.Native.GapCount) : "—",
                    hasFrames ? N(r.Native.Repeats) : "—", hasFrames ? N(r.Native.Resets) : "—",
                    r.Connected.Unknown == q.Rows ? "—" : N(r.Connected.Invalid),
                    r.NoUser.Unknown == q.Rows ? "—" : N(r.NoUser.Valid), N(q.Unknown));
                End();
                bool unverified = r.Tail.Contains("UNVERIFIED") || r.Tail.Contains("MISSING") ||
                    r.Tail.Contains("UNKNOWN") || r.Tail.Contains("AMBIGUOUS");
                if (unverified)
                    Note("The log cannot confirm that the device delivered every sample at the end of capture. Retain this limitation when reporting eye data.", true);
                if (r.NativeRecordsMatch == false)
                    Note("The sample count at capture stop differs from the number of recorded samples.", true);
                Add("<p class='hash'>tail_coverage · ", H(r.Tail), "</p>");
            }
            var callbacks = a.EventDetails.Where(e => Get(e, "record_kind") == "render_callback_summary");
            string status = PilotFrameReview.CallbackStatus(a);
            if (status == "not_recorded")
                Add("<p class='sub'>This log has no render callback counts. It cannot identify the source of repeated rows.</p>");
            else if (status != "matched")
                Note("Review the render callback counts in render_callbacks.csv. Status code " + status + ".", true);
            foreach (var f in callbacks)
            {
                Add("<h4>Render callback audit</h4>");
                Begin("Authorised", "Written", "Duplicates skipped", "Unmatched", "Write failures", "Left / right / mono", "Max per frame");
                Row(Get(f, "authorized_callbacks"), Get(f, "accepted_rows"), Get(f, "duplicate_skipped"),
                    Get(f, "unmatched_render"), Get(f, "enqueue_failed"),
                    Get(f, "left_callbacks") + " / " + Get(f, "right_callbacks") + " / " + Get(f, "mono_callbacks"),
                    Get(f, "max_callbacks_per_frame"));
                End();
            }
            Add("<p class='sub'>Of ", N(a.Frames.Groups.Sum(g => g.Raw)), " raw gaze_aoi rows, ",
                N(a.Frames.Groups.Where(g => g.Phase != "Formal").Sum(g => g.Raw)),
                " fall outside formal blocks. The frame audit lists them separately and excludes them from counts of invalid formal frames.</p></div>");
        }

        void Live(PilotBlockAudit b)
        {
            var n = b.Gaze.Live;
            var f = b.Fallback;
            Add("<div class='panel'><div class='head'><h3>Eye tracking on both devices</h3><span class='sub'>", H(Heading(b)), "</span></div>",
                "<div class='split'><div><h4>Valid gaze directions in Live poses</h4>");
            if (n.Rows == 0)
                Add("<p>No formal Live poses were recorded.</p>");
            else
            {
                Bar("Participant", n.Participant.Valid, n.Rows);
                Bar("Operator", n.Operator.Valid, n.Rows, "blue");
                Bar("Both at once", n.Joint.Valid, n.Rows);
                Add("<p class='sub'>Percentages use all formal live_pose rows. Unknown validity affected ",
                    N(n.Participant.Unknown), " participant rows, ", N(n.Operator.Unknown), " operator rows and ",
                    N(n.Joint.Unknown), " joint observations.</p>");
            }
            Add("</div><div><h4>Head-direction fallback</h4>");
            if (f.Union.HasValue)
            {
                double? length = b.End - b.Start;
                Add("<p><b>", CountLabel(f.Episodes.Count, "episode", "episodes"), "</b> covering ",
                    N(f.Union, 3), " s (", P(length > 0 ? f.Union / length : null), " of the block). ",
                    "Median duration ", Ms(f.Median), " ms · Longest ", Ms(f.Maximum), " ms.</p>");
                Add("<p>Initial cause · Participant gaze ", f.Count("participant_eye_unavailable"),
                    " · Operator gaze ", f.Count("operator_eye_unavailable"), " · Both ", f.Count("both_eyes_unavailable"),
                    " · Network gap ", f.Count("operator_network_gap"), ".</p>");
                Add("<p class='sub'>The log contains ", N(b.AvailabilityLosses.Count), " loss notifications, including ",
                    N(f.ReasonChanges), " changes of cause within existing episodes. Each interval counts once.</p>");
            }
            else
                Add("<p>The available start and end markers do not support a total duration estimate.</p>");
            if (f.Status != "matched")
                Note("Review the episode boundaries. Status code " + f.Status + ".", true);
            Add("</div></div><div class='links'><a href='fallback_episodes.csv'>Episode boundaries and causes</a>",
                "<a href='live_timeline.csv'>Trial and network timeline</a>",
                "<a href='eye_quality.csv'>Eye tracking by phase</a></div></div>");
            Network(b);
        }

        void EyeStatus(PilotStudyAnalysis a, PilotBlockAudit b)
        {
            var rows = a.Eye.Where(q => q.Kind == "eye_observation" && q.Phase == "Formal" && q.Task == b.Task &&
                q.Block == b.Index && q.Attempt == b.Attempt && q.Condition == b.Condition).ToList();
            if (rows.Count == 0)
                Note("No formal eye_observation rows were recorded for this block. Check capture status.", true);
            foreach (var q in rows)
            {
                Add("<p class='sub'>The participant had ", N(q.Valid), " valid gaze directions across ",
                    N(q.Rows), " formal eye_observation rows. Calibration status was ready on ", N(q.Review.Ready),
                    " rows and required on ", N(q.Review.Required), " rows across ",
                    CountLabel(q.Review.RequiredRuns, "run", "runs"), ". Other states account for ",
                    N(q.Rows - q.Review.Ready - q.Review.Required), " rows. These status flags cannot establish spatial accuracy.</p>");
            }
        }

        void Network(PilotBlockAudit b)
        {
            var n = b.Gaze.Live;
            if (n.Rows == 0)
                return;
            Add("<div class='panel'><div class='head'><h3>Network timing and pose age</h3><span class='sub'>", H(Heading(b)),
                "</span></div><p class='sub'>Application round-trip time (RTT) includes transmission in both directions and scheduling. ",
                "Each connection contributes the first valid reply per echo ID. Conflicts are audited separately.</p><div class='stats'>");
            Stat("Median RTT", Ms(n.Quantile(.5), 1) + " ms");
            Stat("95th percentile", Ms(n.Quantile(.95), 1) + " ms");
            Stat("99th percentile", Ms(n.Quantile(.99), 1) + " ms");
            Stat("Maximum RTT", Ms(n.Quantile(1), 1) + " ms");
            var server = n.ServerMs.OrderBy(v => v).ToArray();
            Add("</div><p>Distinct valid echoes ", N(n.Echoes.Length), " · Outside the formal phase ", N(n.SkippedEchoes.Count),
                " · Conflicting IDs ", N(n.FirstReplies.Count(x => x.Conflict)), ".</p><p>Median Photon RTT was ",
                Ms(PilotStats.Quantile(server, .5) / 1000, 1), " ms. Neither RTT measures one-way display latency.</p>");
            if (n.MissingClock > 0 || n.MissingEcho > 0)
                Note("Missing source clock on " + N(n.MissingClock) + " rows. No usable echo on " +
                    N(n.MissingEcho) + " rows. Check live_quality.csv.", true);
            if (n.NetworkHoldRows > 0)
                Note(CountLabel(n.NetworkHoldRows, "Live row used", "Live rows used") +
                    " the last received head pose during a network gap. These rows supply no measured operator gaze or new echo.", true);
            Begin("Local pose age", "Rows above threshold", "Distinct sources", "Continuous runs", "Same-source runs", "Unknown rows");
            foreach (var h in n.Holds)
                Row("> " + h.Threshold + " ms", N(h.Rows), N(h.Sources), N(h.Runs), N(h.SameSourceRuns), N(h.Unknown));
            End();
            if (n.PoseAge.Count > 0)
            {
                var peak = n.Holds[1].Segments.OrderByDescending(x => x.Peak).FirstOrDefault();
                string when = peak == null || !b.Start.HasValue ? "" :
                    " The run with the highest age above 300 ms began " + N(peak.First - b.Start, 3) +
                    " s into the block (source sequence " + peak.Sequence + ").";
                Note("Peak local pose age was " + Ms(n.PoseAge.Max(), 3) + " ms." + when +
                    " Pose age measures time since the local receipt of an update.", n.Holds[2].Rows > 0);
            }
            Add("<div class='links'><a href='live_echoes.csv'>Application echoes</a>",
                "<a href='pose_holds.csv'>Pose age thresholds</a></div></div>");
        }

        static string ResponseRate(int replies, int eligible) => eligible > 0 ? Share(replies, eligible) : "Not estimable";

        void Gaze(PilotBlockAudit audit)
        {
            var b = audit.Gaze;
            var s = b.Metrics;
            var r = b.Render;
            bool avatar = audit.Condition != "NoAvatar";
            Add("<div class='panel'><div class='head'><h3>Areas of interest and gaze responses</h3><span class='sub'>",
                H(Heading(audit)), "</span></div>");
            if (r == null)
            {
                Note("No single analysis view could be identified. Check the camera, view and phase in frame_qc.csv.", true);
                Add("</div>");
                return;
            }
            var q = r.Aoi;
            Add("<div class='stats'>");
            Stat("Raw formal rows", N(r.Raw));
            Stat("Distinct frames", r.Legacy ? "Unknown" : N(r.Known));
            Stat("Duplicate rows", r.Legacy ? "Unknown" : N(r.Redundant));
            Stat("Conflicting frames", r.Legacy ? "Unknown" : N(r.Conflicts));
            Add("</div>");
            if(r.RecordedHz.HasValue)
                Add("<p>Recorded render frames per second <b>",N(r.RecordedHz,1),"</b>. This rate describes the recorded view, independent of the eye tracker's native sample rate.</p>");
            if(avatar&&r.HeightPairs>0)
                Add("<p>Mean virtual height across ",N(r.HeightPairs)," paired views · Participant headset ",
                    N(r.MeanHeadY,3)," m · Avatar eyes ",N(r.MeanEyeY,3)," m · Avatar minus headset <b>",
                    N(r.MeanHeightDelta*100,1)," cm</b>. Review eye level and headset fit before reusing a trajectory.</p>");
            if (r.Legacy)
                Note("This older recording has no frame IDs. Counts below refer to rows. The number of distinct frames is unknown.", true);
            else if (r.Missing + r.Invalid > 0 || r.Conflicts > 0)
                Note("Missing or invalid frame IDs affect " + N(r.Missing + r.Invalid) +
                    " rows. Unidentified rows and conflicting frames leave gaps in the timeline.", true);
            else
                Add("<p class='sub'>The first consistent observation represents each frame. Durations include only adjacent valid observations up to 100 ms apart.</p>");
            Add("<div class='split'><div><h4>Surface hits by area</h4>");
            Bar("Task board", q.TaskHits, q.Eligible);
            if (avatar)
            {
                Bar("Avatar eyes", q.EyeHits, q.Eligible, "blue");
                Bar("Rest of face", q.FaceHits, q.Eligible, "blue");
            }
            Bar("Other", q.Other, q.Eligible, "gold");
            Add("<p class='sub'>Classified observations ", N(q.Eligible), " / ", N(q.Observations), " · Unavailable ",
                N(q.Unavailable), ". Percentages use classified observations only. Surface hits cannot establish fixations or eye contact.</p>",
                "</div><div><h4>Gaze direction at render time</h4>");
            if (b.Unordered)
                Note("Frame IDs or timestamps went backwards. Durations and response estimates are unavailable.", true);
            else if (!avatar)
                Add("<p>Facial regions, joint gaze direction and response windows do not apply to the no-avatar condition.</p>");
            else
            {
                Add("<p>Both gaze directions were valid for <b>", N(s.Joint, 3), " s</b>. The avatar used head direction for ",
                    N(s.Fallback, 3), " s. This interval can overlap with the fallback episodes above. Count the overlap only once.</p>");
                if (audit.Condition == "SustainedGaze")
                    Add("<p>Sustained gaze uses a synthetic direction. It cannot establish a human response.</p>");
                Add("<p>Candidate gaze shifts <b>", s.Looks, "</b> · Observed response rate <b>", ResponseRate(s.Replies, s.Eligible),
                    "</b> · Control shifted by +5 s <b>", ResponseRate(s.ShiftReplies, s.ShiftEligible), "</b>.</p>",
                    "<p class='sub'>A response enters the 8° cone 0.3–2 s after the shift and lasts at least 0.1 s. The full 2.1 s window must be observable.</p>");
            }
            Add("</div></div>");
            if (avatar && !b.Unordered)
                ResponseWindows(b);
            Add("<div class='links'><a href='frame_qc.csv'>Frame audit</a><a href='gaze_responses.csv'>Response windows</a>",
                "<a href='gaze_distribution.csv'>Gaze and durations</a></div></div>");
        }

        void ResponseWindows(PilotGazeAnalysis.Block b)
        {
            var s = b.Metrics;
            Begin("Window", "Candidates", "Already facing", "Missing signal", "Censored", "Out of block", "Eligible", "Responses", "Response rate");
            foreach (double shift in new[] { 0d, 5d })
            {
                var w = b.Windows.Where(x => x.Shift == shift).ToList();
                int count = shift == 0 ? s.Eligible : s.ShiftEligible;
                int hits = shift == 0 ? s.Replies : s.ShiftReplies;
                Row(shift == 0 ? "Observed" : "Shifted +5 s", w.Count, w.Count(x => x.Status == "already_toward"),
                    w.Count(x => x.Status == "missing_window"), w.Count(x => x.Status == "censored"),
                    w.Count(x => x.Status == "out_of_block"), count, hits, ResponseRate(hits, count));
            }
            End();
            if (s.Eligible == 0)
                Add("<p class='sub'>No observed window qualified. A window is excluded if the avatar was already facing the participant, the signal was missing, the start was outside the block or the recording ended early. These exclusions do not count as failures to respond.</p>");
            if (b.Windows.Count == 0)
                return;
            Add("<details><summary>Inspect individual windows</summary>");
            Begin("Start in block (s)", "Shift (s)", "Classification", "Reason", "Invalid avatar frames", "Max gap (ms)", "Response latency (ms)");
            foreach (var w in b.Windows)
                Row(N(w.Target - b.Start, 3), w.Shift, w.Status, w.Reason, w.Frames == 0 ? "—" : N(w.Invalid),
                    w.Frames == 0 ? "—" : Ms(w.MaxGap), Ms(w.Latency));
            End();
            Add("</details>");
        }
    }
}
#endif
