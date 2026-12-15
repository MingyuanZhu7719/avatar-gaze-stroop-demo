#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AvatarStroop.Core;
using static AvatarStroop.Runtime.PilotStudyAnalysis;

namespace AvatarStroop.Runtime
{
    // Exploratory participant-view proxies. All durations use a single local
    // process clock. No extrapolation past the last row or through missing data.
    internal sealed class PilotGazeAnalysis
    {
        const double ConeDegrees = 8, Gap = .1, Dwell = .1, WindowStart = .3, WindowEnd = 2, Shift = 5;
        const double Degrees = 180 / Math.PI;
        internal struct Frame
        {
            internal double Time;
            internal bool Participant, Board, Face, Eyes, Avatar, Toward, Fallback;
            internal Vec3 Eye, Head;
        }

        internal sealed class Block
        {
            internal readonly List<Frame> Frames = new List<Frame>();
            internal readonly PilotLiveQuality Live = new PilotLiveQuality();
            internal readonly List<WindowReview> Windows = new List<WindowReview>();
            internal PilotFrameReview.Stream Render;
            internal string Clip = "";
            internal bool Unordered;
            internal double? Start, End;
            internal Summary Metrics;
        }
        readonly Dictionary<object, Block> blocks = new Dictionary<object, Block>();
        internal Block GetBlock(string task, string index, string attempt, string condition)
        {
            var key = new
            {
                task,
                index,
                attempt,
                condition
            };
            Block b;
            if (!blocks.TryGetValue(key, out b))
                blocks.Add(key, b = new Block());
            return b;
        }
        internal static bool Vector(string s, out Vec3 v)
        {
            v = new Vec3();
            var parts = s.Split('/');
            if (parts.Length != 3)
                return false;
            var x = Number(parts[0]);
            var y = Number(parts[1]);
            var z = Number(parts[2]);
            if (!x.HasValue || !y.HasValue || !z.HasValue)
                return false;
            v = new Vec3(x.Value, y.Value, z.Value);
            return true;
        }
        static double Angle(Vec3 a, Vec3 b)
        {
            double cosine = Vec3.Dot(a, b) / Math.Sqrt(a.LengthSquared * b.LengthSquared);
            return Math.Acos(Math.Min(1, Math.Max(-1, cosine))) * Degrees;
        }
        internal void Accept(string kind, double time, Dictionary<string, string> f)
        {
            if ((kind != "gaze_aoi" && kind != "live_pose" && kind != "replay_started") || Get(f, "phase") != "Formal")
                return;
            Block b = GetBlock(Get(f, "task"), Get(f, "block_index"), Get(f, "block_attempt"), Get(f, "condition"));
            if (kind == "replay_started")
            {
                b.Clip = Get(f, "clip_id");
                return;
            }
            if (kind == "live_pose")
            {
                b.Live.Observe(time, f);
                return;
            }
            if (b.Frames.Count > 0 && time < b.Frames[b.Frames.Count - 1].Time)
                b.Unordered = true;
            b.Frames.Add(ReadFrame(time, f));
        }
        internal static Frame ReadFrame(double time, Dictionary<string, string> f)
        {
            string condition = Get(f, "condition");
            string area = Get(f, "aoi_category");
            var r = new Frame
            {
                Time = time,
                Board = area == "task",
                Eyes = area == "eyes",
                Face = area == "eyes" ||
                area == "remaining_face" || area == "face_remaining"
            };
            r.Participant = Get(f, "aoi_schema") == "pilot-exclusive-surface-proxy-v1" && Get(f, "aoi_reason") == "valid_surface_proxy" &&
                Boolean(Get(f, "participant_eye_valid")) != false && (r.Board || r.Face || area == "other") &&
                (!r.Face || condition != "NoAvatar" && Boolean(Get(f, "avatar_visible")) == true);
            Vec3 origin, target;
            r.Fallback = Get(f, "avatar_gaze_mode") == "head_forward" ||
                (condition == "Live" && Boolean(Get(f, "network_hold")) == true);
            if (condition != "NoAvatar" && !r.Fallback && Boolean(Get(f, "avatar_visible")) == true &&
                Boolean(Get(f, "avatar_gaze_valid")) == true && Vector(Get(f, "avatar_eye_origin"), out origin) &&
                Vector(Get(f, "world_origin"), out target) && Vector(Get(f, "avatar_gaze_direction"), out r.Eye) &&
                Vector(Get(f, "avatar_head_forward"), out r.Head) && r.Eye.IsUnit && r.Head.IsUnit)
            {
                var axis = new Vec3(target.X - origin.X, target.Y - origin.Y, target.Z - origin.Z);
                r.Avatar = axis.IsFinite && axis.LengthSquared > .0001 && axis.LengthSquared < 1e6;
                r.Toward = r.Avatar && Angle(r.Eye, axis) <= ConeDegrees;
            }
            return r;
        }

        static bool Continuous(Frame a, Frame b) => b.Time > a.Time && b.Time - a.Time <= Gap + 1e-9;
        internal sealed class Summary
        {
            internal double Avatar, Toward, Participant, Face, Joint, Mutual, HeadDegrees, EyeDegrees, GapSeconds, Fallback;
            internal int Entries, Looks, Eligible, Replies, ShiftEligible, ShiftReplies;
        }
        internal static Summary Measure(Block b, Action<double, double, string, double?> report)
        {
            var s = b.Metrics = new Summary();
            b.Windows.Clear();
            if (b.Unordered)
                return s;
            var rows = b.Frames;
            double board = double.NegativeInfinity, lastLook = double.NegativeInfinity;
            for (int i = 0; i + 1 < rows.Count; i++)
            {
                Frame a = rows[i], next = rows[i + 1];
                double dt = next.Time - a.Time;
                if (!Continuous(a, next))
                {
                    if (dt > 0)
                        s.GapSeconds += dt;
                    board = double.NegativeInfinity;
                    continue;
                }
                if (a.Fallback)
                    s.Fallback += dt;
                if (a.Avatar && next.Avatar)
                {
                    s.Avatar += dt;
                    if (a.Toward)
                        s.Toward += dt;
                    if (!a.Toward && next.Toward)
                        s.Entries++;
                    s.HeadDegrees += Angle(a.Head, next.Head);
                    s.EyeDegrees += Angle(a.Eye, next.Eye);
                    if (a.Participant && next.Participant)
                    {
                        s.Joint += dt;
                        if (a.Face && a.Toward)
                            s.Mutual += dt;
                    }
                }
                if (a.Participant && next.Participant)
                {
                    s.Participant += dt;
                    if (a.Face)
                        s.Face += dt;
                }
                if (!a.Participant)
                {
                    board = double.NegativeInfinity;
                    continue;
                }
                if (a.Board)
                    board = a.Time;
                if (!a.Face || a.Time - board > .5)
                    continue;
                board = double.NegativeInfinity;
                if (a.Time - lastLook < WindowEnd || !FaceHeld(rows, i))
                    continue;
                lastLook = a.Time;
                s.Looks++;
                foreach (double shift in new[] { 0d, Shift })
                {
                    var window = Window(b, i, shift);
                    b.Windows.Add(window);
                    double? latency = window.Latency;
                    string result = window.Status;
                    if (report != null)
                        report(a.Time, shift, result, latency);
                    if (result != "response" && result != "no_response")
                        continue;
                    if (shift == 0)
                    {
                        s.Eligible++;
                        if (latency.HasValue)
                            s.Replies++;
                    }
                    else
                    {
                        s.ShiftEligible++;
                        if (latency.HasValue)
                            s.ShiftReplies++;
                    }
                }
            }
            return s;
        }
        static bool FaceHeld(List<Frame> rows, int start)
        {
            for (int i = start; i < rows.Count; i++)
            {
                if (!rows[i].Participant || !rows[i].Face || i > start && !Continuous(rows[i - 1], rows[i]))
                    return false;
                if (rows[i].Time - rows[start].Time >= Dwell - 1e-9)
                    return true;
            }
            return false;
        }
        internal sealed class WindowReview
        {
            internal string Status, Reason;
            internal double Initiation, Shift, Target, RequiredEnd, Observed, ValidSeconds, MaxGap;
            internal int Invalid, Frames;
            internal double? Latency;
            internal WindowReview Set(string status, string reason)
            {
                Status = status;
                Reason = reason;
                return this;
            }
        }

        // Score only a fully observed window, even if a response appeared early.
        // Count invalid frames up to the specified endpoint, not just to the first loss.
        internal static WindowReview Window(Block block, int start, double shift)
        {
            var rows = block.Frames;
            double target = rows[start].Time + shift, end = target + WindowEnd + Dwell;
            var w = new WindowReview { Initiation = rows[start].Time, Shift = shift, Target = target, RequiredEnd = end };
            if (target < block.Start || target >= block.End)
                return w.Set("out_of_block", "start_outside_block");
            int first = start;
            while (first < rows.Count && rows[first].Time < target)
                first++;
            if (first == rows.Count || rows[first].Time >= block.End)
                return end > block.End ? w.Set("censored", "block_end") : w.Set("missing_window", "no_start_sample");
            double? entered = null, hit = null;
            double firstGap = rows[first].Time - target;
            w.MaxGap = firstGap;
            bool covered = false, discontinuous = false, invalid = false;
            for (int i = first; i < rows.Count; i++)
            {
                Frame r = rows[i];
                if (r.Time > block.End)
                    break;
                double elapsed = r.Time - target;
                if (r.Time <= end + 1e-9)
                {
                    w.Frames++;
                    if (!r.Avatar)
                        w.Invalid++;
                }
                if (!r.Avatar)
                    invalid = true;
                w.Observed = Math.Min(WindowEnd + Dwell, elapsed);
                if (i > first)
                {
                    Frame prev = rows[i - 1];
                    w.MaxGap = Math.Max(w.MaxGap, r.Time - prev.Time);
                    if (!Continuous(prev, r))
                        discontinuous = true;
                    else if (prev.Avatar && r.Avatar)
                        w.ValidSeconds += Math.Max(0, Math.Min(end, r.Time) - prev.Time);
                    if (!r.Toward)
                        entered = null;
                    else if (!entered.HasValue)
                        entered = elapsed;
                    else if (!hit.HasValue && elapsed - entered.Value >= Dwell - 1e-9 && entered.Value >= WindowStart - 1e-9 &&
                        entered.Value <= WindowEnd + 1e-9)
                        hit = entered;
                }
                if (r.Time >= end - 1e-9)
                {
                    covered = true;
                    break;
                }
            }
            if (firstGap > Gap + 1e-9)
                return w.Set("missing_window", "start_gap");
            if (!rows[first].Avatar)
                return w.Set("missing_window", "invalid_start");
            if (rows[first].Toward)
                return w.Set("already_toward", "already_toward");
            if (end > block.End + 1e-9)
                return w.Set("censored", "block_end");
            if (discontinuous)
                return w.Set("missing_window", "sample_gap");
            if (invalid)
                return w.Set("missing_window", "invalid_inside");
            if (!covered)
                return w.Set("censored", "recording_tail");
            w.Latency = hit;
            return w.Set(hit.HasValue ? "response" : "no_response", "");
        }
        static double? Ratio(double n, double d) => d > 0 ? (double?) (n / d) : null;
        internal static void Write(IEnumerable<PilotStudyAnalysis> analyses, string output, CancellationToken token)
        {
            var distribution = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index",
                "block_attempt", "purpose", "status", "live_degraded", "clip_id", "proxy_status", "frames", "gap_seconds",
                "avatar_valid_s", "avatar_toward_fraction", "avatar_toward_entries", "head_deg_per_s", "eye_world_deg_per_s",
                "participant_valid_s", "participant_face_fraction", "joint_valid_s", "mutual_proxy_s", "avatar_head_fallback_s",
                "initiations", "eligible", "responses", "response_fraction", "shift_eligible", "shift_responses", "shift_fraction",
                "echo_count", "application_round_trip_median_seconds", "live_pose_rows", "held_over_150ms_rows", "cone_degrees",
                "held_over_300ms_rows",
                "raw_rows", "frame_method", "duplicate_rows", "conflict_frames", "unidentified_rows", "frame_status", "held_over_500ms_rows");
            var responses = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index",
                "block_attempt", "purpose", "live_degraded", "clip_id", "initiation_seconds", "shift_seconds", "window_status", "latency_seconds",
                "reason", "formal_start_seconds", "block_end_seconds", "initiation_relative_seconds", "target_seconds", "target_relative_seconds",
                "required_end_seconds", "required_end_relative_seconds", "observed_seconds", "valid_seconds", "max_gap_seconds",
                "invalid_avatar_frames", "window_frames");
            foreach (var a in analyses)
                foreach (var audit in a.Audit)
                {
                    token.ThrowIfCancellationRequested();
                    var b = a.Gaze.GetBlock(audit.Task, audit.Index, audit.Attempt, audit.Condition);
                    audit.Gaze = b;
                    b.Start = audit.Start;
                    b.End = audit.End;
                    var s = Measure(b, null);
                    var net = b.Live;
                    foreach (var w in b.Windows)
                        responses.Add(a.ParticipantId, a.SessionId, audit.Task, audit.Condition, audit.Index,
                        audit.Attempt, audit.Purpose, audit.LiveDegraded, b.Clip, w.Initiation, w.Shift, w.Status, w.Latency, w.Reason, b.Start,
                        b.End, w.Initiation - b.Start, w.Target, w.Target - b.Start, w.RequiredEnd, w.RequiredEnd - b.Start, w.Observed, w.ValidSeconds,
                        w.Frames > 0 ? (double?) w.MaxGap : null, w.Invalid, w.Frames);
                    bool noAvatar = audit.Condition == "NoAvatar";
                    bool timeline = !b.Unordered && b.Frames.Count > 0;
                    bool proxy = timeline && !noAvatar;
                    bool identified = b.Render != null && !b.Render.Legacy;
                    string state = noAvatar ? "not_applicable" : b.Unordered ? "nonmonotonic_time" : !timeline ? "no_selected_stream" : s.Avatar == 0 ? "no_valid_avatar_axis" :
                        audit.Condition == "SustainedGaze" ? "synthetic" : "exploratory_unvalidated";
                    distribution.Add(a.ParticipantId, a.SessionId, audit.Task, audit.Condition, audit.Index, audit.Attempt, audit.Purpose,
                        audit.Status, audit.LiveDegraded, b.Clip, state, b.Frames.Count > 0 ? (int?) b.Frames.Count : null,
                        timeline ? (double?) s.GapSeconds : null, proxy ? (double?) s.Avatar : null, Ratio(s.Toward, s.Avatar),
                        s.Avatar > 0 ? (int?) s.Entries : null, Ratio(s.HeadDegrees, s.Avatar), Ratio(s.EyeDegrees, s.Avatar),
                        timeline ? (double?) s.Participant : null, proxy ? Ratio(s.Face, s.Participant) : null,
                        proxy ? (double?) s.Joint : null, s.Joint > 0 ? (double?) s.Mutual : null, proxy ? (double?) s.Fallback : null,
                        proxy ? (int?) s.Looks : null, proxy ? (int?) s.Eligible : null, proxy ? (int?) s.Replies : null, Ratio(s.Replies, s.Eligible),
                        proxy ? (int?) s.ShiftEligible : null, proxy ? (int?) s.ShiftReplies : null, Ratio(s.ShiftReplies, s.ShiftEligible),
                        net.Rows > 0 ? (int?) net.Echoes.Length : null, net.Quantile(.5), audit.Condition == "Live" ? (int?) net.Rows : null,
                        net.Holds[0].Rows, ConeDegrees, net.Holds[1].Rows,
                        b.Render?.Raw, b.Render?.Policy, identified ? (long?) b.Render.Redundant : null,
                            identified ? (long?) b.Render.Conflicts : null, b.Render?.Missing + b.Render?.Invalid,
                        b.Render?.Status ?? "no_selected_stream", net.Holds[2].Rows);
                }
            distribution.Save(output, "gaze_distribution.csv");
            responses.Save(output, "gaze_responses.csv");
        }
    }
}
#endif
