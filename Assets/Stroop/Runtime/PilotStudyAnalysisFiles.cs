#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace AvatarStroop.Runtime
{
    public static class PilotStudyAnalysisFiles
    {
        internal sealed class Source
        {
            internal string Path, Hash;
            internal PilotStudyAnalysis Analysis;
        }
        sealed class ContrastBlock
        {
            internal int RtN;
            internal double? Median, Accuracy;
        }
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static bool IsPilotFile(string path)
        {
            if (!String.Equals(Path.GetExtension(path), ".csv", StringComparison.OrdinalIgnoreCase))
                return false;
            using (var stream = new FileStream(FP(Path.GetFullPath(path)), FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true, 1024))
            {
                var header = new char[PilotSessionRecorder.Header.Length];
                int n = reader.ReadBlock(header, 0, header.Length);
                return n == header.Length && new String(header) == PilotSessionRecorder.Header;
            }
        }
        public static string Run(IEnumerable<string> paths, string outputParent, Action<string> progress, CancellationToken token,
            IEnumerable<string> clips = null)
        {
            var sources = new List<Source>();
            var identities = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                if (progress != null)
                    progress("Reading pilot " + Path.GetFileName(path));
                var source = new Source { Path = Path.GetFullPath(path) };
                using (var stream = new FileStream(FP(source.Path), FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
                    FileOptions.SequentialScan))
                {
                    source.Analysis = PilotStudyAnalysis.Read(stream, token);
                    stream.Position = 0;
                    using (var sha = SHA256.Create())
                    {
                        var buffer = new byte[65536];
                        int read;
                        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            sha.TransformBlock(buffer, 0, read, buffer, 0);
                        }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        source.Hash = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                    }
                }
                if (!identities.Add(source.Analysis.SessionId))
                    throw new InvalidDataException("Select one source per pilot session: " + source.Analysis.SessionId);
                sources.Add(source);
            }
            if (sources.Count == 0)
                throw new ArgumentException("Select a pilot recording.");
            string parent = Path.GetFullPath(outputParent);
            Directory.CreateDirectory(FP(parent));
            string name = "ContingencyPilotAnalysis-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ",
                Inv) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string stage = Path.Combine(parent, "." + name + ".working"), target = Path.Combine(parent, name);
            Directory.CreateDirectory(FP(stage));
            try
            {
                Write(sources, stage, token, clips);
                token.ThrowIfCancellationRequested();
                Directory.Move(FP(stage), FP(target));
                return Path.Combine(target, "report.html");
            }
            catch
            {
                // Only this method's uniquely created child directory is removed.
                if (Directory.Exists(FP(stage)))
                    Directory.Delete(FP(stage), true);
                throw;
            }
        }
        static void Write(IList<Source> sources, string output, CancellationToken token, IEnumerable<string> clips)
        {
            var sourceTable = new StudyAnalysisFiles.Table("participant_id", "session_id", "path", "sha256", "records",
                "session_end_reason", "purpose", "schema");
            var configuration = new StudyAnalysisFiles.Table("participant_id", "session_id", "field", "value");
            var trialTable = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index",
                "original_block_index", "block_attempt", "is_retest", "purpose", "learning_stage", "trial_id", "stimulus", "word", "ink",
                "congruent", "direction", "set_size", "target_id", "response", "expected_answer", "onset_seconds", "response_seconds",
                "rt_seconds", "correct", "outcome", "reason", "block_completed", "accuracy_included", "rt_included", "flags",
                "visual_search_layout", "live_degraded", "block_exclusions",
                "descriptive_accuracy_included", "descriptive_rt_included", "descriptive_accuracy_exclusion", "descriptive_rt_exclusion",
                "primary_accuracy_exclusion", "primary_rt_exclusion", "correct_rt_over_5s", "trial_index", "difficulty");
            var blocks = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index", "block_attempt",
                "is_retest", "purpose", "completion", "congruence_or_set_size", "planned", "responded", "timed_out", "censored",
                "interrupted", "accuracy_n", "accuracy", "correct_rt_n", "correct_rt_median_seconds", "correct_rt_mean_seconds",
                "primary_original_only", "live_degraded", "block_exclusions",
                "correct_rt_q1_seconds", "correct_rt_q3_seconds", "correct_rt_over_5s_n", "correct_n", "primary_accuracy_n",
                "primary_rt_n", "flagged_n", "pending_n");
            var differences = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index",
                "block_attempt", "is_retest", "purpose", "status", "live_degraded",
                "difficulty_contrast", "higher_rt_n", "reference_rt_n", "median_difference_seconds", "mean_difference_seconds",
                "accuracy_difference", "primary_original_only", "block_exclusions");
            var audit = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index",
                "original_block_index", "block_attempt", "is_retest", "purpose",
                "scheduled_original", "replacement_queued", "prepared", "countdown_recorded", "formal_started", "status",
                "interruption_reason", "live_degraded",
                "live_degraded_seconds", "live_degraded_episodes", "live_fallback_seconds", "live_fallback_episodes",
                "live_formal_eye_loss_events", "live_formal_loss_reasons",
                "participant_formal_eye_rows", "invalid_eye_rows", "unknown_eye_rows", "primary_original_only", "block_exclusions",
                "session_end_reason", "enrollment_slot", "stimulus_version");
            var ratings = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index", "block_attempt",
                "is_retest", "purpose", "item", "value", "missing_reason", "questionnaire_version", "flags", "item_state");
            var eye = new StudyAnalysisFiles.Table("participant_id", "session_id", "record_kind", "capture_id", "task", "phase",
                "condition", "block_index", "block_attempt", "rows", "native_identity_changes", "adjacent_duplicates", "valid_direction",
                "invalid_direction", "unknown_validity", "first_observed_seconds", "last_observed_seconds", "nonincreasing_times",
                "observed_hz", "calibration_counts",
                "reported_ready", "required", "required_runs", "runtime_counts", "connected", "disconnected", "connection_unknown",
                "no_user", "user_present", "user_unknown", "first_native_frame", "last_native_frame", "native_unknown_rows",
                "native_gap_count", "native_missing_frames", "native_repeats", "native_regressions", "acquisition_first", "acquisition_last",
                "acquisition_missing", "acquisition_repeats", "acquisition_regressions", "tail_coverage", "declared_records", "declared_matches");
            var replay = new StudyAnalysisFiles.Table("participant_id", "session_id", "event_time_seconds", "record_kind", "field", "value");
            var eyeEvents = new StudyAnalysisFiles.Table("participant_id", "session_id", "event_time_seconds", "record_kind", "field", "value");
            var events = new StudyAnalysisFiles.Table("participant_id", "session_id", "event_kind", "count");
            var eventDetails = new StudyAnalysisFiles.Table("participant_id", "session_id", "event_time_seconds", "record_kind", "field", "value");
            var aoi = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index", "block_attempt",
                "purpose", "render_observations", "eligible", "task_hits", "eye_hits", "remaining_face_hits", "other_hits", "unavailable",
                "avatar_aoi_applicability", "reason_counts", "interpretation", "phase", "raw_rows", "frame_method");
            var contrasts = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "live_blocks", "yoked_blocks",
                "live_correct_rt_n", "yoked_correct_rt_n", "live_rt_median_seconds", "yoked_rt_median_seconds",
                "live_minus_yoked_rt_seconds", "live_accuracy", "yoked_accuracy", "flags",
                "live_block_index", "yoked_block_index", "live_degraded", "enrollment_slot", "block_seconds", "stimulus_version",
                "participant_task_sessions_in_export");
            var sessionCounts = sources.SelectMany(s => s.Analysis.Audit.Where(b => b.Purpose == "within_participant_pilot")
                .Select(b => new { s.Analysis.ParticipantId, b.Task }).Distinct()).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            foreach (var source in sources)
            {
                token.ThrowIfCancellationRequested();
                var a = source.Analysis;
                sourceTable.Add(a.ParticipantId, a.SessionId, Path.GetFileName(source.Path), source.Hash, a.RecordCount, a.EndReason,
                    G(a.Configuration, "purpose"), PilotSessionRecorder.Schema);
                foreach (var pair in a.Configuration)
                    configuration.Add(a.ParticipantId, a.SessionId, pair.Key, pair.Value);
                foreach (var trial in a.Trials)
                {
                    var f = trial.Fields;
                    trialTable.Add(a.ParticipantId, a.SessionId, trial.Get("task"), trial.Get("condition"), trial.Get("block_index"),
                        trial.Get("original_block_index"), trial.Get("block_attempt"), trial.Get("is_retest"), trial.Get("purpose"),
                        trial.Get("learning_stage"), trial.Get("trial_id"), trial.Get("stimulus_key"), trial.Get("word"), trial.Get("ink"),
                        trial.Get("congruent"), trial.Get("direction"), trial.Get("set_size"), trial.Get("target_id"),
                        trial.Get("response"), trial.Get("expected_answer"), trial.Get("onset_seconds"), trial.Get("response_seconds"),
                        trial.ReactionSeconds, trial.Correct, trial.Get("outcome"), trial.Get("reason"), trial.CompletedBlock,
                        trial.AccuracyIncluded, trial.RtIncluded, String.Join(";", trial.Flags), G(f, "visual_search_layout"),
                        trial.Block?.LiveDegraded, Exclusions(trial.Block),
                        trial.DescriptiveAccuracyIncluded, trial.DescriptiveRtIncluded, trial.DescriptiveAccuracyReason, trial.DescriptiveRtReason,
                        PilotBehaviour.Explain(trial.DescriptiveAccuracyReason, Exclusions(trial.Block)),
                        PilotBehaviour.Explain(trial.DescriptiveRtReason, Exclusions(trial.Block)), trial.LongTail,
                            trial.Get("trial_index"), PilotBehaviour.Level(trial));
                }
                PilotBehaviour.Write(a, blocks, differences);
                string version = G(a.Configuration, "stimulus_version"), slot = G(a.Configuration, "enrollment_slot");
                foreach (var b in a.Audit)
                {
                    audit.Add(a.ParticipantId, a.SessionId, b.Task, b.Condition, b.Index, b.OriginalIndex, b.Attempt, b.Retest, b.Purpose,
                        b.Planned, b.Queued, b.Prepared, b.Countdown, b.Formal, b.Status, b.Reason, b.LiveDegraded, b.DegradedSeconds,
                            b.DegradedEpisodes, b.FallbackSeconds, b.FallbackEpisodes,
                        b.Condition == "Live" && b.Formal ? (int?) b.AvailabilityLosses.Count : null, String.Join(";",
                            b.AvailabilityLosses), b.EyeRows, b.EyeInvalid, b.EyeUnknown,
                        b.Primary, Exclusions(b), a.EndReason, slot, version);
                }
                foreach (var task in a.Audit.Where(b => b.Purpose == "within_participant_pilot").GroupBy(b => b.Task))
                    WriteContrast(a, task, contrasts, sessionCounts[new
                    {
                        a.ParticipantId,
                        Task = task.Key
                    }]);
                foreach (var r in a.Ratings)
                {
                    double? value = PilotStudyAnalysis.Number(G(r, "value"));
                    string missing = G(r, "missing_reason");
                    string state = PilotRatingReview.Classify(r);
                    string flag = state == "valid" || state == "CannotJudge" || state == "NotApplicableNoAvatar" ? "" : "invalid_rating";
                    ratings.Add(a.ParticipantId, a.SessionId, G(r, "task"), G(r, "condition"), G(r, "block_index"), G(r, "block_attempt"),
                        G(r, "is_retest"), G(r, "purpose"), G(r, "item"), value, missing, G(r, "questionnaire_version"), flag, state);
                }
                foreach (var q in a.Eye)
                {
                    var z = q.Review;
                    var native = z.Native;
                    var sequence = z.Acquisition;
                    bool known = q.Kind == "eye_acquisition" && native.Unknown == 0, ids = q.Kind == "eye_acquisition" && sequence.Unknown == 0;
                    eye.Add(a.ParticipantId, a.SessionId, q.Kind, q.CaptureId, q.Task, q.Phase, q.Condition, q.Block, q.Attempt, q.Rows,
                        q.NativeChanges, q.Duplicates, q.Valid, q.Invalid, q.Unknown, q.First, q.Last, q.NonIncreasingTimes, q.ObservedHz,
                        String.Join(";", q.Calibration.Select(x => x.Key + ":" + x.Value)), z.Ready, z.Required, z.RequiredRuns,
                        String.Join(";", z.Runtime.Select(x => x.Key + ":" + x.Value)), z.Connected.Valid, z.Connected.Invalid, z.Connected.Unknown,
                        z.NoUser.Valid, z.NoUser.Invalid, z.NoUser.Unknown, native.First, native.Last, native.Unknown,
                        known ? (long?) native.Breaks : null, known ? (long?) native.GapCount : null, known ? (long?) native.Repeats : null,
                        known ? (long?) native.Resets : null, sequence.First, sequence.Last, ids ? (long?) sequence.GapCount : null,
                        ids ? (long?) sequence.Repeats : null, ids ? (long?) sequence.Resets : null, z.Tail, z.DeclaredRecords, z.NativeRecordsMatch);
                }
                foreach (var q in a.Aoi)
                    aoi.Add(a.ParticipantId, a.SessionId, q.Task, q.Condition, q.Block, q.Attempt, q.Purpose, q.Observations, q.Eligible,
                        q.TaskHits, q.Condition == "NoAvatar" ? (long?) null : q.EyeHits,
                        q.Condition == "NoAvatar" ? (long?) null : q.FaceHits, q.Other, q.Unavailable,
                        q.Condition == "NoAvatar" ? "NOT_APPLICABLE_NO_AVATAR" : "AVAILABLE_CONDITION_UNVALIDATED", String.Join(";",
                        q.Reasons.Select(x => x.Key + ":" + x.Value)), "render_observation_counts_not_fixations_or_dwell", "Formal", q.Raw, q.Policy);
                foreach (var r in a.ReplayEvents)
                    foreach (var pair in r)
                        replay.Add(a.ParticipantId, a.SessionId, G(r, "event_time_seconds"), G(r, "record_kind"), pair.Key, pair.Value);
                foreach (var r in a.EyeEvents)
                    foreach (var pair in r)
                        eyeEvents.Add(a.ParticipantId, a.SessionId, G(r, "event_time_seconds"), G(r, "record_kind"), pair.Key, pair.Value);
                foreach (var e in a.EventCounts)
                    events.Add(a.ParticipantId, a.SessionId, e.Key, e.Value);
                foreach (var r in a.EventDetails)
                    foreach (var pair in r)
                        eventDetails.Add(a.ParticipantId, a.SessionId, G(r, "event_time_seconds"), G(r, "record_kind"), pair.Key, pair.Value);
            }
            differences.Save(output, "difficulty_contrasts.csv");
            PilotFrameReview.Write(sources.Select(s => s.Analysis), output, token);
            PilotGazeAnalysis.Write(sources.Select(s => s.Analysis), output, token);
            var materials = PilotClipReview.Write(sources.Select(s => s.Analysis).ToList(), clips, output, token);
            PilotRatingReview.Write(sources.Select(s => s.Analysis), output);
            PilotLiveFiles.Write(sources.Select(s => s.Analysis), output, token);
            var tables = new[] { sourceTable, configuration, trialTable, blocks, ratings, eye, replay, events, eyeEvents, contrasts, aoi,
                eventDetails, audit };
            var names = new[] { "sources", "configuration", "trials", "blocks", "ratings", "eye_quality", "replay_events", "event_counts",
                "eye_availability", "contrasts", "aoi_descriptive", "event_details", "block_audit" };
            for (int i = 0; i < tables.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                tables[i].Save(output, names[i] + ".csv");
            }
            PilotMethods.Write(output);
            PilotReport.Write(sources, materials, output, sessionCounts.Values.Any(n => n > 1), token);
        }
        internal static string Exclusions(PilotBlockAudit b)
        {
            if (b == null)
                return "";
            var reasons = new List<string>(b.Exclusions);
            if (!b.Completed)
                reasons.Add(b.Status);
            if (b.Retest)
                reasons.Add("replacement");
            if (b.Purpose != "within_participant_pilot")
                reasons.Add("outside_recipient_protocol");
            return String.Join(";", reasons);
        }
        static ContrastBlock Summarize(PilotStudyAnalysis analysis, PilotBlockAudit block)
        {
            if (block == null || !block.Primary)
                return null;
            var scored = analysis.Trials.Where(x => x.Block == block && x.AccuracyIncluded).ToArray();
            var rt = scored.Where(x => x.RtIncluded).Select(x => x.ReactionSeconds.Value).OrderBy(x => x).ToArray();
            return new ContrastBlock
            {
                RtN = rt.Length,
                Median = Median(rt),
                Accuracy = scored.Length > 0 ? (double) scored.Count(x => x.Correct == true) / scored.Length : (double?) null
            };
        }
        internal static double? ConditionMedian(PilotStudyAnalysis a, IEnumerable<PilotBlockAudit> task, string condition)
        {
            var matches = task.Where(b => !b.Retest && b.Condition == condition).ToArray();
            return matches.Length == 1 ? Summarize(a, matches[0])?.Median : null;
        }
        static void WriteContrast(PilotStudyAnalysis a, IGrouping<string, PilotBlockAudit> task, StudyAnalysisFiles.Table contrasts, int sessions)
        {
            var live = task.Where(b => !b.Retest && b.Condition == "Live").ToArray();
            var yoked = task.Where(b => !b.Retest && b.Condition == "Yoked").ToArray();
            var liveBlock = live.Length == 1 ? live[0] : null;
            var yokedBlock = yoked.Length == 1 ? yoked[0] : null;
            var l = Summarize(a, liveBlock);
            var y = Summarize(a, yokedBlock);
            var flags = new List<string>();
            if (l == null || y == null)
            {
                flags.Add("requires_exactly_one_completed_original_per_condition");
                if (live.Length > 1 || yoked.Length > 1)
                    flags.Add("ambiguous_original");
                if (liveBlock != null && !liveBlock.Primary)
                    flags.Add("Live_" + Exclusions(liveBlock));
                if (yokedBlock != null && !yokedBlock.Primary)
                    flags.Add("Yoked_" + Exclusions(yokedBlock));
            }
            else if (!l.Median.HasValue || !y.Median.HasValue)
                flags.Add("no_eligible_correct_rt");
            double? difference = flags.Count == 0 ? l.Median - y.Median : null;
            contrasts.Add(a.ParticipantId, a.SessionId, task.Key, live.Count(b => b.Completed), yoked.Count(b => b.Completed),
                l?.RtN, y?.RtN, l?.Median, y?.Median, difference, l?.Accuracy, y?.Accuracy, String.Join(";", flags),
                liveBlock?.Index, yokedBlock?.Index, liveBlock?.LiveDegraded, G(a.Configuration, "enrollment_slot"),
                G(a.Configuration, "block_seconds"), G(a.Configuration, "stimulus_version"), sessions);
        }
        static double? Median(double[] values)
        {
            return values.Length == 0 ? (double?) null : values.Length % 2 == 1 ? values[values.Length / 2] : (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2;
        }
        static string G(IDictionary<string, string> fields, string key)
        {
            return PilotStudyAnalysis.Get(fields, key);
        }
        static string FP(string path)
        {
            return StudyAnalysisFiles.FileSystemPath(path);
        }
    }
}
#endif
