#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using static AvatarStroop.Runtime.PilotStudyAnalysis;

namespace AvatarStroop.Runtime
{
    internal static class PilotLiveFiles
    {
        sealed class Moment
        {
            internal string Kind, Id, Detail, Clock;
            internal double? Time, End, Value;
        }
        static int? Count(int count, bool known) => known ? (int?) count : null;
        internal static void Write(IEnumerable<PilotStudyAnalysis> analyses, string output, CancellationToken token)
        {
            var quality = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index", "block_attempt",
                "purpose", "status", "live_degraded", "formal_start_seconds", "block_end_seconds", "live_pose_rows",
                "participant_valid", "participant_invalid", "participant_unknown", "operator_valid", "operator_invalid", "operator_unknown",
                "both_valid", "both_invalid_or_either_invalid", "both_unknown", "participant_valid_fraction", "operator_valid_fraction",
                "both_valid_fraction",
                "loss_notifications", "participant_notifications", "operator_notifications", "both_notifications", "reason_changes",
                "fallback_audit", "declared_episodes", "declared_seconds", "observed_episode_ids", "participant_first", "operator_first", "both_first",
                "overlaps", "fallback_union_seconds", "fallback_fraction", "median_episode_seconds", "max_episode_seconds",
                "echo_count", "echo_repetitions", "later_replies", "echo_conflicts", "excluded_phase_rows", "excluded_phase_echoes",
                "missing_echo_rows", "unknown_clock_rows",
                "application_rtt_median_seconds", "application_rtt_p95_seconds", "application_rtt_p99_seconds", "application_rtt_max_seconds",
                "photon_rtt_rows", "photon_rtt_median_ms", "photon_rtt_p95_ms", "photon_rtt_max_ms", "pose_age_rows", "pose_age_max_seconds",
                "network_hold_rows", "network_hold_unknown_rows");
            var holds = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index", "block_attempt",
                "threshold_ms_exclusive", "known_rows", "unknown_rows", "exceeded_rows", "distinct_sources", "continuous_runs",
                "same_source_runs", "age_flag_conflicts");
            var echoes = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index", "block_attempt",
                "connection_clock", "echo_sequence", "echo_sent_seconds", "first_receipt_seconds", "first_pose_seconds", "block_relative_seconds",
                "application_rtt_seconds", "repetitions", "later_replies", "conflict", "included");
            var fallback = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index", "block_attempt",
                "episode", "start_reason", "end_reason", "start_count", "end_count", "status", "start_seconds", "end_seconds",
                "block_relative_seconds",
                "duration_seconds", "reported_duration_seconds");
            var timeline = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index", "block_attempt",
                "kind", "id", "detail", "source_clock", "time_seconds", "end_seconds", "relative_seconds", "relative_end_seconds", "value_seconds");
            foreach (var a in analyses)
                foreach (var b in a.Audit.Where(x => x.Condition == "Live" && x.Formal))
                {
                    token.ThrowIfCancellationRequested();
                    var events = new List<Moment>();
                    var net = b.Gaze.Live;
                    var p = net.Participant;
                    var op = net.Operator;
                    var joint = net.Joint;
                    var f = b.Fallback;
                    var notices = b.AvailabilityLosses;
                    var replies = net.FirstReplies;
                    var server = net.ServerMs.OrderBy(x => x).ToArray();
                    bool hasBoundaries = f.Status != "unobserved" && f.Status != "missing_boundaries";
                    quality.Add(a.ParticipantId, a.SessionId, b.Task, b.Condition, b.Index, b.Attempt, b.Purpose, b.Status, b.LiveDegraded,
                        b.Start, b.End, net.Rows, p.Valid, p.Invalid, p.Unknown, op.Valid, op.Invalid, op.Unknown, joint.Valid,
                            joint.Invalid, joint.Unknown,
                        PilotStats.Ratio(p.Valid, net.Rows), PilotStats.Ratio(op.Valid, net.Rows), PilotStats.Ratio(joint.Valid, net.Rows),
                        notices.Count, notices.Count(x => x == "participant_eye_unavailable"), notices.Count(x => x == "operator_eye_unavailable"),
                        notices.Count(x => x == "both_eyes_unavailable"), f.ReasonChanges, f.Status, b.FallbackEpisodes, b.FallbackSeconds,
                        Count(f.Episodes.Count, hasBoundaries), Count(f.Count("participant_eye_unavailable"), hasBoundaries),
                        Count(f.Count("operator_eye_unavailable"), hasBoundaries), Count(f.Count("both_eyes_unavailable"), hasBoundaries),
                        Count(f.Overlaps, hasBoundaries), f.Union, b.End > b.Start ? f.Union / (b.End - b.Start) : null, f.Median, f.Maximum,
                        net.Echoes.Length, replies.Sum(x => x.Repetitions), replies.Sum(x => x.LaterReplies), replies.Count(x => x.Conflict),
                        net.SkippedPhase, net.SkippedEchoes.Count, net.MissingEcho, net.MissingClock, net.Quantile(.5), net.Quantile(.95),
                            net.Quantile(.99), net.Quantile(1),
                        server.Length, PilotStats.Quantile(server, .5), PilotStats.Quantile(server, .95), PilotStats.Quantile(server, 1),
                        net.PoseAge.Count, net.PoseAge.Count == 0 ? (double?) null : net.PoseAge.Max(),
                        Count(net.NetworkHoldRows, net.Rows > 0 && net.UnknownHoldRows == 0), net.UnknownHoldRows);

                    foreach (var e in replies)
                        echoes.Add(a.ParticipantId, a.SessionId, b.Task, b.Condition, b.Index, b.Attempt, e.Clock, e.Sequence, e.Sent,
                            e.Receipt, e.Time, e.Time - b.Start, e.Conflict ? (double?) null : e.Rtt, e.Repetitions, e.LaterReplies,
                                e.Conflict, !e.Conflict);
                    foreach (var h in net.Holds)
                    {
                        holds.Add(a.ParticipantId, a.SessionId, b.Task, b.Condition, b.Index, b.Attempt, h.Threshold, h.Known, h.Unknown,
                            h.Rows, h.Sources, h.Runs, h.SameSourceRuns, h.FlagConflicts);
                        foreach (var seg in h.Segments)
                            events.Add(new Moment
                            {
                                Kind = "pose_over_" + h.Threshold.ToString(CultureInfo.InvariantCulture) + "ms",
                                Id = seg.Sequence,
                                Clock = seg.Clock,
                                Time = seg.First,
                                End = seg.Last,
                                Value = seg.Peak,
                                Detail = "observations=" + seg.Count.ToString(CultureInfo.InvariantCulture)
                            });
                    }
                    foreach (var e in f.Episodes)
                    {
                        fallback.Add(a.ParticipantId, a.SessionId, b.Task, b.Condition, b.Index, b.Attempt, e.Id, e.Reason,
                            e.EndReason, e.Starts, e.Ends, e.Status, e.Start, e.End, e.Start - b.Start, e.Seconds, e.ReportedDuration);
                        events.Add(new Moment
                        {
                            Kind = "eye_fallback",
                            Id = e.Id,
                            Time = e.Start,
                            End = e.End,
                            Value = e.Seconds,
                            Detail = e.Reason + "/" + e.Status
                        });
                    }
                    foreach (var t in a.Trials.Where(t => t.Block == b))
                        events.Add(new Moment
                        {
                            Kind = t.LongTail ? "trial_over_5s" : "trial",
                            Id = t.Get("trial_id"),
                            Time = Number(t.Get("onset_seconds")),
                            End = Number(t.Get("response_seconds")),
                            Value = t.ReactionSeconds,
                            Detail = t.Get("outcome") + "/" + PilotBehaviour.Level(t)
                        });
                    foreach (var e in a.EventDetails.Where(e => Get(e, "task") == b.Task && Get(e, "condition") == b.Condition &&
                        Get(e, "block_index") == b.Index && Get(e, "block_attempt") == b.Attempt))
                    {
                        string kind = Get(e, "record_kind");
                        if (kind == "formal_countdown" || kind == "formal_begin" || kind == "block_interrupted" || kind == "block_completed" ||
                            kind == "live_eye_degradation" || kind == "eye_availability")
                            events.Add(new Moment
                            {
                                Kind = kind,
                                Time = Number(Get(e, "event_time_seconds")),
                                Id = Get(e, "event_sequence"),
                                Detail = Get(e, "reason")
                            });
                    }
                    foreach (var m in events.OrderBy(x => x.Time))
                        timeline.Add(a.ParticipantId, a.SessionId, b.Task, b.Condition, b.Index, b.Attempt, m.Kind, m.Id, m.Detail, m.Clock,
                            m.Time, m.End, m.Time - b.Start, m.End - b.Start, m.Value);
                }
            quality.Save(output, "live_quality.csv");
            holds.Save(output, "pose_holds.csv");
            echoes.Save(output, "live_echoes.csv");
            fallback.Save(output, "fallback_episodes.csv");
            timeline.Save(output, "live_timeline.csv");
        }
    }
}
#endif
