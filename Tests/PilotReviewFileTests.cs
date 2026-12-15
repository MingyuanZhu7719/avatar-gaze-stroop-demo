#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using static AvatarStroop.Tests.PilotRecordingAnalysisTests;

namespace AvatarStroop.Tests
{
    public static partial class PilotReviewTests
    {
        static void InFolder(Action<string> action)
        {
            string root = Temp();
            try
            {
                string nested = Path.Combine(root, "合成资料 含空格");
                Directory.CreateDirectory(nested);
                action(nested);
            }
            finally { Directory.Delete(root, true); }
        }
        static string Example(string dir, string purpose = "within_participant_pilot")
        {
            using (var r = new PilotSessionRecorder(dir, "P001", "unit-session"))
            {
                r.RecordObservation(0, "session_created", Fields("purpose", purpose, "note", "=SUM(1,2)"));
                foreach (string stage in new[] { "tutorial", "practice_exam" })
                {
                    var t = TrialFields(stage, purpose: purpose);
                    t["learning_stage"] = stage;
                    Trial(r, t);
                }
                var trial = TrialFields("normal", purpose: purpose);
                Trial(r, trial);
                var wrong = TrialFields("wrong", purpose: purpose);
                wrong["response"] = "Red";
                wrong["correct"] = "false";
                Trial(r, wrong);
                var tail = TrialFields("tail", purpose: purpose);
                tail["rt_seconds"] = "5.25";
                tail["response_seconds"] = "6.25";
                Trial(r, tail);
                var zero = TrialFields("zero", purpose: purpose);
                zero["rt_seconds"] = "0";
                zero["response_seconds"] = "1";
                Trial(r, zero);
                var negative = TrialFields("negative", purpose: purpose);
                negative["rt_seconds"] = "-0.1";
                negative["response_seconds"] = "0.9";
                Trial(r, negative);
                foreach (string end in new[] { "Censored", "Interrupted", "Pending" })
                    Trial(r, TrialFields(end, outcome: end, purpose: purpose));
                var missing = TrialFields("missing", purpose: purpose);
                missing["response"] = "";
                Trial(r, missing);
                r.RecordObservation(1, "gaze_aoi", Aoi("13"));
                r.RecordObservation(1.01, "gaze_aoi", Aoi("13"));
                r.RecordObservation(1.02, "gaze_aoi", Aoi("14", "other"));
                r.RecordObservation(1.03, "gaze_aoi", Aoi("14", "eyes"));
                r.RecordObservation(1.04, "gaze_aoi", Aoi("15", "task", "phase", "Rest"));
                r.RecordObservation(7, "block_completed", trial);
                var search = TrialFields("search", "VisualSearch", "TimedOut", purpose);
                search["block_index"] = search["original_block_index"] = "1";
                Trial(r, search);
                r.RecordObservation(8, "block_completed", search);
                r.RecordObservation(9, "session_end", Fields("reason", "<script>alert('test')</script>"));
                Check.True(r.Complete("Completed"));
                return r.FilePath;
            }
        }
        static string Report(string dir, params string[] paths) => StudyAnalysisFiles.Run(paths, dir, null, CancellationToken.None);
        static void FileTests(TestSuite suite)
        {
            suite.Run("Pilot callback summary reconciles all phases and rejects counter and identity errors", () => InFolder(dir =>
            {
                var gate = new PilotRenderGate();
                var first = Aoi("91", "task", "analysis_view", PilotRenderGate.View, "render_camera_id", "participant_1");
                var last = Aoi("92", "task", "analysis_view", PilotRenderGate.View, "render_camera_id", "participant_1", "phase", "Rest");
                Check.True(gate.Begin(91, true, "Left"));
                gate.Commit(91, true);
                Check.True(!gate.Begin(91, true, "Right"));
                Check.True(gate.Begin(92, true, "Mono"));
                gate.Commit(92, true);
                var counters = gate.Summary();
                string path;
                using (var r = new PilotSessionRecorder(dir, "P022", "counter-test"))
                {
                    path = r.FilePath;
                    Check.True(r.RecordObservation(1, "gaze_aoi", first));
                    Check.True(r.RecordObservation(1.1, "gaze_aoi", last));
                    Check.True(r.RecordObservation(2, "render_callback_summary", counters));
                    Check.True(r.Complete("Completed"));
                }
                var row = Table(Report(dir, path), "render_callbacks").Single();
                Check.Equal("matched", row["status"]);
                Check.Equal("2", row["raw_aoi_rows"]);
                Check.Equal("1", row["duplicate_skipped"]);
                var a = Frames(first);
                Check.Equal("not_recorded", PilotFrameReview.CallbackStatus(a));
                counters["record_kind"] = "render_callback_summary";
                a.EventDetails.Add(counters);
                Check.Equal("row_count_mismatch", PilotFrameReview.CallbackStatus(a));
                counters["left_callbacks"] = "3";
                Check.Equal("invalid_counters", PilotFrameReview.CallbackStatus(a));
                a.EventDetails.Add(counters);
                Check.Equal("multiple_summaries", PilotFrameReview.CallbackStatus(a));
            }));
            suite.Run("Pilot unmeasured timing, missing identities and unsupported avatar measures export as blanks", () => InFolder(dir =>
            {
                var a = Frames(Aoi("3"), Aoi("2"), Aoi("", "task", "condition", "NoAvatar"), Aoi("", "task", "condition", "NoAvatar"));
                foreach (var condition in new[] { "Live", "NoAvatar", "Yoked" })
                    a.Audit.Add(new PilotBlockAudit { Task = "InkColour", Condition = condition, Index = "0", Attempt = "1" });
                PilotGazeAnalysis.Write(new[] { a }, dir, CancellationToken.None);
                PilotFrameReview.Write(new[] { a }, dir, CancellationToken.None);
                var report = Path.Combine(dir, "report.html");
                var rows = Table(report, "gaze_distribution").ToDictionary(r => r["condition"]);
                Check.Equal("nonmonotonic_time", rows["Live"]["proxy_status"]);
                Check.Equal("2", rows["Live"]["frames"]);
                Check.Equal("", rows["Live"]["participant_valid_s"]);
                Check.Near(.01, Double.Parse(rows["NoAvatar"]["participant_valid_s"], CultureInfo.InvariantCulture), 1e-12);
                Check.Equal("no_selected_stream", rows["Yoked"]["proxy_status"]);
                Check.True(rows.Values.All(r => r["eligible"] == "" && r["joint_valid_s"] == "" && r["avatar_valid_s"] == ""));
                var legacy = Table(report, "frame_qc").Single(r => r["condition"] == "NoAvatar");
                Check.Equal("", legacy["duplicate_rows"]);
                Check.Equal("", legacy["conflict_frames"]);
                Check.Equal("2", legacy["task_hits"]);
            }));
            suite.Run("Pilot invalid labels, inconsistent keys, contradictory difficulty or negative onset remain auditable", () => InFolder(dir =>
            {
                string path;
                using (var r = new PilotSessionRecorder(dir, "P001", "unit-session"))
                {
                    path = r.FilePath;
                    var ok = TrialFields("valid");
                    Trial(r, ok);
                    var f = TrialFields("badColour");
                    f["response"] = "42";
                    f["correct"] = "false";
                    Trial(r, f);
                    f = TrialFields("key");
                    f["expected_answer"] = "Red";
                    Trial(r, f);
                    f = TrialFields("difficulty");
                    f["congruent"] = "true";
                    Trial(r, f);
                    f = TrialFields("onset");
                    f["onset_seconds"] = "-0.1";
                    f["response_seconds"] = "0.15";
                    Trial(r, f);
                    r.RecordObservation(2, "block_completed", ok);
                    f = TrialFields("badDirection", "SameDirection");
                    f["block_index"] = f["original_block_index"] = "1";
                    f["direction"] = f["expected_pad"] = f["expected_answer"] = "Up";
                    f["response"] = "Red";
                    f["correct"] = "false";
                    Trial(r, f);
                    r.RecordObservation(3, "block_completed", f);
                    Check.True(r.Complete("Completed"));
                }
                var a = Read(path).Trials.ToDictionary(t => t.Get("trial_id"));
                Check.True(a["valid"].RtIncluded && a.Count(p => p.Value.DescriptiveAccuracyIncluded) == 1);
                Check.True(a["badColour"].Flags.Contains("response_invalid") && a["badDirection"].Flags.Contains("response_invalid"));
                Check.True(a["onset"].Flags.Contains("rt_inconsistent") && a["key"].Flags.Contains("answer_key_conflict"));
                Check.Equal("Unknown", PilotBehaviour.Level(a["difficulty"]));
            }));
            suite.Run("Pilot full synthetic five-task study keeps training, four conditions, difficulty and structural NA distinct",
                () => InFolder(dir =>
            {
                var clock = new ManualClock();
                var config = new PilotConfiguration("P987", 4, Enum.GetValues(typeof(PilotTask)).Cast<PilotTask>(), blockSeconds: 6);
                var s = new PilotSession(config, clock);
                Action answer = () =>
                {
                    if (s.TargetPreviewActive)
                    {
                        clock.Advance(2);
                        s.Tick();
                    }
                    s.MarkPresented(s.CurrentTrial.Id);
                    clock.Advance(s.Condition == PilotCondition.Live ? .5 : .25);
                    if (s.CurrentTrial.IsVisualSearch)
                        Check.True(s.SubmitSearch(s.CurrentTrial.Stimulus.VisualSearch.TargetId));
                    else
                        Check.True(s.SubmitPad(s.CurrentTrial.ExpectedPad.Value));
                };
                s.BeginTutorial();
                for (int i = 0; i < 5; i++)
                {
                    Check.Equal(PilotPhase.Tutorial, s.Phase);
                    answer();
                    s.RequestExam();
                    s.BeginExam();
                    clock.Advance(5);
                    s.Tick();
                    for (int j = 0; j < 10; j++)
                        answer();
                    Check.True(s.ExamPassed);
                    s.Continue();
                    for (int k = 0; k < 4; k++)
                    {
                        Check.Equal(PilotPhase.BlockReady, s.Phase);
                        s.SetLiveEyeAvailability(true);
                        clock.Advance(3);
                        s.BeginBlock();
                        clock.Advance(5);
                        s.Tick();
                        answer();
                        answer();
                        clock.Advance(6);
                        s.Tick();
                        clock.Advance(6);
                        s.Tick();
                        Check.Equal(PilotPhase.Questionnaire, s.Phase);
                        while (s.Phase == PilotPhase.Questionnaire)
                            s.SubmitRating(4);
                        if (s.Phase == PilotPhase.Rest)
                        {
                            clock.Advance(30);
                            s.Continue();
                        }
                    }
                    if (i < 4)
                    {
                        Check.Equal(PilotPhase.TaskComplete, s.Phase);
                        s.Continue();
                    }
                }
                Check.Equal("Completed", s.EndReason);
                string path;
                using (var recorder = new PilotSessionRecorder(dir, config.ParticipantId, config.SessionId))
                {
                    path = recorder.FilePath;
                    foreach (var e in s.Events)
                        Check.True(recorder.RecordEvent(e));
                    Check.True(recorder.Complete(s.EndReason));
                }
                string report = Report(dir, path);
                ReportLanguageTests.CheckEnglishFiles(Path.GetDirectoryName(report), true);
                var blocks = Table(report, "block_audit");
                var trials = Table(report, "trials");
                Check.Equal(20, blocks.Count);
                Check.Equal(20, blocks.Count(x => x["primary_original_only"] == "true"));
                Check.Equal(55, trials.Count(t => t["learning_stage"] != "formal" && t["descriptive_rt_included"] == "false"));
                Check.Equal(40, trials.Count(t => t["rt_included"] == "true"));
                Check.Equal(20, trials.Count(t => t["outcome"] == "Censored"));
                Check.Equal(5, Table(report, "contrasts").Count(x => x["live_minus_yoked_rt_seconds"] == "0.25"));
                Check.Equal(12, Table(report, "difficulty_contrasts").Count);
                var ratings = Table(report, "rating_audit");
                Check.Equal(120, ratings.Count);
                Check.Equal(5, ratings.Count(x => x["status"] == "NotApplicableNoAvatar"));
                Check.Equal(115, ratings.Count(x => x["status"] == "valid"));
            }));
            suite.Run("Pilot trial-level descriptive and primary denominators match the exported blocks", () => InFolder(dir =>
            {
                foreach (string purpose in new[] { "independent_library", "within_participant_pilot" })
                {
                    string sub = Path.Combine(dir, purpose);
                    Directory.CreateDirectory(sub);
                    string path = Example(sub, purpose);
                    var a = Read(path);
                    var rows = a.Trials.ToDictionary(t => t.Get("trial_id"));
                    Check.True(!rows["tutorial"].DescriptiveAccuracyIncluded && !rows["practice_exam"].DescriptiveRtIncluded);
                    Check.True(rows["wrong"].DescriptiveAccuracyIncluded && !rows["wrong"].DescriptiveRtIncluded);
                    Check.True(rows["search"].DescriptiveAccuracyIncluded && !rows["search"].DescriptiveRtIncluded);
                    Check.True(rows["tail"].LongTail && rows["tail"].DescriptiveRtIncluded);
                    Check.True(!rows["zero"].DescriptiveRtIncluded && !rows["negative"].DescriptiveRtIncluded);
                    Check.True(rows["missing"].Flags.Contains("response_missing"));
                    foreach (string id in new[] { "Censored", "Interrupted", "Pending" })
                        Check.True(!rows[id].DescriptiveAccuracyIncluded && !rows[id].DescriptiveRtIncluded);
                    string report = Report(dir, path);
                    var trials = Table(report, "trials");
                    var blocks = Table(report, "blocks");
                    Check.Equal(trials.Count(t => t["descriptive_accuracy_included"] == "true"), blocks.Sum(b => Int32.Parse(b["accuracy_n"])));
                    Check.Equal(trials.Count(t => t["descriptive_rt_included"] == "true"), blocks.Sum(b => Int32.Parse(b["correct_rt_n"])));
                    Check.Equal(purpose == "independent_library" ? 0 : 2, trials.Count(t => t["rt_included"] == "true"));
                    Check.Equal(2, blocks.Sum(b => Int32.Parse(b["correct_rt_n"])));
                    Check.Equal(1, blocks.Sum(b => Int32.Parse(b["correct_rt_over_5s_n"])));
                    var group = blocks.Single(b => b["task"] == "InkColour");
                    Check.Equal("1.5", group["correct_rt_q1_seconds"]);
                    Check.Equal("4", group["correct_rt_q3_seconds"]);
                    if (purpose == "independent_library")
                        Check.Equal(0, Table(report, "contrasts").Count);
                }
            }));
            suite.Run("Pilot CSV raw counts retain callbacks, formal summaries and gaze share conflict gaps", () => InFolder(dir =>
            {
                string report = Report(dir, Example(dir));
                var g = Table(report, "gaze_distribution").Single(x => x["task"] == "InkColour");
                var q = Table(report, "frame_qc").Single(x => x["phase"] == "Formal");
                var aoi = Table(report, "aoi_descriptive").Single();
                Check.Equal("5", Table(report, "event_counts").Single(x => x["event_kind"] == "gaze_aoi")["count"]);
                Check.Equal("4", q["raw_rows"]);
                Check.Equal("2", q["unique_frames"]);
                Check.Equal("1", q["conflict_frames"]);
                Check.Equal(q["unique_frames"], g["frames"]);
                Check.Equal(q["unique_frames"], aoi["render_observations"]);
                Check.Equal("1", aoi["eligible"]);
                Check.Equal("1", aoi["unavailable"]);
                Check.Equal("0", g["joint_valid_s"]);
                Check.Equal("", g["response_fraction"]);
                Check.Equal("", g["held_over_150ms_rows"]);
                Check.Equal("conflicting_payload", Table(report, "frame_anomalies").Single()["reason"]);
            }));
            suite.Run("Pilot report protects markup and formulas, omits original directories and uses invariant numbers", () => InFolder(dir =>
            {
                string file = Example(dir);
                var culture = Thread.CurrentThread.CurrentCulture;
                try
                {
                    Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                    string report = Report(dir, file);
                    string html = File.ReadAllText(report);
                    Check.True(!html.Contains("<script") && !html.Contains("http://") && !html.Contains("https://"));
                    Check.True(html.Contains("&lt;script&gt;") && html.Contains("Not estimable") && html.Contains("5,250.00"));
                    ReportLanguageTests.CheckEnglishFiles(Path.GetDirectoryName(report), true);
                    Check.Equal(Path.GetFileName(file), Table(report, "sources").Single()["path"]);
                    Check.Equal("'=SUM(1,2)", Table(report, "configuration").Single(x => x["field"] == "note")["value"]);
                    Check.True(!html.Contains(dir));
                }
                finally { Thread.CurrentThread.CurrentCulture = culture; }
            }));
            suite.Run("Pilot reports reject copied sessions, incomplete files and cancellation before publication", () => InFolder(dir =>
            {
                string path = Example(dir);
                string other = Path.Combine(dir, "copy.csv");
                File.Copy(path, other);
                Check.Throws<InvalidDataException>(() => Report(dir, path, other));
                var lines = File.ReadAllLines(path);
                File.WriteAllLines(other, lines.Take(lines.Length - 1));
                Check.Throws<InvalidDataException>(() => Report(dir, other));
                File.WriteAllText(other, PilotSessionRecorder.Header + "\n\"unfinished");
                Check.Throws<InvalidDataException>(() => Report(dir, other));
                Check.Throws<OperationCanceledException>(() => StudyAnalysisFiles.Run(new[] { path }, dir, null, new CancellationToken(true)));
                Check.Equal(0, Directory.GetDirectories(dir).Length);
            }));
            suite.Run("Pilot optional wrong-source missing and truncated clips leave the main report available", () => InFolder(dir =>
            {
                string main = Example(dir), path = Path.Combine(dir, "clip.yoked.csv"), broken = Path.Combine(dir, "broken.yoked.csv");
                var meta = new YokedClipMetadata("clip", "source", "different-session", "observer", "InkColour", "scene", .5);
                var text = new StringBuilder(YokedClipMetadata.SchemaVersion + "\n" + YokedTrajectoryFile.Header(meta) + "\n" + YokedTrajectoryFile.Columns + "\n");
                for (int i = 0; i < 3; i++)
                    text.AppendLine(YokedTrajectoryFile.Row(new YokedTrajectorySample(i, i * .2,
                    new Vec3(), Rotation.Identity, new Vec3(0, 0, 1), true, true)));
                File.WriteAllText(broken, text.ToString());
                File.WriteAllText(path, text.AppendLine("completed,3,0.4").ToString());
                string report = Report(dir, main, path, broken, Path.Combine(dir, "missing.yoked.csv"));
                var qc = Table(report, "clip_quality");
                Check.Equal("no_matching_session", qc.Single(x => x["filename"] == "clip.yoked.csv")["association"]);
                Check.Equal("true", qc.Single(x => x["filename"] == "clip.yoked.csv")["pilot_admission"]);
                Check.Equal("invalid_trajectory", qc.Single(x => x["filename"] == "broken.yoked.csv")["status"]);
                Check.Equal("missing_file", qc.Single(x => x["filename"] == "missing.yoked.csv")["status"]);
                Check.Equal(1, Table(report, "sources").Count);
                using (var stream = File.OpenRead(path))
                    Check.Throws<OperationCanceledException>(() => YokedTrajectoryFile.Read(stream, new CancellationToken(true)));
            }));
            suite.Run("Pilot receiver distinguishes exhausted interrupted mismatched and observed-to-end replay", () =>
            {
                var a = new PilotStudyAnalysis { ParticipantId = "receiver" };
                var assign = Fields("task", "InkColour", "record_kind", "yoked_assignment", "clip_id", "clip", "source_participant_id", "other",
                    "source_session_id", "donor", "clip_sha256", "abcd");
                var start = new Dictionary<string, string>(assign);
                start["record_kind"] = "replay_started";
                start["condition"] = "Yoked";
                start["block_index"] = "2";
                start["block_attempt"] = "1";
                start["playback_rate"] = "1";
                a.ReplayEvents.Add(assign);
                a.ReplayEvents.Add(start);
                for (int i = 0; i < 5; i++)
                {
                    var f = new Dictionary<string, string>(start);
                    f["record_kind"] = "replay_observation";
                    f["playback_seconds"] = (i * .2).ToString(CultureInfo.InvariantCulture);
                    f["replay_status"] = "Available";
                    a.ReplayEvents.Add(f);
                }
                var b = new PilotBlockAudit
                {
                    Task = "InkColour",
                    Condition = "Yoked",
                    Index = "2",
                    Attempt = "1",
                    Formal = true,
                    Start = 1,
                    End = 2,
                    Terminal = "block_completed"
                };
                b.Replay.Inspect(a, b);
                Check.Equal("observed_to_end", b.Replay.Status);
                b.Terminal = "block_interrupted";
                var review = new PilotReplayReview();
                review.Inspect(a, b);
                Check.Equal("interrupted", review.Status);
                b.Reason = "replay_Ended";
                review = new PilotReplayReview();
                review.Inspect(a, b);
                Check.Equal("exhausted", review.Status);
                start["clip_sha256"] = "corrupt";
                review = new PilotReplayReview();
                review.Inspect(a, b);
                Check.Equal("assignment_mismatch", review.Status);
                Check.True(b.Exclusions.Contains("replay_assignment_mismatch"));
            });
        }
    }
}
#endif
