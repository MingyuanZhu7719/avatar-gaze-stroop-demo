#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using static AvatarStroop.Runtime.PilotStudyAnalysis;

namespace AvatarStroop.Runtime
{
    // One instance per verified participant/session. Keep a digest and the
    // first observation, not the large wire payload. Resolve only at EOF:
    // a later non-adjacent callback may invalidate an apparent first hit.
    internal sealed class PilotFrameReview
    {
        internal const string Method = "render_frame_first_v2";
        internal sealed class Entry
        {
            internal long Ordinal;
            internal int? Id;
            internal byte[] Digest;
            internal string Reason, IdIssue;
            internal PilotGazeAnalysis.Frame Frame;
            internal bool Conflict, Repeated;
            internal double? HeadY, AvatarEyeY;
        }

        internal sealed class Stream
        {
            internal readonly Dictionary<int, Entry> Index = new Dictionary<int, Entry>();
            internal readonly List<Entry> Ordered = new List<Entry>();
            internal readonly PilotAoiSummary Aoi = new PilotAoiSummary();
            internal string Phase, Camera, View;
            internal readonly HashSet<string> TrackingFrames = new HashSet<string>(StringComparer.Ordinal);
            internal long HeightPairs;
            internal double HeadSum, EyeSum;
            internal double? MeanHeadY => HeightPairs>0?(double?)(HeadSum/HeightPairs):null;
            internal double? MeanEyeY => HeightPairs>0?(double?)(EyeSum/HeightPairs):null;
            internal double? MeanHeightDelta => MeanEyeY-MeanHeadY;
            internal double? RecordedHz;
            internal long Raw, Known, Redundant, Repeated, Conflicts, Missing, Invalid, Regressions, TimeReversals, Ties;
            internal int Largest = -1;
            internal bool Selected;
            internal bool Legacy => Raw == Missing;
            internal bool HasContext => Aoi.Task != "" && Aoi.Condition != "" && Aoi.Block != "" && Aoi.Attempt != "" && Phase != "";
            internal string Policy => Legacy ? "legacy_rows_independent_frames_unknown" : Method;
            internal string Status => !HasContext ? "missing_context" : Phase != "Formal" ? "outside_formal" :
                !Selected ? "other_or_ambiguous_view" : Regressions > 0 || TimeReversals > 0 ? "check_clock" :
                Legacy ? "unknown_frame_count" : Missing + Invalid > 0 ? "partial_frame_identity" : "selected";
        }

        internal sealed class Anomaly
        {
            internal Stream Group;
            internal long First, Current;
            internal string Frame, Reason;
        }
        readonly Dictionary<object, Stream> streams = new Dictionary<object, Stream>();
        internal readonly List<Stream> Groups = new List<Stream>();
        internal readonly List<Anomaly> Issues = new List<Anomaly>();

        // These fields describe the callback only. All other fields, including
        // geometry, validity, revisions, trial and native sample, must agree.
        static byte[] Digest(SHA256 hash, Dictionary<string, string> fields)
        {
            var text = new StringBuilder();
            foreach (var name in fields.Keys.OrderBy(x => x, StringComparer.Ordinal))
            {
                if (name == "event_time_seconds" || name == "render_unity_seconds" ||
                    name == "render_stereo_eye" || name == "render_callback_index")
                    continue;
                string value = fields[name];
                text.Append(name.Length).Append(':').Append(name)
                    .Append(value == null ? -1 : value.Length).Append(':').Append(value);
            }
            return hash.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()));
        }

        void Note(Stream group, string id, long first, long current, string reason)
        {
            Issues.Add(new Anomaly { Group = group, Frame = id, First = first, Current = current, Reason = reason });
        }

        internal void Observe(double time, long ordinal, Dictionary<string, string> f, SHA256 hash)
        {
            var k = new
            {
                Task = Get(f, "task"),
                Condition = Get(f, "condition"),
                Block = Get(f, "block_index"),
                Attempt = Get(f, "block_attempt"),
                Phase = Get(f, "phase"),
                Camera = Get(f, "render_camera_id"),
                View = Get(f, "analysis_view")
            };
            Stream group;
            if (!streams.TryGetValue(k, out group))
            {
                group = new Stream { Phase = k.Phase, Camera = k.Camera, View = k.View };
                var q = group.Aoi;
                q.Task = k.Task;
                q.Condition = k.Condition;
                q.Block = k.Block;
                q.Attempt = k.Attempt;
                q.Purpose = Get(f, "purpose");
                streams.Add(k, group);
                Groups.Add(group);
            }
            group.Raw++;
            // Before the studio update geometry_version named the tracking
            // frame. Newer scenes identify their visible art separately.
            string tracking=Get(f, "tracking_frame");
            if(!f.ContainsKey("tracking_frame")) tracking=Get(f,"geometry_version");
            if(tracking!="") group.TrackingFrames.Add(tracking);
            string raw = Get(f, "render_frame");
            int id;
            Entry first;
            var entry = new Entry { Ordinal = ordinal };
            if (!Int32.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out id))
            {
                if (raw.Length == 0)
                {
                    group.Missing++;
                    entry.IdIssue = "missing_render_frame";
                }
                else
                {
                    group.Invalid++;
                    entry.IdIssue = raw.StartsWith("-", StringComparison.Ordinal) ? "negative_render_frame" :
                        raw.All(c => c >= '0' && c <= '9') ? "overflow_render_frame" : "malformed_render_frame";
                }
                Note(group, raw, ordinal, ordinal, entry.IdIssue);
            }
            else
            {
                entry.Id = id;
                entry.Digest = Digest(hash, f);
                if (group.Index.TryGetValue(id, out first))
                {
                    group.Redundant++;
                    if (!first.Repeated)
                    {
                        first.Repeated = true;
                        group.Repeated++;
                    }
                    if (!first.Digest.SequenceEqual(entry.Digest))
                    {
                        if (!first.Conflict)
                            group.Conflicts++;
                        first.Conflict = true;
                        Note(group, raw, first.Ordinal, ordinal, "conflicting_payload");
                    }
                    return;
                }
                if (id < group.Largest)
                {
                    group.Regressions++;
                    Note(group, raw, ordinal, ordinal, "render_frame_regression");
                }
                group.Largest = Math.Max(id, group.Largest);
                group.Known++;
                group.Index.Add(id, entry);
            }
            if (group.Ordered.Count > 0)
            {
                var previous = group.Ordered[group.Ordered.Count - 1];
                if (time < previous.Frame.Time)
                {
                    group.TimeReversals++;
                    Note(group, raw, previous.Ordinal, ordinal, "time_regression");
                }
                else if (time == previous.Frame.Time)
                    group.Ties++;
            }
            entry.Frame = PilotGazeAnalysis.ReadFrame(time, f);
            // Headset-centre and rendered avatar coordinates remain descriptive
            // even if measured gaze is invalid. No angles are reconstructed.
            if(group.Phase=="Formal"&&group.Aoi.Condition!="NoAvatar"&&
                Boolean(Get(f,"avatar_visible"))==true&&
                PilotGazeAnalysis.Vector(Get(f,"world_origin"),out var head)&&
                PilotGazeAnalysis.Vector(Get(f,"avatar_eye_origin"),out var eye))
            {
                entry.HeadY=head.Y;
                entry.AvatarEyeY=eye.Y;
            }
            entry.Reason = Get(f, "aoi_reason");
            group.Ordered.Add(entry);
        }

        // Only one camera stream may drive time integrals in a block. An
        // ambiguous view stays in QC instead of being interleaved by time.
        internal void Finish(PilotStudyAnalysis a, CancellationToken token)
        {
            foreach (var set in Groups.Where(x => x.Phase == "Formal" && x.HasContext)
                .GroupBy(x => new { x.Aoi.Task, x.Aoi.Condition, x.Aoi.Block, x.Aoi.Attempt }))
            {
                var candidates = set.Where(x => x.View == PilotRenderGate.View).ToArray();
                if (candidates.Length == 0)
                    candidates = set.Where(x => x.View == "").ToArray();
                if (candidates.Length == 1)
                    candidates[0].Selected = true;
            }
            foreach (var group in Groups)
            {
                token.ThrowIfCancellationRequested();
                var q = group.Aoi;
                q.Raw = group.Raw;
                q.Policy = group.Policy;
                PilotGazeAnalysis.Block block = null;
                if (group.Selected)
                {
                    a.Aoi.Add(q);
                    block = a.Gaze.GetBlock(q.Task, q.Block, q.Attempt, q.Condition);
                    block.Render = group;
                    block.Unordered = group.TimeReversals > 0 || group.Regressions > 0;
                }
                foreach (var e in group.Ordered)
                {
                    var frame = e.Frame;
                    string reason = e.Reason;
                    if (e.Conflict || (e.IdIssue != null && !group.Legacy) || !group.HasContext)
                    {
                        frame = new PilotGazeAnalysis.Frame { Time = frame.Time };
                        reason = e.Conflict ? "conflicting_payload" : !group.HasContext ? "missing_context" : e.IdIssue;
                    }
                    else if(e.HeadY.HasValue&&e.AvatarEyeY.HasValue)
                    {
                        group.HeightPairs++;
                        group.HeadSum+=e.HeadY.Value;
                        group.EyeSum+=e.AvatarEyeY.Value;
                    }
                    q.Observations++;
                    long n;
                    q.Reasons.TryGetValue(reason, out n);
                    q.Reasons[reason] = n + 1;
                    if (group.Phase != "Formal" || !frame.Participant)
                        q.Unavailable++;
                    else
                    {
                        q.Eligible++;
                        if (frame.Board)
                            q.TaskHits++;
                        else if (frame.Eyes)
                            q.EyeHits++;
                        else if (frame.Face)
                            q.FaceHits++;
                        else
                            q.Other++;
                    }
                    if (block != null)
                        block.Frames.Add(frame);
                }
                if (!group.Legacy && group.Missing + group.Invalid + group.Regressions + group.TimeReversals == 0 &&
                    group.Ordered.Count > 1)
                {
                    double span = group.Ordered[group.Ordered.Count - 1].Frame.Time - group.Ordered[0].Frame.Time;
                    if (span > 0) group.RecordedHz = (group.Ordered.Count - 1) / span;
                }
                group.Index.Clear();
                group.Ordered.Clear();
            }
            streams.Clear();
        }

        // The recorder reports a single set of counters at close. Check the
        // whole file, including observations outside formal blocks.
        internal static string CallbackStatus(PilotStudyAnalysis a)
        {
            var events = a.EventDetails.Where(f => Get(f, "record_kind") == "render_callback_summary").Take(2).ToArray();
            if (events.Length == 0)
                return "not_recorded";
            if (events.Length > 1)
                return "multiple_summaries";
            var fields = events[0];
            string[] keys ={"authorized_callbacks","accepted_rows","duplicate_skipped","unmatched_render","enqueue_failed",
                "left_callbacks","right_callbacks","mono_callbacks","other_callbacks","max_callbacks_per_frame"};
            var n = new long[keys.Length];
            for (int i = 0; i < keys.Length; i++)
                if (!Int64.TryParse(Get(fields, keys[i]), NumberStyles.None, CultureInfo.InvariantCulture, out n[i]))
                    return "invalid_counters";
            if (n[0] != (decimal) n[1] + n[2] + n[3] + n[4] || n[0] != (decimal) n[5] + n[6] + n[7] + n[8] ||
                n[9] > n[0] || (n[0] > 0 && n[9] == 0))
                return "invalid_counters";
            if (n[1] != a.Frames.Groups.Sum(g => g.Raw))
                return "row_count_mismatch";
            if (n[4] > 0)
                return "enqueue_failed";
            if (Get(fields, "analysis_view") != PilotRenderGate.View ||
                a.Frames.Groups.Any(g => g.View != PilotRenderGate.View || g.Camera == ""))
                return "view_mismatch";
            if (a.Frames.Groups.Any(g => g.Redundant + g.Missing + g.Invalid > 0))
                return "check_frame_identity";
            return "matched";
        }

        internal static void Write(IEnumerable<PilotStudyAnalysis> analyses, string output, CancellationToken token)
        {
            var callbacks = new StudyAnalysisFiles.Table("participant_id", "session_id", "status", "analysis_view", "raw_aoi_rows",
                "authorized_callbacks", "accepted_rows", "duplicate_skipped", "unmatched_render", "enqueue_failed",
                "left_callbacks", "right_callbacks", "mono_callbacks", "other_callbacks", "max_callbacks_per_frame");
            var qc = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index", "block_attempt",
                "phase", "analysis_view", "render_camera_id", "method", "stream_status", "selected", "raw_rows", "unique_frames",
                "duplicate_rows", "repeated_frames", "conflict_frames", "missing_frame_rows", "invalid_frame_rows",
                "frame_regressions", "time_regressions", "equal_timestamps", "eligible", "task_hits", "eye_hits", "remaining_face_hits",
                "other_hits", "unavailable", "outside_formal_rows", "purpose",
                "recorded_frame_hz", "paired_height_rows", "participant_mean_y_m", "avatar_eye_mean_y_m", "avatar_minus_head_mean_m");
            var issues = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index", "block_attempt",
                "phase", "analysis_view", "render_camera_id", "render_frame", "first_sequence", "sequence", "reason");
            foreach (var a in analyses)
            {
                token.ThrowIfCancellationRequested();
                string status = CallbackStatus(a);
                foreach (var f in a.EventDetails.Where(e => Get(e, "record_kind") == "render_callback_summary")
                    .DefaultIfEmpty(new Dictionary<string, string>()))
                    callbacks.Add(a.ParticipantId, a.SessionId, status, Get(f, "analysis_view"), a.Frames.Groups.Sum(g => g.Raw),
                        Get(f, "authorized_callbacks"), Get(f, "accepted_rows"), Get(f, "duplicate_skipped"), Get(f, "unmatched_render"),
                        Get(f, "enqueue_failed"), Get(f, "left_callbacks"), Get(f, "right_callbacks"), Get(f, "mono_callbacks"),
                        Get(f, "other_callbacks"), Get(f, "max_callbacks_per_frame"));
                foreach (var g in a.Frames.Groups)
                {
                    var q = g.Aoi;
                    bool formal = g.Phase == "Formal", face = formal && q.Condition != "NoAvatar";
                    qc.Add(a.ParticipantId, a.SessionId, q.Task, q.Condition, q.Block, q.Attempt, g.Phase, g.View, g.Camera, g.Policy,
                        g.Status, g.Selected, g.Raw, g.Legacy ? (long?) null : g.Known, g.Legacy ? (long?) null : g.Redundant,
                        g.Legacy ? (long?) null : g.Repeated, g.Legacy ? (long?) null : g.Conflicts, g.Missing, g.Invalid,
                        g.Legacy ? (long?) null : g.Regressions, g.TimeReversals, g.Ties, formal ? (long?) q.Eligible : null,
                            formal ? (long?) q.TaskHits : null,
                        face ? (long?) q.EyeHits : null, face ? (long?) q.FaceHits : null, formal ? (long?) q.Other : null,
                            formal ? (long?) q.Unavailable : null,
                        formal ? 0 : g.Raw, q.Purpose, g.RecordedHz, g.HeightPairs, g.MeanHeadY, g.MeanEyeY, g.MeanHeightDelta);
                }
                foreach (var issue in a.Frames.Issues)
                {
                    var g = issue.Group;
                    var q = g.Aoi;
                    issues.Add(a.ParticipantId, a.SessionId, q.Task, q.Condition, q.Block, q.Attempt, g.Phase, g.View, g.Camera, issue.Frame,
                        issue.First, issue.Current, issue.Reason);
                }
            }
            callbacks.Save(output, "render_callbacks.csv");
            qc.Save(output, "frame_qc.csv");
            issues.Save(output, "frame_anomalies.csv");
        }
    }
}
#endif
