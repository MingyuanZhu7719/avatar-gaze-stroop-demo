#if STROOP_XR_PREVIEW
using System;
using System.Globalization;
using System.IO;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;

namespace AvatarStroop.Unity
{
    public sealed partial class ViveStroopDevelopmentBootstrap
    {
        void UpdatePilotSource(PilotPeerFrame peer, double admissionTime)
        {
            if (pilotSession.Phase != PilotPhase.Formal)
            {
                HidePilotAvatar();
                // Only a completed block enters celebration. Interrupted blocks
                // go to Rest, even if the last sample was near the deadline.
                ClosePilotSource(pilotSession.Phase == PilotPhase.Celebration ||
                    pilotSession.Phase == PilotPhase.Questionnaire);
                return;
            }

            switch (pilotSession.Condition)
            {
                case PilotCondition.Yoked:
                    ShowPilotReplay();
                    break;
                case PilotCondition.Live:
                    ShowPilotLive(peer, admissionTime);
                    break;
                case PilotCondition.SustainedGaze:
                    Vector3 origin = view.PilotObserverEyePosition;
                    Vector3 direction = (rig.PilotHeadPosition - origin).normalized;
                    Quaternion q = Quaternion.LookRotation(direction, Vector3.up);
                    view.ApplyPilotAvatar(ToVec(origin), new Rotation(q.x, q.y, q.z, q.w),
                        ToVec(direction), true, true, true);
                    break;
                case PilotCondition.NoAvatar:
                    HidePilotAvatar();
                    break;
                default:
                    throw new InvalidOperationException("No source assigned for this formal block.");
            }
        }

        void HidePilotAvatar()
        {
            view.ApplyPilotAvatar(new Vec3(), Rotation.Identity, new Vec3(0, 0, 1), false, false, false);
        }

        void ShowPilotReplay()
        {
            var clip = pilotClips[pilotSession.Task];
            if (pilotReplay == null)
            {
                pilotReplay = new YokedTrajectoryPlayer(clip, .3);
                pilotReplay.Start(pilotSession.FormalStartTime.Value);
                var start = PilotContext();
                start["clip_id"] = clip.Metadata.ClipId;
                start["source_participant_id"] = clip.Metadata.SourceParticipantId;
                start["source_session_id"] = clip.Metadata.SourceSessionId;
                start["clip_sha256"] = clip.SourceSha256;
                start["playback_rate"] = "1";
                pilotRecorder.RecordObservation(sharedClock.Now, "replay_started", start);
            }

            var frame = pilotReplay.Advance(sharedClock.Now);
            if (frame.Status == YokedReplayStatus.Gap || frame.Status == YokedReplayStatus.Invalid ||
                frame.Status == YokedReplayStatus.Ended)
            {
                // The shared clock may have crossed both deadlines between the
                // session tick and Advance. Honour a normal fixed-duration end.
                if (frame.Status == YokedReplayStatus.Ended) pilotSession.Tick();
                if (pilotSession.Phase == PilotPhase.Formal)
                    pilotSession.InterruptBlock("replay_" + frame.Status);
                HidePilotAvatar();
                pilotReplay = null;
                return;
            }

            view.ApplyPilotAvatar(frame.HeadPosition, frame.HeadRotation, frame.EyeDirection,
                frame.HeadValid, frame.EyeValid, true);
            var fields = PilotContext();
            fields["clip_id"] = clip.Metadata.ClipId;
            fields["playback_seconds"] = N(frame.ElapsedSeconds);
            fields["source_sequence"] = frame.SourceSequence.ToString(CultureInfo.InvariantCulture);
            fields["replay_status"] = frame.Status.ToString();
            fields["operator_head_valid"] = frame.HeadValid.ToString();
            fields["operator_eye_valid"] = frame.EyeValid.ToString();
            fields["operator_gaze_mode"] = !frame.HeadValid ? "unavailable" : frame.EyeValid ? "replayed" : "head_forward";
            pilotRecorder.RecordObservation(sharedClock.Now, "replay_observation", fields);
        }

        void ShowPilotLive(PilotPeerFrame peer, double admissionTime)
        {
            // No baseline pose is available on the first poll of a restored
            // view. Do not fabricate a pose or interrupt an active trial.
            if (peer == null)
            {
                HidePilotAvatar();
                return;
            }
            view.ApplyPilotAvatar(peer.Position, peer.HeadRotation, peer.EyeDirection, peer.HeadValid, peer.EyeValid, true);
            // The participant can keep answering even after a sustained loss.
            // Never publish a partial clip or begin a new clip mid-block when
            // gaze returns. Invalidating the donor does not stop the main CSV.
            if (pilotSession.LiveDegraded)
            {
                if (pilotClipRecorder != null) ClosePilotSource(false);
            }
            else if (!AppendPilotSource(peer)) return;

            double now = sharedClock.Now;
            var fields = PilotContext();
            fields["source_sequence"] = peer.Sequence.ToString(CultureInfo.InvariantCulture);
            fields["source_phase"] = peer.Phase;
            if (peer.ApplicationRoundTripSeconds.HasValue)
            {
                fields["echo_sequence"] = peer.EchoSequence.Value.ToString(CultureInfo.InvariantCulture);
                fields["echo_sent_seconds"] = N(peer.EchoSentAt.Value);
                fields["application_round_trip_seconds"] = N(peer.ApplicationRoundTripSeconds.Value);
            }
            // Use the admission instant so rendering and clip I/O do not inflate pose age.
            fields["pose_age_seconds"] = N(admissionTime - peer.ReceivedAt);
            fields["held_over_150ms"] = (admissionTime > peer.ReceivedAt + .15).ToString();
            fields["held_over_300ms"] = (admissionTime > peer.ReceivedAt + PilotWozLink.WarningPoseAgeSeconds).ToString();
            fields["held_over_500ms"] = (admissionTime > peer.ReceivedAt + PilotWozLink.DelayedPoseSeconds).ToString();
            fields["network_hold"] = peer.NetworkHeld.ToString();
            fields["round_trip_ms"] = pilotLink.Room.RoundTripMilliseconds.ToString(CultureInfo.InvariantCulture);
            fields["eye_valid"] = peer.EyeValid.ToString();
            fields["operator_head_valid"] = peer.HeadValid.ToString();
            fields["operator_eye_valid"] = peer.EyeValid.ToString();
            fields["operator_gaze_mode"] = peer.NetworkHeld ? "network_hold" : peer.EyeValid ? "measured" : "head_forward";
            fields["participant_eye_valid"] = pilotEyeValid.ToString();
            fields["live_eye_fallback"] = pilotSession.LiveEyeFallback.ToString();
            fields["live_degraded"] = pilotSession.LiveDegraded.ToString();
            fields["source_sent_seconds"] = N(peer.SentAt);
            fields["receipt_seconds"] = N(peer.ReceivedAt);
            fields["source_clock_id"] = pilotLink.Room.OperatorClockId;
            fields["pose_age_basis"] = "local_receipt_age_not_end_to_end_latency";
            pilotRecorder.RecordObservation(now, "live_pose", fields);
        }

        bool AppendPilotSource(PilotPeerFrame peer)
        {
            if (pilotRecordBlock != pilotSession.BlockIndex)
            {
                var config = pilotSession.Configuration;
                var metadata = new YokedClipMetadata("clip-" + Guid.NewGuid().ToString("N"),
                    config.ParticipantId, config.SessionId, pilotObserver, pilotSession.Task.ToString(),
                    WorldSpaceExperimentView.GeometryVersion, config.BlockSeconds,
                    "participant-received-display-request-monotonic", sharedClock.ClockId, pilotLink.Room.OperatorClockId);
                Directory.CreateDirectory(pilotOutput);
                pilotClipRecorder = new YokedTrajectoryRecorder(Path.Combine(pilotOutput, metadata.ClipId + ".yoked.csv"), metadata);
                pilotRecordBlock = pilotSession.BlockIndex;
                pilotClipSequence = 0;
            }

            var sample = new YokedTrajectorySample(pilotClipSequence++, pilotSession.FormalElapsedSeconds,
                peer.Position, peer.HeadRotation, peer.EyeValid ? peer.EyeDirection : new Vec3(), peer.HeadValid, peer.EyeValid,
                peer.Sequence, peer.SentAt, peer.ReceivedAt);
            if (!pilotClipRecorder.TryAppend(sample))
            {
                pilotSession.InterruptBlock("source_clip_write_failed");
                pilotNotice = "Source clip failed: " + pilotClipRecorder.Fault;
                HidePilotAvatar();
                ClosePilotSource(false);
                return false;
            }
            return true;
        }

        void ClosePilotSource(bool completed)
        {
            pilotRecordBlock = -1;
            pilotReplay = null;
            if (pilotClipRecorder == null) return;
            // A delayed poll can cross both the eye-loss and block deadlines.
            if (completed && !pilotSession.LiveDegraded) pilotClipRecorder.RequestComplete();
            else pilotClipRecorder.RequestAbort();
            pilotClosingClips.Add(pilotClipRecorder);
            pilotClipRecorder = null;
        }

        void ReleaseClosedPilotClips()
        {
            for (int i = pilotClosingClips.Count - 1; i >= 0; i--)
            {
                var clip = pilotClosingClips[i];
                if (!clip.WorkerExited) continue;
                if (!clip.Completed && clip.Fault != null) pilotNotice = "Clip incomplete: " + clip.Fault;
                clip.Dispose();
                pilotClosingClips.RemoveAt(i);
            }
        }
    }
}
#endif
