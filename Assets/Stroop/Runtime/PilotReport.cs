#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using static AvatarStroop.Runtime.PilotStudyAnalysis;

namespace AvatarStroop.Runtime
{
    // All values from a recording are text, never markup, classes or link targets.
    internal sealed partial class PilotReport : StudyReportPage
    {
        internal const string Version = "3.6.2";
        static string Diff(double? s) => !s.HasValue ? "—" : (s > 0 ? "+" : "") + Ms(s);
        static string TaskName(string task)
        {
            switch (task)
            {
                case "InkColour":
                    return "Ink colour";
                case "WordMeaning":
                    return "Word meaning";
                case "SameDirection":
                    return "Same direction";
                case "OppositeDirection":
                    return "Opposite direction";
                case "VisualSearch":
                    return "Visual search";
                default:
                    return task;
            }
        }
        static string ConditionName(string condition)
        {
            switch (condition)
            {
                case "NoAvatar":
                    return "No avatar";
                case "SustainedGaze":
                    return "Sustained gaze";
                default:
                    return condition;
            }
        }
        static string LevelName(string level)
        {
            switch (level)
            {
                case "Congruent":
                    return "Congruent";
                case "Incongruent":
                    return "Incongruent";
                case "SetSize12":
                    return "12 backpacks";
                case "SetSize24":
                    return "24 backpacks";
                case "NotApplicable":
                    return "All trials";
                default:
                    return "Unknown";
            }
        }
        static string Degradation(PilotBlockAudit b)
        {
            if (b.Condition != "Live")
                return "N/A";
            if (b.LiveDegraded == "false")
                return b.FallbackSeconds > 0 ? "Brief fallback, " + N(b.FallbackSeconds, 2) + " s total" : "No sustained loss";
            return b.LiveDegraded == "true" ? "Degraded" : "Unknown";
        }
        static string Interruption(string reason)
        {
            switch(reason)
            {
                case PilotParticipantTracking.Controller: return "Participant controller unavailable.";
                case PilotParticipantTracking.Head: return "Participant headset tracking unavailable.";
                case PilotParticipantTracking.Focus: return "Participant headset lost application focus.";
                case "headset_or_focus_unavailable":
                    return "Older combined signal. Check participant headset tracking, application focus and controller availability. The exact cause was not logged.";
                case "operator_pose_invalid": return "The participant received no usable Operator pose for the active block.";
                case "room_unavailable": return "The connection to the room was lost.";
                default: return "See the interruption reason in block_audit.csv.";
            }
        }

        static string State(PilotBlockAudit b)
        {
            if (b.Completed)
                return "Completed";
            if (b.Terminal == "block_interrupted")
                return "Interrupted";
            if (b.Formal || b.Countdown)
                return "Incomplete";
            return b.Queued ? "Queued" : "Not started";
        }
        static string Eligibility(PilotBlockAudit b)
        {
            if (b.Primary)
                return "Eligible";
            if (b.Purpose == "independent_library")
                return "Source library";
            if (b.Retest)
                return "Retest";
            return "Excluded";
        }
        static string Identity(PilotBlockAudit b) => b.Index == "" ? "Planned block " + b.OriginalIndex :
            "Block " + b.Index + " · Attempt " + b.Attempt;
        void Bar(string label, double? n, double total, string style = "")
        {
            double? value = n.HasValue ? PilotStats.Ratio(n.Value, total) : null;
            Add("<div class='bar'><div><span>", H(label), "</span><span>", N(n), " / ", N(total), " <b>", P(value),
                "</b></span></div><i class='", style, "'><span style='width:",
                Math.Max(0, Math.Min(100, 100 * (value ?? 0))).ToString("F3", Inv), "%'></span></i></div>");
        }

        internal static void Write(IList<PilotStudyAnalysisFiles.Source> sources, List<PilotClipReview> materials,
            string directory, bool repeated, CancellationToken token)
        {
            var report = new PilotReport();
            report.Start(sources, materials, repeated);
            for (int i = 0; i < sources.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                report.Session(sources[i], i + 1, token);
            }
            report.Materials(materials);
            report.Files();
            report.Save(directory);
        }

        void Start(IList<PilotStudyAnalysisFiles.Source> sources, IList<PilotClipReview> clips, bool repeated)
        {
            var sessions = sources.Select(x => x.Analysis).ToList();
            var blocks = sessions.SelectMany(a => a.Audit).ToList();
            bool library = sessions.All(a => Get(a.Configuration, "purpose") == "independent_library");
            bool complete = sessions.All(a => a.EndReason == "Completed") && blocks.Any() && blocks.All(b => b.Completed);
            var formal = sessions.SelectMany(a => a.Trials).Where(t => t.Block != null).ToList();
            int scored = formal.Count(x => x.DescriptiveAccuracyIncluded), correct = formal.Count(x => x.DescriptiveAccuracyIncluded && x.Correct == true);
            Add("<header><div class='brand'><i></i>Vive-Study <small>Offline report · ", Version, "</small></div>",
                "<nav><a href='#sessions'>Sessions</a><a href='#clips'>Yoked clips</a><a href='#files'>Data and methods</a></nav></header>",
                "<main><div class='hero'><div class='eyebrow'>", library ? "Source library" : "Contingency pilot", " / ",
                CountLabel(sessions.Count, "session", "sessions"), "</div><h1>",
                library ? (complete ? "Source recording complete" : "Source recording needs review") :
                    (complete ? "Study session report" : "Study session report · Review incomplete data"), "</h1>");
            if (sessions.Count == 1 && blocks.Count == 1)
            {
                var b = blocks[0];
                Add("<p>", H(sessions[0].ParticipantId), " / ", H(TaskName(b.Task)), " / ", H(ConditionName(b.Condition)),
                    " / ", N(b.End - b.Start), " s / ", State(b), b.Condition == "Live" ? " · " + Degradation(b) : "", "</p>");
            }
            else
                Add("<p>Results are grouped by session, task, condition and attempt. Original blocks and retests appear separately.</p>");
            Add("<div class='stats'>");
            Stat("Blocks completed", N(blocks.Count(b => b.Completed)) + " / " + N(blocks.Count));
            Stat("Correct / scored trials", N(correct) + " / " + N(scored));
            Stat("Trials censored at cutoff", N(formal.Count(x => x.Get("outcome") == "Censored")));
            if (library)
                Stat("Analysis scope", "Descriptive only");
            else
                Stat("Eligible original blocks", N(blocks.Count(b => b.Primary)));
            Add("</div></div>");
            var lives = blocks.Where(b => b.Formal && b.Condition == "Live").ToList();
            var native = sessions.SelectMany(s => s.Eye).Where(q => q.Kind == "eye_acquisition").ToList();
            var messages = new List<string>();
            if (sessions.Select(s => new { scene = Get(s.Configuration, "presentation_version"),
                    frame = Get(s.Configuration, "tracking_frame"), policy = Get(s.Configuration, "operator_prompt_policy") }).Distinct().Count() > 1)
                messages.Add("The presentation or observer visibility settings differ across sessions. Check each source before pooling results.");
            if (library)
                messages.Add("Source recordings supply Yoked clips and are excluded from paired Live–Yoked comparisons.");
            if (lives.Count == 1)
            {
                var b = lives[0];
                var f = b.Fallback;
                if (f.Union > 0)
                    messages.Add("Head direction replaced eye tracking for " + N(f.Union, 2) + " s across " +
                    CountLabel(f.Episodes.Count, "episode", "episodes") + ".");
                if (b.Gaze.Unordered || b.Gaze.Render == null)
                    messages.Add("The render timeline cannot support a count of response opportunities.");
                else if (b.Gaze.Metrics.Eligible == 0)
                    messages.Add("The gaze response rate is not estimable because no windows qualified.");
            }
            if (native.Any(q => q.Review.Tail.Contains("UNVERIFIED")))
                messages.Add("Coverage at the end of native eye capture is unverified.");
            if (lives.Any(b => b.LiveDegraded == "true"))
                messages.Add("Degraded Live blocks contribute to descriptive results only.");
            if (sessions.Any(s => s.Frames.Groups.Any(g => g.Conflicts > 0 || g.TimeReversals > 0 || g.Regressions > 0)))
                messages.Add("Check the frame audit for conflicting observations or reversals in time or frame order.");
            if (repeated)
                messages.Add("A participant repeated a task across sessions. Keep session IDs separate when pairing blocks.");
            if (messages.Count > 0)
                Note(String.Join(" ", messages), true);
            if (library)
                Note(clips.Any(c => c.Association == "live_source_match" && c.Admission == true) ?
                "Verify the source eye level, scene and recording quality before replaying the same task with a different participant. File checks alone cannot establish a usable Yoked condition." :
                "Check the matching .yoked.csv trajectory before scheduling a Yoked block for the same task.");
            var originals = blocks.Where(b => !b.Retest && b.Purpose == "within_participant_pilot").ToList();
            if (originals.Count > 0)
            {
                Add("<div class='panel'><h2>Original blocks by condition</h2><p class='sub'>Counts span all sessions and tasks. Interruptions include failed countdowns. Each session lists retests separately.</p>");
                Begin("Condition", "Planned", "Started", "Interrupted", "Completed", "Completed with degradation", "Eligible");
                foreach (var g in originals.GroupBy(b => b.Condition))
                {
                    var done = g.Where(b => b.Completed).ToList();
                    Row(ConditionName(g.Key), g.All(b => b.Planned) ? N(g.Count()) : "—", g.Count(b => b.Formal),
                        g.Count(b => b.Terminal == "block_interrupted"),
                        done.Count, g.Key == "Live" && done.All(b => b.LiveDegraded == "true" || b.LiveDegraded == "false") ?
                            N(done.Count(b => b.LiveDegraded == "true")) : "—", g.Count(b => b.Primary));
                }
                End();
                Add("</div>");
            }
            Add("<div id='sessions'></div>");
        }

        void Session(PilotStudyAnalysisFiles.Source source, int index, CancellationToken token)
        {
            var a = source.Analysis;
            bool donor = Get(a.Configuration, "purpose") == "independent_library";
            Add("<section class='session'><div class='head'><div><div class='eyebrow'>Session ", index.ToString("D2", Inv),
                " / ", donor ? "Source library" : "Participant study", "</div><h2>Participant ", H(a.ParticipantId),
                "</h2></div><div class='pills'>");
            Pill("File closed");
            Pill(a.EndReason == "Completed" ? "Session complete" : "End reason · " + (a.EndReason ?? "Unknown"),
                a.EndReason == "Completed" ? "" : "warn");
            Add("</div></div><p class='sub'>Session ID <code>", H(a.SessionId), "</code> · ", N(a.RecordCount), " source records · ",
                CountLabel(a.Trials.Count(t => t.Get("learning_stage") == "tutorial"), "tutorial trial", "tutorial trials"),
                " · Practice exam ", a.Trials.Count(t => t.Get("learning_stage") == "practice_exam" && t.Correct == true), " / ",
                a.Trials.Count(t => t.Get("learning_stage") == "practice_exam"), " correct. Training is excluded from formal performance.</p>");
            string scene = Get(a.Configuration, "presentation_version");
            string frame = Get(a.Configuration, "tracking_frame");
            string policy = Get(a.Configuration, "operator_prompt_policy");
            if (scene.Length > 0 || policy.Length > 0)
                Add("<p class='sub'>Presentation <code>", H(scene.Length == 0 ? "unreported" : scene),
                    "</code>", frame.Length == 0 ? "" : " · Tracking frame <code>" + H(frame) + "</code>",
                    " · Observer view · ", policy == "formal_live_only" ?
                    "Current stimulus during formal Live trials only" : H(policy.Length == 0 ? "unreported" : policy), ".</p>");
            foreach (var b in a.Audit.Where(x => x.Terminal == "block_interrupted"))
                Note(TaskName(b.Task) + " / " + Identity(b) + " interrupted. " + Interruption(b.Reason), true);
            if (a.Audit.Count > 1)
            {
                Add("<div class='panel'><h3>Tasks and conditions</h3>");
                Begin("Task", "Condition", "Block / attempt", "Status", "Live eye tracking", "Primary analysis");
                foreach (var b in a.Audit)
                    Row(TaskName(b.Task), ConditionName(b.Condition), Identity(b), State(b), Degradation(b), Eligibility(b));
                End();
                if (!donor)
                {
                    Add("<h4>Live minus Yoked</h4><p class='sub'>Each difference compares median reaction times (RTs) for correct responses on the same task in this session. A difference requires two eligible original blocks.</p>");
                    Begin("Task", "Live (ms)", "Yoked (ms)", "Difference (ms)");
                    foreach (var task in a.Audit.Where(b => !b.Retest && b.Purpose == "within_participant_pilot").GroupBy(b => b.Task))
                    {
                        double? l = PilotStudyAnalysisFiles.ConditionMedian(a, task, "Live");
                        double? y = PilotStudyAnalysisFiles.ConditionMedian(a, task, "Yoked");
                        Row(TaskName(task.Key), Ms(l), Ms(y), Diff(l - y));
                    }
                    End();
                }
                Add("</div>");
            }
            foreach (var b in a.Audit.Where(b => b.Formal || b.Countdown || b.Terminal != ""))
            {
                token.ThrowIfCancellationRequested();
                Add("<article class='panel'><div class='head'><h2>", H(TaskName(b.Task)), " · ", H(ConditionName(b.Condition)),
                    "</h2><div class='pills'>");
                Pill(State(b), b.Completed ? "" : "warn");
                if (b.Condition == "Live")
                    Pill(Degradation(b), b.LiveDegraded == "false" ? "" : "warn");
                Pill(Eligibility(b), "dim");
                Add("</div></div><p class='sub'>", H(Identity(b)), " · ", N(b.End - b.Start, 2), " s",
                    b.Reason == "" ? "" : " · " + H(b.Reason), "</p>");
                if (!b.Primary && b.Purpose != "independent_library")
                    Note("Excluded from primary analysis · " + PilotStudyAnalysisFiles.Exclusions(b), true);
                Behaviour(a, b);
                if (b.Formal)
                    EyeStatus(a, b);
                if (b.Condition == "Yoked")
                    Note("Playback status · " + b.Replay.Status + " · " + N(b.Replay.Rows) + " observations. Compare replay_quality.csv with the headset display.",
                        b.Replay.Status != "observed_to_end");
                Add("</article>");
                if (b.Formal)
                {
                    if (b.Condition == "Live")
                        Live(b);
                    Gaze(b);
                }
                if (b.Items.Count > 0)
                    Ratings(b);
            }
            Capture(a);
            Add("<details class='panel'><summary>Source file and checksum</summary><p>", H(Path.GetFileName(source.Path)),
                "</p><p class='hash'>SHA-256 ", H(source.Hash),
                "</p><p class='sub'>The checksum covers the original file bytes. A valid footer confirms file structure only.</p></details></section>");
        }

        void Materials(List<PilotClipReview> clips)
        {
            Add("<section class='panel' id='clips'><h2>Yoked replay clips</h2>");
            if (clips.Count == 0)
                Add("<p>No trajectory supplied. Select the main log and its optional .yoked.csv file together to check the clip.</p>");
            foreach (var c in clips)
            {
                bool matched = c.Association == "live_source_match", assigned = c.Association == "recipient_assignment_match";
                Add("<h4>", H(c.File), "</h4><div class='pills'>");
                Pill(c.Meta != null ? "Valid footer" : "File check failed", c.Meta != null ? "" : "warn");
                Pill(matched ? "Source samples matched" : assigned ? "Recipient assignment matched" : "Review source", matched ||
                    assigned ? "" : "warn");
                Pill(c.Admission == true ? "File checks passed" : "Eligibility unconfirmed", c.Admission == true ? "" : "warn");
                Add("</div>");
                if (c.Meta != null)
                {
                    Begin("Task", "Duration (s)", "Samples", "First (s)", "Last (s)", "Largest gap (ms)", "Source mismatches");
                    Row(TaskName(c.Meta.TaskId), N(c.Meta.DurationSeconds), N(c.Count), N(c.First, 4), N(c.Last, 4), Ms(c.MaxGap, 3), N(c.Mismatches));
                    End();
                    Add("<p class='hash'>SHA-256 ", H(c.Hash), "</p>");
                }
                Add("<p class='sub'>", H(c.Status), " · ", H(c.Association), " ", H(c.Error), "</p>");
            }
            Add("<p class='sub'>Checks cover sample order, endpoints, source matching and playback eligibility. Verify playback separately on the recipient device. Never assign a clip to its source participant.</p></section>");
        }

        void Files()
        {
            Add("<section class='panel files' id='files'><h2>Data and methods</h2><p>Times are in seconds unless labelled otherwise. Charts use milliseconds for reaction time and latency. A blank or dash means the value is unknown, cannot be estimated or does not apply.</p>");
            Links("Behaviour and ratings", "trials", "blocks", "block_audit", "difficulty_contrasts", "contrasts", "ratings",
                "rating_audit", "rating_distribution");
            Links("Eye tracking and gaze", "eye_quality", "eye_availability", "frame_qc", "frame_anomalies", "render_callbacks",
                "aoi_descriptive", "gaze_distribution", "gaze_responses");
            Links("Live and replay", "live_quality", "fallback_episodes", "pose_holds", "live_echoes", "live_timeline", "clip_quality",
                "replay_quality", "replay_events");
            Links("Source records", "sources", "configuration", "event_counts", "event_details");
            Add("<p><a href='methods.txt'>Analysis methods</a> <a href='fields.txt'>Field definitions and units</a></p></section>",
                "<footer><span>Vive-Study · ", Version,
                " Local analysis. Keep this research data private.</span><a href='#top'>Back to top ↑</a></footer></main></body></html>");
        }
    }
}
#endif
