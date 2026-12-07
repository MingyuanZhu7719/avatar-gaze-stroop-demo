using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace AvatarStroop.Core
{
    // Captured/rendered pose data, not a camera video. The transform
    // anchor separation follows SVRPlayground's AvatarJointController; the
    // renderer uses the same anchor for Live and Yoked, never the recipient gaze.
    public sealed class YokedClipMetadata
    {
        public const string SchemaVersion = "yoked-head-eye-v1";
        public string ClipId { get; private set; }
        public string SourceParticipantId { get; private set; }
        public string SourceSessionId { get; private set; }
        public string ObserverId { get; private set; }
        public string TaskId { get; private set; }
        public string CoordinateFrameId { get; private set; }
        public double DurationSeconds { get; private set; }
        public string TimelineBasis { get; private set; }
        public string RecordingClockId { get; private set; }
        public string ObserverClockId { get; private set; }
        public string SourceCondition { get { return "LiveWoz"; } }

        public YokedClipMetadata(string clipId, string sourceParticipantId, string sourceSessionId,
            string observerId, string taskId, string coordinateFrameId, double durationSeconds,
            string timelineBasis = "participant-presented-monotonic", string recordingClockId = "unspecified", string observerClockId = "unspecified")
        {
            ClipId = Token(clipId, "clipId"); SourceParticipantId = Token(sourceParticipantId, "sourceParticipantId");
            SourceSessionId = Token(sourceSessionId, "sourceSessionId"); ObserverId = Token(observerId, "observerId");
            TaskId = Token(taskId, "taskId"); CoordinateFrameId = Token(coordinateFrameId, "coordinateFrameId");
            TimelineBasis = Token(timelineBasis, "timelineBasis"); RecordingClockId = Token(recordingClockId, "recordingClockId");
            ObserverClockId = Token(observerClockId, "observerClockId");
            if (!GazeNumbers.Finite(durationSeconds) || durationSeconds <= 0 || durationSeconds > 7200)
                throw new ArgumentOutOfRangeException("durationSeconds");
            DurationSeconds = durationSeconds;
        }

        // Single-line, non-formula metadata also makes these files safe to inspect
        // in a spreadsheet. These are pseudonymous IDs, not participant names.
        internal static string Token(string value, string name)
        {
            if (String.IsNullOrEmpty(value) || value.Length > 160 || !Char.IsLetterOrDigit(value[0]))
                throw new ArgumentException("A bounded identifier starting with a letter/digit is required", name);
            foreach (char c in value)
                if (!Char.IsLetterOrDigit(c) && c != '-' && c != '_' && c != '.' && c != '/' && c != ':')
                    throw new ArgumentException("Identifier contains unsupported characters", name);
            return value;
        }

        public void ValidateRecipient(string participantId, string taskId, string coordinateFrameId, double blockSeconds)
        {
            Token(participantId, "participantId");
            if (String.Equals(SourceParticipantId, participantId, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A yoked clip must come from another participant.");
            if (!String.Equals(TaskId, taskId, StringComparison.Ordinal) ||
                !String.Equals(CoordinateFrameId, coordinateFrameId, StringComparison.Ordinal))
                throw new InvalidOperationException("Replay task and coordinate frame must match the assigned block.");
            if (!GazeNumbers.Finite(blockSeconds) || blockSeconds <= 0 || blockSeconds > DurationSeconds)
                throw new InvalidOperationException("Replay is too short for the entire block; looping is not allowed.");
        }
    }

    public sealed class YokedTrajectorySample
    {
        public long Sequence { get; private set; }
        public double ElapsedSeconds { get; private set; }
        public Vec3 HeadPosition { get; private set; }
        public Rotation HeadRotation { get; private set; }
        // Expressed in Metadata.CoordinateFrameId; NOT head-local. Never rotate
        // again by the recorded head when applying a classroom/world direction.
        public Vec3 EyeDirection { get; private set; }
        public long? SourceSampleSequence { get; private set; }
        public double? SourceCaptureSeconds { get; private set; }
        public double? ReceiptLocalSeconds { get; private set; }
        public bool HeadReportedValid { get; private set; }
        public bool EyeReportedValid { get; private set; }
        public bool HeadValid { get { return HeadReportedValid && HeadPosition.IsFinite && HeadRotation.IsUnit; } }
        public bool EyeValid { get { return EyeReportedValid && EyeDirection.IsUnit; } }
        public YokedTrajectorySample(long sequence, double elapsedSeconds, Vec3 headPosition,
            Rotation headRotation, Vec3 eyeDirection, bool headValid, bool eyeValid,
            long? sourceSampleSequence = null, double? sourceCaptureSeconds = null, double? receiptLocalSeconds = null)
        {
            if (sequence < 0) throw new ArgumentOutOfRangeException("sequence");
            GazeNumbers.Time(elapsedSeconds, "elapsedSeconds");
            if (sourceSampleSequence.HasValue && sourceSampleSequence.Value < 0) throw new ArgumentOutOfRangeException("sourceSampleSequence");
            if (sourceCaptureSeconds.HasValue) GazeNumbers.Time(sourceCaptureSeconds.Value, "sourceCaptureSeconds");
            if (receiptLocalSeconds.HasValue) GazeNumbers.Time(receiptLocalSeconds.Value, "receiptLocalSeconds");
            Sequence = sequence; ElapsedSeconds = elapsedSeconds; HeadPosition = headPosition;
            HeadRotation = headRotation; EyeDirection = eyeDirection;
            HeadReportedValid = headValid; EyeReportedValid = eyeValid;
            SourceSampleSequence = sourceSampleSequence; SourceCaptureSeconds = sourceCaptureSeconds; ReceiptLocalSeconds = receiptLocalSeconds;
        }
    }

    public sealed class YokedTrajectory
    {
        public const int MaximumSamples = 500000;
        readonly ReadOnlyCollection<YokedTrajectorySample> samples;
        public YokedClipMetadata Metadata { get; private set; }
        public ReadOnlyCollection<YokedTrajectorySample> Samples { get { return samples; } }
        public string SourceSha256 { get; private set; }
        public YokedTrajectory(YokedClipMetadata metadata, IEnumerable<YokedTrajectorySample> source, string sourceSha256 = null)
        {
            if (metadata == null || source == null) throw new ArgumentNullException("metadata/source");
            var copy = new List<YokedTrajectorySample>();
            foreach (var sample in source)
            {
                if (copy.Count >= MaximumSamples) throw new ArgumentException("Trajectory sample limit exceeded");
                ValidateNext(metadata, copy.Count == 0 ? null : copy[copy.Count - 1], sample);
                copy.Add(sample);
            }
            if (copy.Count == 0) throw new ArgumentException("An empty recording is not a replay clip");
            Metadata = metadata; samples = copy.AsReadOnly(); SourceSha256 = sourceSha256;
        }
        public static void ValidateNext(YokedClipMetadata metadata, YokedTrajectorySample previous, YokedTrajectorySample sample)
        {
            if (metadata == null || sample == null) throw new ArgumentNullException("metadata/sample");
            if (sample.ElapsedSeconds > metadata.DurationSeconds ||
                (previous != null && (sample.Sequence <= previous.Sequence || sample.ElapsedSeconds <= previous.ElapsedSeconds)))
                throw new ArgumentException("Sample sequence and time must increase within the clip duration");
        }
        public void ValidateCoverage(double maximumGapSeconds)
        {
            if (!GazeNumbers.Finite(maximumGapSeconds) || maximumGapSeconds <= 0)
                throw new ArgumentOutOfRangeException("maximumGapSeconds");
            if (samples[0].ElapsedSeconds > maximumGapSeconds ||
                Metadata.DurationSeconds - samples[samples.Count - 1].ElapsedSeconds > maximumGapSeconds)
                throw new InvalidOperationException("Clip does not cover both ends of the assigned duration");
            for (int i = 1; i < samples.Count; i++)
                if (samples[i].ElapsedSeconds - samples[i - 1].ElapsedSeconds > maximumGapSeconds)
                    throw new InvalidOperationException("Clip contains a gap longer than the permitted replay hold");
        }
        // Optional study-source admission, separate from the generic player.
        // Invalid flags cover [sample time, next sample time), with the final
        // sample extending to the declared clip end. Short blinks are retained;
        // a long outage cannot be hidden by a dense sequence of invalid rows.
        public void ValidatePilotSource(double maximumGapSeconds = .3, double maximumInvalidSeconds = 1)
        {
            if (!GazeNumbers.Finite(maximumInvalidSeconds) || maximumInvalidSeconds <= 0 || maximumInvalidSeconds > 60)
                throw new ArgumentOutOfRangeException("maximumInvalidSeconds");
            ValidateCoverage(maximumGapSeconds);
            double? eyeInvalidSince = samples[0].ElapsedSeconds > 0 ? (double?)0 : null;
            for (int i = 0; i < samples.Count; i++)
            {
                var sample = samples[i];
                double end = i + 1 < samples.Count ? samples[i + 1].ElapsedSeconds : Metadata.DurationSeconds;
                // The pilot stops immediately on an invalid head. Reject even
                // a single such source row before beginning the recipient.
                if (!sample.HeadValid)
                    throw new InvalidOperationException("Pilot replay source contains an invalid-head sample");
                if (sample.EyeValid) eyeInvalidSince = null;
                else if (!eyeInvalidSince.HasValue) eyeInvalidSince = sample.ElapsedSeconds;
                // Nanosecond tolerance only absorbs double subtraction at an
                // exact policy boundary; it is not a relaxed quality allowance.
                if (eyeInvalidSince.HasValue && end - eyeInvalidSince.Value >= maximumInvalidSeconds - 1e-9)
                    throw new InvalidOperationException("Pilot replay source contains a sustained invalid-eye interval");
            }
        }
    }

    public enum YokedReplayStatus { BeforeFirstSample, Available, HeadOnly, Invalid, Gap, Ended }
    public sealed class YokedReplayFrame
    {
        public YokedReplayStatus Status { get; internal set; }
        public double ElapsedSeconds { get; internal set; }
        public long SourceSequence { get; internal set; }
        public long NextSourceSequence { get; internal set; }
        public double SampleAgeSeconds { get; internal set; }
        public bool Interpolated { get; internal set; }
        public bool HeadValid { get; internal set; }
        public bool EyeValid { get; internal set; }
        public Vec3 HeadPosition { get; internal set; }
        public Rotation HeadRotation { get; internal set; }
        public Vec3 EyeDirection { get; internal set; }
    }

    // Adapts FacialDataDisplay's ordered-row cursor to timestamped playback.
    // There is deliberately no speed, pause, seek, loop, recipient pose or trial
    // response input. Repeated calls at one instant do not advance the clip.
    public sealed class YokedTrajectoryPlayer
    {
        readonly YokedTrajectory trajectory;
        readonly double maximumGap;
        int currentRow;
        double startedAt, lastNow;
        bool started;
        public YokedTrajectory Trajectory { get { return trajectory; } }
        public YokedTrajectoryPlayer(YokedTrajectory trajectory, double maximumGapSeconds = .3)
        {
            if (trajectory == null) throw new ArgumentNullException("trajectory");
            if (!GazeNumbers.Finite(maximumGapSeconds) || maximumGapSeconds <= 0 || maximumGapSeconds > 1)
                throw new ArgumentOutOfRangeException("maximumGapSeconds");
            this.trajectory = trajectory; maximumGap = maximumGapSeconds;
        }
        public void Start(double monotonicNow)
        {
            GazeNumbers.Time(monotonicNow, "monotonicNow");
            if (started) throw new InvalidOperationException("A player can start only once");
            startedAt = lastNow = monotonicNow; started = true;
        }
        public YokedReplayFrame Advance(double monotonicNow)
        {
            GazeNumbers.Time(monotonicNow, "monotonicNow");
            if (!started) throw new InvalidOperationException("Start the replay at the block onset first");
            if (monotonicNow < lastNow) throw new InvalidOperationException("Replay clock moved backwards");
            lastNow = monotonicNow;
            double elapsed = monotonicNow - startedAt;
            var result = new YokedReplayFrame { ElapsedSeconds = elapsed, SourceSequence = -1, NextSourceSequence = -1 };
            if (elapsed >= trajectory.Metadata.DurationSeconds) { result.Status = YokedReplayStatus.Ended; return result; }
            var rows = trajectory.Samples;
            if (elapsed < rows[0].ElapsedSeconds) { result.Status = YokedReplayStatus.BeforeFirstSample; return result; }
            while (currentRow + 1 < rows.Count && rows[currentRow + 1].ElapsedSeconds <= elapsed) currentRow++;
            var a = rows[currentRow];
            result.SourceSequence = a.Sequence; result.SampleAgeSeconds = elapsed - a.ElapsedSeconds;
            if (result.SampleAgeSeconds > maximumGap + 1e-9) { result.Status = YokedReplayStatus.Gap; return result; }
            result.HeadValid = a.HeadValid; result.EyeValid = a.EyeValid;
            result.HeadPosition = a.HeadPosition; result.HeadRotation = a.HeadRotation; result.EyeDirection = a.EyeDirection;
            if (currentRow + 1 < rows.Count)
            {
                var b = rows[currentRow + 1]; double interval = b.ElapsedSeconds - a.ElapsedSeconds;
                result.NextSourceSequence = b.Sequence;
                // Never bridge an outage or blend an invalid observation into a
                // valid one. In those cases retain the left row only up to the cap.
                if (interval <= maximumGap + 1e-9 && elapsed > a.ElapsedSeconds)
                {
                    double fraction = (elapsed - a.ElapsedSeconds) / interval;
                    if (a.HeadValid && b.HeadValid)
                    {
                        result.HeadPosition = Vec3.Blend(a.HeadPosition, b.HeadPosition, 1 - fraction, fraction);
                        result.HeadRotation = Rotation.Slerp(a.HeadRotation, b.HeadRotation, fraction);
                        result.Interpolated = true;
                    }
                    if (a.EyeValid && b.EyeValid)
                    { result.EyeDirection = Vec3.Slerp(a.EyeDirection, b.EyeDirection, fraction); result.Interpolated = true; }
                }
            }
            result.Status = !result.HeadValid ? YokedReplayStatus.Invalid :
                result.EyeValid ? YokedReplayStatus.Available : YokedReplayStatus.HeadOnly;
            return result;
        }
    }
}
