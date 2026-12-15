#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using AvatarStroop.Core;
using static AvatarStroop.Runtime.PilotStudyAnalysis;

namespace AvatarStroop.Runtime
{
    internal sealed class PilotReplayReview
    {
        internal string Status = "not_applicable", Clip = "";
        internal int Rows, HeadOnly, BeforeFirst;
        internal double? First, Last, MaxGap;
        internal void Inspect(PilotStudyAnalysis a, PilotBlockAudit b)
        {
            if (b.Condition != "Yoked")
                return;
            var events = a.ReplayEvents.Where(f => Get(f, "task") == b.Task).ToList();
            var assignment = events.Where(f => Get(f, "record_kind") == "yoked_assignment").ToArray();
            var attempt = events.Where(f => Get(f, "condition") == b.Condition && Get(f, "block_index") == b.Index && Get(f,
                "block_attempt") == b.Attempt);
            var starts = attempt.Where(f => Get(f, "record_kind") == "replay_started").ToArray();
            bool mismatch = starts.Length > 1 || assignment.Length > 1, invalid = false;
            if (starts.Length == 1)
            {
                var start = starts[0];
                Clip = Get(start, "clip_id");
                if (Clip == "" || String.Equals(Get(start, "source_participant_id"), a.ParticipantId, StringComparison.OrdinalIgnoreCase) ||
                    (Get(start, "playback_rate") != "" && Number(Get(start, "playback_rate")) != 1))
                    mismatch = true;
                if (assignment.Length == 1)
                    foreach (string key in new[] { "clip_id", "clip_sha256", "source_participant_id", "source_session_id" })
                        if (Get(start, key) == "" || Get(start, key) != Get(assignment[0], key))
                            mismatch = true;
            }
            foreach (var f in attempt.Where(x => Get(x, "record_kind") == "replay_observation"))
            {
                Rows++;
                if (Get(f, "clip_id") != Clip)
                    mismatch = true;
                var time = Number(Get(f, "playback_seconds"));
                if (!time.HasValue || time < 0 || time < Last)
                    invalid = true;
                else
                {
                    if (!First.HasValue)
                        First = time;
                    if (Last.HasValue)
                        MaxGap = Math.Max(MaxGap ?? 0, time.Value - Last.Value);
                    Last = time;
                }
                string state = Get(f, "replay_status");
                if (state == "HeadOnly")
                    HeadOnly++;
                else if (state == "BeforeFirstSample")
                    BeforeFirst++;
                else if (state != "Available")
                    invalid = true;
            }
            double? duration = b.End - b.Start;
            Status = mismatch ? "assignment_mismatch" : b.Reason == "replay_Ended" ? "exhausted" :
                b.Terminal == "block_interrupted" ? "interrupted" : !b.Formal ? "not_started" :
                !b.Completed ? "unfinished" : invalid ? "invalid_observations" :
                starts.Length != 1 || assignment.Length != 1 || !duration.HasValue || Rows == 0 ? "unverified" :
                First > .3 || duration - Last > .3 || MaxGap > .3 || BeforeFirst == Rows ? "coverage_gap" : "observed_to_end";
            // A positive contradiction of the assigned source invalidates pairing.
            // Do not invent evidence of mismatch for legacy sessions without metadata.
            if (mismatch)
                b.Exclude("replay_assignment_mismatch");
        }
    }

    internal sealed class PilotClipReview
    {
        internal string File, Hash, Status, Association, Error;
        internal YokedClipMetadata Meta;
        internal int? Count, Mismatches;
        internal double? First, Last, MaxGap;
        internal bool? Coverage, Admission;
        static PilotClipReview Check(string path, IList<PilotStudyAnalysis> analyses, CancellationToken token)
        {
            var c = new PilotClipReview { File = Path.GetFileName(path), Status = "unreadable", Association = "unchecked" };
            YokedTrajectory clip;
            try
            {
                using (var stream = new FileStream(StudyAnalysisFiles.FileSystemPath(Path.GetFullPath(path)),
                    FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan))
                    clip = YokedTrajectoryFile.Read(stream, token);
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException ||
                e is ArgumentException || e is FormatException || e is OverflowException || e is NotSupportedException)
            {
                c.Status = e is FileNotFoundException || e is DirectoryNotFoundException ? "missing_file" :
                    e is InvalidDataException || e is FormatException || e is OverflowException ? "invalid_trajectory" : "unreadable";
                // No raw exception text from a filesystem error in a shareable report.
                c.Error = e is InvalidDataException ? e.Message : e.GetType().Name;
                return c;
            }
            c.Hash = clip.SourceSha256;
            var m = c.Meta = clip.Metadata;
            var samples = clip.Samples;
            c.Count = samples.Count;
            c.First = samples[0].ElapsedSeconds;
            c.Last = samples[samples.Count - 1].ElapsedSeconds;
            for (int i = 1; i < samples.Count; i++)
            {
                if ((i & 1023) == 0)
                    token.ThrowIfCancellationRequested();
                c.MaxGap = Math.Max(c.MaxGap ?? 0, samples[i].ElapsedSeconds - samples[i - 1].ElapsedSeconds);
            }
            c.Status = "completed_marker_verified";
            c.Coverage = c.Admission = false;
            try
            {
                clip.ValidateCoverage(.3);
                c.Coverage = true;
                clip.ValidatePilotSource();
                c.Admission = true;
            }
            catch (InvalidOperationException e) { c.Error = e.Message; }

            var a = analyses.SingleOrDefault(x => x.SessionId == m.SourceSessionId);
            if (a == null)
            {
                var refs = analyses.SelectMany(x => x.ReplayEvents).Where(f => Get(f, "record_kind") == "yoked_assignment" &&
                    Get(f, "clip_id") == m.ClipId).ToArray();
                c.Association = refs.Length == 0 ? "no_matching_session" :
                    refs.All(f => Get(f, "clip_sha256") == c.Hash && Get(f, "task") == m.TaskId && Get(f,
                        "coordinate_frame") == m.CoordinateFrameId &&
                        Get(f, "source_participant_id") == m.SourceParticipantId && Get(f, "source_session_id") == m.SourceSessionId &&
                        Number(Get(f, "duration_seconds")) == m.DurationSeconds) ? "recipient_assignment_match" : "recipient_assignment_mismatch";
                return c;
            }
            var possible = a.Audit.Where(b => b.Task == m.TaskId && b.Condition == "Live" && b.Completed &&
                (b.LiveDegraded == "false" || b.LiveDegraded == "legacy_unknown")).ToArray();
            if (a.ParticipantId != m.SourceParticipantId || possible.Length == 0 || Number(Get(a.Configuration,
                "block_seconds")) != m.DurationSeconds ||
                Get(a.Configuration, "clock_id") != m.RecordingClockId)
            {
                c.Association = "source_context_mismatch";
                return c;
            }
            if (possible.Length != 1)
            {
                c.Association = "ambiguous_source";
                return c;
            }
            var b0 = possible[0];
            var net = b0.Gaze.Live;
            if (b0.Gaze.Render == null || b0.Gaze.Render.TrackingFrames.Count == 0 || net.SourceClocks.Count == 0)
            {
                c.Association = "insufficient_source_metadata";
                return c;
            }
            if (!b0.Gaze.Render.TrackingFrames.SetEquals(new[] { m.CoordinateFrameId }) || !net.SourceClocks.SetEquals(new[] { m.ObserverClockId }))
            {
                c.Association = "geometry_or_clock_mismatch";
                return c;
            }
            int wrong = Math.Abs(net.Provenance.Count - samples.Count);
            for (int i = 0; i < Math.Min(net.Provenance.Count, samples.Count); i++)
            {
                var row = net.Provenance[i];
                var sample = samples[i];
                if (!sample.SourceSampleSequence.HasValue ||
                    sample.SourceSampleSequence.Value.ToString(CultureInfo.InvariantCulture) != row.Sequence ||
                    !Matches(row.Sent, sample.SourceCaptureSeconds) || !Matches(row.Receipt, sample.ReceiptLocalSeconds))
                    wrong++;
            }
            c.Mismatches = wrong;
            c.Association = wrong == 0 ? "live_source_match" : "live_samples_mismatch";
            return c;
        }
        static bool Matches(double? x, double? y) => x.HasValue && y.HasValue && Math.Abs(x.Value - y.Value) <= 1e-6;

        internal static List<PilotClipReview> Write(IList<PilotStudyAnalysis> analyses, IEnumerable<string> paths, string output,
            CancellationToken token)
        {
            var clips = new List<PilotClipReview>();
            var table = new StudyAnalysisFiles.Table("filename", "sha256", "status", "association", "clip_id", "source_participant_id",
                "source_session_id", "observer_id", "task", "scene", "duration_seconds", "samples", "first_seconds", "last_seconds",
                "max_gap_seconds", "coverage_300ms", "pilot_admission", "pose_mismatches", "error");
            foreach (string path in paths ?? Enumerable.Empty<string>())
            {
                token.ThrowIfCancellationRequested();
                var c = Check(path, analyses, token);
                clips.Add(c);
                var m = c.Meta;
                table.Add(c.File, c.Hash, c.Status, c.Association, m?.ClipId, m?.SourceParticipantId, m?.SourceSessionId, m?.ObserverId,
                    m?.TaskId, m?.CoordinateFrameId, m?.DurationSeconds, c.Count, c.First, c.Last, c.MaxGap, c.Coverage, c.Admission,
                        c.Mismatches, c.Error);
            }
            var replay = new StudyAnalysisFiles.Table("participant_id", "session_id", "task", "condition", "block_index", "block_attempt",
                "clip_id", "status", "observations", "head_only", "before_first", "first_seconds", "last_seconds", "max_gap_seconds", "reason");
            foreach (var a in analyses)
                foreach (var b in a.Audit)
                {
                    var r = b.Replay;
                    replay.Add(a.ParticipantId, a.SessionId, b.Task, b.Condition, b.Index, b.Attempt, r.Clip, r.Status, r.Rows,
                        r.HeadOnly, r.BeforeFirst, r.First, r.Last, r.MaxGap, b.Reason);
                }
            replay.Save(output, "replay_quality.csv");
            table.Save(output, "clip_quality.csv");
            return clips;
        }
    }
}
#endif
