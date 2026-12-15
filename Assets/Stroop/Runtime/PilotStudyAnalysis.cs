#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    public sealed class PilotAnalysisTrial
    {
        public readonly Dictionary<string, string> Fields = new Dictionary<string, string>(StringComparer.Ordinal);
        public int Plans, Presentations, Terminals;
        public readonly List<string> Flags = new List<string>();
        public bool AccuracyIncluded, RtIncluded, CompletedBlock, Original;
        public bool DescriptiveAccuracyIncluded, DescriptiveRtIncluded;
        public string DescriptiveAccuracyReason, DescriptiveRtReason;
        internal bool LongTail => DescriptiveRtIncluded && ReactionSeconds > 5;
        internal PilotBlockAudit Block;
        public string Get(string key)
        {
            string value;
            return Fields.TryGetValue(key, out value) ? value ?? "" : "";
        }
        public double? ReactionSeconds
        {
            get
            {
                return PilotStudyAnalysis.Number(Get("rt_seconds"));
            }
        }
        public bool? Correct
        {
            get
            {
                return PilotStudyAnalysis.Boolean(Get("correct"));
            }
        }
    }
    public sealed class PilotEyeSummary
    {
        public string Kind, Task, Phase, Condition, Block, Attempt, CaptureId;
        internal readonly PilotEyeReview Review = new PilotEyeReview();
        public long Rows, Valid, Invalid, Unknown, NativeChanges, Duplicates, NonIncreasingTimes;
        public double? First, Last, Previous;
        public string PreviousIdentity;
        public readonly Dictionary<string, long> Calibration = new Dictionary<string, long>();
        public double? ObservedHz
        {
            get
            {
                return Kind == "eye_acquisition" && Rows > 1 && First.HasValue && Last > First &&
                    NonIncreasingTimes == 0 ? (Rows - 1) / (Last.Value - First.Value) : (double?) null;
            }
        }
    }
    public sealed class PilotAoiSummary
    {
        public string Task, Condition, Block, Attempt, Purpose;
        public string Policy;
        public long Raw, Observations, Eligible, TaskHits, EyeHits, FaceHits, Other, Unavailable;
        public readonly Dictionary<string, long> Reasons = new Dictionary<string, long>();
    }
    // One row per planned original or queued replacement. Do not infer the
    // denominator from trials alone: countdown failures may yield no trials.
    internal sealed class PilotBlockAudit
    {
        internal string Task, Condition, OriginalIndex, Index = "", Attempt, Purpose, Terminal = "", Reason = "";
        internal double? Start, End;
        internal PilotGazeAnalysis.Block Gaze;
        internal readonly PilotFallbackReview Fallback = new PilotFallbackReview();
        internal readonly PilotReplayReview Replay = new PilotReplayReview();
        internal readonly List<PilotRatingReview> Items = new List<PilotRatingReview>();
        internal readonly List<PilotBehaviour> Behaviour = new List<PilotBehaviour>();
        internal bool Retest, Planned, Prepared, Countdown, Formal, Queued;
        string liveDegraded;
        internal string LiveDegraded
        {
            get
            {
                return liveDegraded ?? (Condition == "Live" ? "no_terminal" : "not_applicable");
            }
            set
            {
                liveDegraded = value;
            }
        }
        internal double? DegradedSeconds, DegradedEpisodes, FallbackSeconds, FallbackEpisodes;
        internal long EyeRows, EyeInvalid, EyeUnknown;
        internal readonly List<string> AvailabilityLosses = new List<string>();
        internal readonly List<string> Exclusions = new List<string>();
        internal bool Completed
        {
            get
            {
                return Terminal == "block_completed";
            }
        }
        internal bool Primary
        {
            get
            {
                return Completed && !Retest && Purpose == "within_participant_pilot" && Exclusions.Count == 0;
            }
        }
        internal string Status
        {
            get
            {
                if (Completed)
                    return "completed";
                if (Terminal == "block_interrupted")
                    return "interrupted";
                if (Formal)
                    return "formal_no_terminal";
                if (Countdown)
                    return "countdown_no_terminal";
                if (Prepared)
                    return "prepared_only";
                return Queued ? "queued_only" : "not_reached";
            }
        }
        internal void Exclude(string reason)
        {
            if (!Exclusions.Contains(reason))
                Exclusions.Add(reason);
        }
    }
    public sealed class PilotStudyAnalysis
    {
        internal readonly PilotFrameReview Frames = new PilotFrameReview();
        internal readonly PilotGazeAnalysis Gaze = new PilotGazeAnalysis();
        internal readonly List<PilotBlockAudit> Audit = new List<PilotBlockAudit>();
        public string ParticipantId, SessionId, EndReason;
        public long RecordCount;
        public bool Closed;
        public readonly Dictionary<string, string> Configuration = new Dictionary<string, string>();
        public readonly List<PilotAnalysisTrial> Trials = new List<PilotAnalysisTrial>();
        public readonly List<Dictionary<string, string>> Ratings = new List<Dictionary<string, string>>();
        public readonly List<Dictionary<string, string>> Blocks = new List<Dictionary<string, string>>();
        public readonly List<Dictionary<string, string>> ReplayEvents = new List<Dictionary<string, string>>();
        public readonly List<Dictionary<string, string>> EyeEvents = new List<Dictionary<string, string>>();
        public readonly List<PilotEyeSummary> Eye = new List<PilotEyeSummary>();
        public readonly List<PilotAoiSummary> Aoi = new List<PilotAoiSummary>();
        public readonly List<Dictionary<string, string>> EventDetails = new List<Dictionary<string, string>>();
        public readonly Dictionary<string, long> EventCounts = new Dictionary<string, long>();
        readonly Dictionary<string, PilotAnalysisTrial> byTrial = new Dictionary<string, PilotAnalysisTrial>(StringComparer.Ordinal);
        readonly Dictionary<string, PilotBlockAudit> attempts = new Dictionary<string, PilotBlockAudit>(StringComparer.Ordinal);
        readonly Dictionary<string, PilotEyeSummary> eyeGroups = new Dictionary<string, PilotEyeSummary>(StringComparer.Ordinal);
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal static string Get(IDictionary<string, string> fields, string key)
        {
            string value;
            return fields.TryGetValue(key, out value) ? value ?? "" : "";
        }
        internal static double? Number(string text)
        {
            double value;
            return Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !Double.IsNaN(value) &&
                !Double.IsInfinity(value) ? value : (double?) null;
        }
        internal static bool? Boolean(string text)
        {
            bool value;
            return BooleanTry(text, out value) ? value : (bool?) null;
        }
        static bool BooleanTry(string text, out bool value)
        {
            return System.Boolean.TryParse(text, out value);
        }
        internal static string BlockKey(IDictionary<string, string> fields)
        {
            return Get(fields, "task") + "/" + Get(fields, "block_index") + "/" + Get(fields, "block_attempt");
        }
        public static PilotStudyAnalysis Read(Stream input, CancellationToken token)
        {
            if (input == null || !input.CanRead || input.CanWrite || !input.CanSeek || input.Position != 0 || input.Length > 8589934592L)
                throw new ArgumentException("Use a bounded, seekable, read-only pilot recording.");
            var analysis = new PilotStudyAnalysis();
            using (var digests = SHA256.Create())
            using (var reader = new StreamReader(input, Utf8, true, 65536, true))
            {
                var rows = new StudyDataReader.CsvRows(reader, token);
                var header = rows.NextChecked();
                if (header == null || String.Join(",", header) != PilotSessionRecorder.Header)
                    throw new InvalidDataException("Unsupported pilot CSV header.");
                string[] cells;
                while ((cells = rows.NextChecked()) != null)
                {
                    token.ThrowIfCancellationRequested();
                    if (analysis.Closed)
                        throw new InvalidDataException("Data appears after the recording footer.");
                    if (cells.Length != 16 || cells[0] != PilotSessionRecorder.Schema)
                        throw new InvalidDataException("Invalid pilot CSV row.");
                    long ordinal;
                    if (!Int64.TryParse(cells[1], NumberStyles.None, CultureInfo.InvariantCulture, out ordinal) || ordinal != analysis.RecordCount)
                        throw new InvalidDataException("Missing, repeated or unordered pilot record.");
                    if (analysis.RecordCount >= 25000000)
                        throw new InvalidDataException("Pilot record budget exceeded.");
                    var fields = Decode(cells[15]);
                    foreach (var pair in new[]{new[]{"participant_id",cells[3]},new[]{"session_id",cells[4]},new[]{"task",cells[6]},new[]{"phase",cells[7]},new[]{"condition",cells[8]},
                        new[]{"block_index",cells[9]},new[]{"block_attempt",cells[10]},new[]{"trial_id",cells[11]},new[]{"outcome",cells[12]},new[]{"correct",cells[13]},new[]{"rt_seconds",cells[14]}})
                    {
                        string expected = Get(fields, pair[0]);
                        if (expected.Length > 0 && "=+-@\t\r".IndexOf(expected[0]) >= 0)
                            expected = "'" + expected;
                        if (pair[1] != expected)
                            throw new InvalidDataException("Pilot readable/raw field mismatch: " + pair[0]);
                    }
                    double? time = Number(cells[5]);
                    if (!time.HasValue || time < 0)
                        throw new InvalidDataException("Invalid pilot process-clock time.");
                    string kind = cells[2];
                    fields["record_kind"] = kind;
                    fields["event_time_seconds"] = cells[5];
                    if (ordinal == 0)
                    {
                        if (kind != "manifest")
                            throw new InvalidDataException("Pilot manifest must be first.");
                        analysis.ParticipantId = Get(fields, "participant_id");
                        analysis.SessionId = Get(fields, "session_id");
                        if (String.IsNullOrWhiteSpace(analysis.ParticipantId) || String.IsNullOrWhiteSpace(analysis.SessionId))
                            throw new InvalidDataException("Missing pilot participant or session identity.");
                    }
                    else if (kind == "manifest")
                        throw new InvalidDataException("Duplicate pilot manifest.");
                    if (Get(fields, "participant_id") != analysis.ParticipantId || Get(fields, "session_id") != analysis.SessionId)
                        throw new InvalidDataException("Mixed pilot session identities.");
                    if (kind == "recording_closed")
                    {
                        if (Get(fields, "records_before_footer") != ordinal.ToString(CultureInfo.InvariantCulture))
                            throw new InvalidDataException("Pilot footer count mismatch.");
                        analysis.Closed = true;
                    }
                    analysis.Accept(kind, time.Value, fields, digests);
                    analysis.RecordCount++;
                }
            }
            if (!analysis.Closed)
                throw new InvalidDataException("Pilot recording has no confirmed close footer; retain its incomplete source for diagnosis.");
            analysis.Frames.Finish(analysis, token);
            analysis.Finish();
            return analysis;
        }
        static Dictionary<string, string> Decode(string payload)
        {
            var raw = Utf8.GetString(Convert.FromBase64String(payload));
            if (raw.Length > PilotSessionRecorder.MaximumRecordBytes)
                throw new InvalidDataException("Pilot payload too large.");
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in raw.Split('\n'))
            {
                if (line.Length == 0)
                    continue;
                int at = line.IndexOf(':');
                if (at < 0)
                    throw new InvalidDataException("Invalid pilot field encoding.");
                string name = Utf8.GetString(Convert.FromBase64String(line.Substring(0, at))), encoded = line.Substring(at + 1);
                string value = encoded == "~" ? null : Utf8.GetString(Convert.FromBase64String(encoded));
                if (name.Length == 0 || name.Length > 128 || fields.Count >= 256 || value != null && value.Length > 32768 || fields.ContainsKey(name))
                    throw new InvalidDataException("Invalid pilot field bounds or duplicate.");
                fields.Add(name, value);
            }
            return fields;
        }
        void Accept(string kind, double time, Dictionary<string, string> fields, SHA256 digests)
        {
            if (kind == "gaze_aoi")
                Frames.Observe(time, RecordCount, fields, digests);
            else
                Gaze.Accept(kind, time, fields);
            long count;
            EventCounts.TryGetValue(kind, out count);
            EventCounts[kind] = count + 1;
            if (kind != "eye_acquisition" && kind != "eye_observation" && kind != "gaze_aoi" && kind != "live_pose" && kind != "replay_observation")
            {
                if (EventDetails.Count >= 1000000)
                    throw new InvalidDataException("Pilot event-details budget exceeded.");
                EventDetails.Add(fields);
            }
            if (kind == "session_created")
            {
                if (Configuration.Count > 0)
                    throw new InvalidDataException("Duplicate pilot configuration.");
                foreach (var pair in fields)
                    Configuration[pair.Key] = pair.Value;
            }
            if (kind == "session_end")
                EndReason = Get(fields, "reason");
            if (kind == "trial_planned" || kind == "trial_presented" || kind == "trial_ended")
            {
                string id = Get(fields, "trial_id");
                if (id.Length == 0)
                    throw new InvalidDataException("Trial event lacks identity.");
                PilotAnalysisTrial trial;
                if (!byTrial.TryGetValue(id, out trial))
                {
                    trial = new PilotAnalysisTrial();
                    byTrial.Add(id, trial);
                    Trials.Add(trial);
                }
                else if (!SameIdentity(trial.Fields, fields))
                    throw new InvalidDataException("Pilot trial identity changed during a trial.");
                foreach (var item in fields)
                    trial.Fields[item.Key] = item.Value;
                if (kind == "trial_planned")
                    trial.Plans++;
                else if (kind == "trial_presented")
                    trial.Presentations++;
                else
                    trial.Terminals++;
            }
            if (kind == "rating")
                Ratings.Add(fields);
            if (kind == "block_completed" || kind == "block_interrupted")
                Blocks.Add(fields);
            if (kind.IndexOf("replay", StringComparison.OrdinalIgnoreCase) >= 0 || kind.IndexOf("yoked",
                StringComparison.OrdinalIgnoreCase) >= 0 || kind.IndexOf("trajectory", StringComparison.OrdinalIgnoreCase) >= 0)
                ReplayEvents.Add(fields);
            if (kind == "eye_status" || kind == "eye_availability" || kind == "live_eye_fallback" || kind == "live_eye_degradation" ||
                kind == "eye_capture_stopped" || kind == "eye_capture_issue" || kind == "eye_recording_window")
                EyeEvents.Add(fields);
            if (kind == "eye_acquisition" || kind == "eye_observation")
                AcceptEye(kind, time, fields);
        }
        void AcceptEye(string kind, double time, Dictionary<string, string> fields)
        {
            if (Get(fields, "learning_stage") != "formal")
                throw new InvalidDataException("Eye record appeared outside the declared formal window.");
            string phase = kind == "eye_acquisition" ? "NativeTimelineUnaligned" : Get(fields, "phase");
            if (phase.Length == 0)
                phase = "Unknown";
            string key = kind == "eye_acquisition" ? "native_unaligned/" + Get(fields,
                "capture_id") : kind + "/" + BlockKey(fields) + "/" + Get(fields, "condition") + "/" + phase;
            PilotEyeSummary group;
            if (!eyeGroups.TryGetValue(key, out group))
            {
                group = new PilotEyeSummary
                {
                    Kind = kind,
                    Task = Get(fields, "task"),
                    Phase = phase,
                    Condition = Get(fields, "condition"),
                    Block = Get(fields, "block_index"),
                    Attempt = Get(fields, "block_attempt"),
                    CaptureId = Get(fields, "capture_id")
                };
                eyeGroups.Add(key, group);
                Eye.Add(group);
            }
            group.Rows++;
            if (group.Previous.HasValue && time <= group.Previous)
                group.NonIncreasingTimes++;
            if (!group.First.HasValue)
                group.First = time;
            group.Last = time;
            group.Previous = time;
            string identity = Get(fields, "native_frame") + "/" + Get(fields, "native_timestamp");
            if (identity != "/")
            {
                if (identity == group.PreviousIdentity)
                    group.Duplicates++;
                else
                    group.NativeChanges++;
                group.PreviousIdentity = identity;
            }
            bool? valid = Boolean(Get(fields, "combined_direction_valid"));
            if (!valid.HasValue)
                valid = Boolean(Get(fields, "eye_valid"));
            if (kind == "eye_acquisition")
            {
                ulong mask;
                double? x = Number(Get(fields, "combined_direction_x")), y = Number(Get(fields, "combined_direction_y")),
                    z = Number(Get(fields, "combined_direction_z"));
                bool complete = UInt64.TryParse(Get(fields, "combined_validity_mask"), NumberStyles.None, CultureInfo.InvariantCulture,
                    out mask) && x.HasValue && y.HasValue && z.HasValue;
                if (Boolean(Get(fields, "combined_present")) == false || Boolean(Get(fields, "no_eye_data")) == true)
                    valid = false;
                else if (complete)
                    valid = valid == true && (mask & 2UL) != 0 && (x.Value * x.Value + y.Value * y.Value + z.Value * z.Value) > 1e-12;
                else if (valid != false)
                    valid = null;
            }
            if (valid == true)
                group.Valid++;
            else if (valid == false)
                group.Invalid++;
            else
                group.Unknown++;
            string calibration = Get(fields, "calibration");
            if (calibration.Length == 0)
                calibration = "Unknown";
            group.Review.Add(fields, calibration);
            long n;
            group.Calibration.TryGetValue(calibration, out n);
            group.Calibration[calibration] = n + 1;
        }
        static bool SameIdentity(Dictionary<string, string> first, Dictionary<string, string> current)
        {
            foreach (string key in new[] { "task", "condition", "block_index", "block_attempt", "original_block_index", "is_retest",
                "purpose", "learning_stage", "enrollment_slot", "trial_index" })
                if (Get(first, key) != Get(current, key))
                    return false;
            return true;
        }
        void PlanAudit()
        {
            string orders = Get(Configuration, "condition_orders");
            if (orders.Length == 0)
                return; // Preserve older exports with no declared schedule.
            int ordinal = 0;
            foreach (string order in orders.Split(';'))
            {
                string[] pair = order.Split(':');
                if (pair.Length != 2 || pair[0].Length == 0)
                    throw new InvalidDataException("Invalid pilot condition schedule.");
                foreach (string condition in pair[1].Split('/'))
                {
                    if (condition.Length == 0 || Audit.Any(b => b.Task == pair[0] && b.Condition == condition))
                        throw new InvalidDataException("Invalid or repeated scheduled condition.");
                    Audit.Add(new PilotBlockAudit
                    {
                        Task = pair[0],
                        Condition = condition,
                        Attempt = "1",
                        Planned = true,
                        Purpose = Get(Configuration, "purpose"),
                        OriginalIndex = (ordinal++).ToString(CultureInfo.InvariantCulture)
                    });
                }
            }
        }
        PilotBlockAudit BindAttempt(Dictionary<string, string> f)
        {
            string key = BlockKey(f), task = Get(f, "task"), condition = Get(f, "condition"), attempt = Get(f, "block_attempt");
            bool? retest = Boolean(Get(f, "is_retest"));
            PilotBlockAudit b;
            if (!attempts.TryGetValue(key, out b))
            {
                b = Audit.FirstOrDefault(x => x.Index == "" && x.Task == task && x.Condition == condition && x.Retest == retest);
                if (b == null)
                {
                    b = new PilotBlockAudit
                    {
                        Task = task,
                        Condition = condition,
                        Retest = retest == true,
                        Attempt = attempt,
                        Purpose = Get(f, "purpose"),
                        OriginalIndex = Get(f, "original_block_index")
                    };
                    if (Get(Configuration, "condition_orders").Length > 0 && !b.Retest)
                        b.Exclude("unscheduled_original");
                    Audit.Add(b);
                }
                b.Index = Get(f, "block_index");
                if (b.Index == "")
                    throw new InvalidDataException("Missing pilot block index.");
                attempts.Add(key, b);
            }
            if (b.Condition != condition || b.OriginalIndex != Get(f, "original_block_index") || b.Retest != retest ||
                attempt != (b.Retest ? "2" : "1") || b.Purpose != Get(f, "purpose") || task == "" || condition == "")
                b.Exclude("block_identity_mismatch");
            foreach (string field in new[] { "purpose", "enrollment_slot", "schema", "stimulus_version" })
                if (Get(Configuration, field) != "" && Get(f, field) != "" && Get(Configuration, field) != Get(f, field))
                    b.Exclude("configuration_mismatch");
            return b;
        }
        void FinishAttempt(PilotBlockAudit b, Dictionary<string, string> f)
        {
            if (b.Terminal != "")
                throw new InvalidDataException("Duplicate block terminal.");
            b.Terminal = Get(f, "record_kind");
            b.Reason = Get(f, "reason");
            if (b.Completed || Get(f, "phase") == "Formal")
                b.Formal = true;
            if (Get(f, "phase") == "Countdown")
                b.Countdown = true;
            if (b.Completed && Get(Configuration, "block_seconds") != "" &&
                Number(Get(f, "duration_seconds")) != Number(Get(Configuration, "block_seconds")))
                b.Exclude("block_duration_mismatch");
            if (b.Condition == "Live")
                ReadLiveStatus(b, f);
        }
        void ReadLiveStatus(PilotBlockAudit b, Dictionary<string, string> f)
        {
            bool? degraded = Boolean(Get(f, "live_degraded"));
            b.DegradedSeconds = Number(Get(f, "live_degraded_seconds"));
            b.DegradedEpisodes = Number(Get(f, "live_degraded_episodes"));
            b.FallbackSeconds = Number(Get(f, "live_fallback_seconds"));
            b.FallbackEpisodes = Number(Get(f, "live_fallback_episodes"));
            b.LiveDegraded = degraded.HasValue ? (degraded.Value ? "true" : "false") : "legacy_unknown";
            if (degraded == true)
                b.Exclude("live_degraded");
            else if ((!degraded.HasValue && (f.ContainsKey("live_degraded") || Get(Configuration, "live_eye_policy") == "head_forward_on_loss_v1")) ||
                b.DegradedSeconds > 0 || b.DegradedEpisodes > 0 || b.Exclusions.Contains("live_degraded"))
            {
                b.LiveDegraded = "unknown_conflict";
                b.Exclude("live_degradation_unverified");
            }
        }
        void BuildAudit()
        {
            PlanAudit();
            foreach (var f in EventDetails)
            {
                string kind = Get(f, "record_kind");
                if (kind == "session_end" && Get(f, "condition") == "Live" && f.ContainsKey("live_degraded"))
                {
                    PilotBlockAudit active;
                    if (attempts.TryGetValue(BlockKey(f), out active) && active.Formal && active.Terminal == "")
                        ReadLiveStatus(active, f);
                }
                bool trial = kind == "trial_planned" || kind == "trial_presented" || kind == "trial_ended";
                bool loss = kind == "eye_availability" && Get(f, "condition") == "Live" && Get(f, "phase") == "Formal" && Boolean(Get(f,
                    "available")) == false;
                bool degraded = kind == "live_eye_degradation" && Get(f, "condition") == "Live" && Boolean(Get(f, "active")) == true;
                if (!(trial && Get(f, "learning_stage") == "formal") && !loss && !degraded && kind != "block_prepared" &&
                    kind != "formal_countdown" &&
                    kind != "formal_begin" && kind != "block_interrupted" && kind != "block_completed" && kind != "replacement_queued")
                    continue;
                var b = BindAttempt(f);
                if (kind == "block_prepared")
                    b.Prepared = true;
                if (kind == "formal_countdown")
                    b.Countdown = true;
                if (kind == "formal_begin" || trial)
                    b.Formal = true;
                if (kind == "formal_begin" || kind == "block_completed" || kind == "block_interrupted")
                {
                    b.Start = b.Start ?? Number(Get(f, "formal_start_seconds")) ?? (kind == "formal_begin" ? Number(Get(f,
                        "event_time_seconds")) : null);
                    b.End = b.End ?? Number(Get(f, "deadline_seconds"));
                    var at = Number(Get(f, "event_time_seconds"));
                    if (kind == "block_interrupted" && at.HasValue && (!b.End.HasValue || at < b.End))
                        b.End = at;
                    if (kind == "block_completed" && !b.End.HasValue)
                        b.End = (b.Start + Number(Get(f, "duration_seconds"))) ?? at;
                }
                if (loss)
                    b.AvailabilityLosses.Add(Get(f, "reason"));
                if (degraded)
                    b.Exclude("live_degraded");
                if (kind == "block_interrupted" || kind == "block_completed")
                    FinishAttempt(b, f);
                if (kind == "replacement_queued")
                    Audit.Add(new PilotBlockAudit
                    {
                        Task = b.Task,
                        Condition = b.Condition,
                        OriginalIndex = b.OriginalIndex,
                        Attempt = "2",
                        Purpose = b.Purpose,
                        Retest = true,
                        Queued = true
                    });
            }
            foreach (var group in Audit.Where(b => !b.Retest).GroupBy(b => new { b.Task, b.Condition }).Where(g => g.Count() > 1))
                foreach (var b in group)
                    b.Exclude("ambiguous_original");
            foreach (var q in Eye.Where(x => x.Kind == "eye_observation" && x.Phase == "Formal"))
            {
                PilotBlockAudit b;
                if (!attempts.TryGetValue(q.Task + "/" + q.Block + "/" + q.Attempt, out b) || b.Condition != q.Condition)
                    continue;
                b.EyeRows += q.Rows;
                b.EyeInvalid += q.Invalid;
                b.EyeUnknown += q.Unknown;
            }
        }
        void Finish()
        {
            BuildAudit();
            foreach (var b in Audit)
            {
                PilotRatingReview.Inspect(this, b);
                b.Replay.Inspect(this, b);
            }
            foreach (var q in Eye)
                q.Review.Close(this, q);
            var eyeEvents = EyeEvents.ToLookup(f => BlockKey(f));
            foreach (var b in Audit.Where(x => x.Condition == "Live" && x.Formal))
                b.Fallback.Inspect(b, eyeEvents[b.Task + "/" + b.Index + "/" + b.Attempt]);
            foreach (var trial in Trials)
            {
                if (trial.Get("learning_stage") == "formal")
                    trial.Block = attempts[BlockKey(trial.Fields)];
                trial.CompletedBlock = trial.Block != null && trial.Block.Completed;
                trial.Original = Boolean(trial.Get("is_retest")) == false;
                if (trial.Plans != 1)
                    trial.Flags.Add("plan_count");
                if (trial.Presentations != 1)
                    trial.Flags.Add("presentation_count");
                if (trial.Terminals != 1)
                    trial.Flags.Add("terminal_count");
                double? onset = Number(trial.Get("onset_seconds")), response = Number(trial.Get("response_seconds")), rt = trial.ReactionSeconds;
                string outcome = trial.Get("outcome"), task = trial.Get("task");
                bool? derived = null;
                if (outcome == "Responded")
                {
                    if (trial.Get("response").Length == 0)
                        trial.Flags.Add("response_missing");
                    if (task == "VisualSearch")
                    {
                        try
                        {
                            var layout = VisualSearchTrial.Parse(trial.Get("visual_search_layout"));
                            if (layout.TargetId != trial.Get("target_id") ||
                                layout.SetSize.ToString(CultureInfo.InvariantCulture) != trial.Get("set_size") ||
                                layout.FindItem(trial.Get("response")) == null)
                                trial.Flags.Add("layout_response_conflict");
                            else
                                derived = trial.Get("response") == layout.TargetId;
                        }
                        catch (ArgumentException) { trial.Flags.Add("layout_invalid"); }
                    }
                    else
                    {
                        string expected = task == "InkColour" ? trial.Get("ink") : task == "WordMeaning" ? trial.Get("word") : trial.Get("expected_pad");
                        if (task == "SameDirection" || task == "OppositeDirection")
                        {
                            PilotDirection direction;
                            if (!Enum.TryParse(trial.Get("direction"), out direction) || !Enum.IsDefined(typeof(PilotDirection),
                                trial.Get("direction")))
                                trial.Flags.Add("direction_invalid");
                            else
                            {
                                string derivedExpected = ((PilotDirection) (((int) direction + (task == "OppositeDirection" ? 2 : 0)) % 4)).ToString();
                                if (expected != derivedExpected)
                                    trial.Flags.Add("mapping_conflict");
                                expected = derivedExpected;
                            }
                            if (trial.Get("response") != "" && !Enum.IsDefined(typeof(PilotDirection), trial.Get("response")))
                                trial.Flags.Add("response_invalid");
                        }
                        else if (task == "InkColour" || task == "WordMeaning")
                        {
                            string ink = trial.Get("ink"), word = trial.Get("word");
                            if (!Enum.IsDefined(typeof(Colour), ink) || !Enum.IsDefined(typeof(Colour), word))
                                trial.Flags.Add("colour_invalid");
                            else if (trial.Get("congruent") != "" && Boolean(trial.Get("congruent")) != (ink == word))
                                trial.Flags.Add("congruency_conflict");
                            if (trial.Get("response") != "" && !Enum.IsDefined(typeof(Colour), trial.Get("response")))
                                trial.Flags.Add("response_invalid");
                        }
                        else
                            trial.Flags.Add("task_unknown");
                        if (trial.Get("expected_answer") != "" && trial.Get("expected_answer") != expected)
                            trial.Flags.Add("answer_key_conflict");
                        if (expected.Length == 0)
                            trial.Flags.Add("expected_missing");
                        else
                            derived = expected == trial.Get("response");
                    }
                    if (!derived.HasValue || derived != trial.Correct)
                        trial.Flags.Add("score_conflict");
                    if (!onset.HasValue || !response.HasValue || !rt.HasValue || onset < 0 || response < 0 || rt < 0 ||
                        Math.Abs((response.Value - onset.Value) - rt.Value) > 1e-6)
                        trial.Flags.Add("rt_inconsistent");
                }
                else if (outcome == "TimedOut")
                {
                    if (task != "VisualSearch" || trial.Correct != false)
                        trial.Flags.Add("timeout_invalid");
                }
                else if (outcome == "Censored" || outcome == "Interrupted" || outcome == "Pending")
                {
                    if (trial.Correct.HasValue)
                        trial.Flags.Add("censored_score_present");
                }
                else
                    trial.Flags.Add("outcome_unknown");
                // Both block summaries and per-trial exports consume these exact decisions.
                trial.DescriptiveAccuracyReason = trial.Block == null ? "outside_formal" :
                    trial.Flags.Count > 0 ? String.Join(";", trial.Flags) :
                    outcome != "Responded" && outcome != "TimedOut" ? outcome :
                    !trial.Correct.HasValue ? "score_unknown" : "";
                trial.DescriptiveAccuracyIncluded = trial.DescriptiveAccuracyReason == "";
                trial.DescriptiveRtReason = !trial.DescriptiveAccuracyIncluded ? trial.DescriptiveAccuracyReason :
                    outcome != "Responded" ? outcome : trial.Correct != true ? "incorrect" : !(rt > 0) ? "nonpositive_rt" : "";
                trial.DescriptiveRtIncluded = trial.DescriptiveRtReason == "";
                trial.AccuracyIncluded = trial.DescriptiveAccuracyIncluded && trial.Block.Primary;
                trial.RtIncluded = trial.DescriptiveRtIncluded && trial.Block.Primary;
            }
            foreach (var group in Trials.Where(t => t.Block != null).GroupBy(t => t.Block))
                group.Key.Behaviour.AddRange(group.GroupBy(PilotBehaviour.Level).Select(g => new PilotBehaviour(g)));
        }
    }
}
#endif
