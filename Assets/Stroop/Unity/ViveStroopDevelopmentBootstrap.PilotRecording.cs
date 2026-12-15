#if STROOP_XR_PREVIEW
using System;
using System.Collections.Generic;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;

namespace AvatarStroop.Unity
{
    public sealed partial class ViveStroopDevelopmentBootstrap
    {
        // Open exactly once, after both affirmative headset choices. No file
        // or network pose is produced by a declined recording prompt.
        void OpenPilotRecording()
        {
            var config = pilotSession.Configuration;
            pilotRecorder = new PilotSessionRecorder(pilotOutput, config.ParticipantId, config.SessionId);
            double now = sharedClock.Now;
            pilotRecorder.RecordObservation(now, "recording_choices", new Dictionary<string, string>
            {
                { "task_recording", "true" }, { "formal_eye_recording", "true" },
                { "live_head_eye_cloud_sharing", "true" },
                { "live_stimulus_cloud_sharing", PilotConfiguration.OperatorPromptPolicy },
                { "scene_version", WorldSpaceExperimentView.PilotSceneVersion },
                { "tracking_frame", WorldSpaceExperimentView.GeometryVersion },
                { "task_choice_poll_seconds", N(pilotTaskChoiceTime) }, { "eye_choice_poll_seconds", N(now) },
                { "prompt_version", "pilot-software-choices-v2" }, { "scope", "software_choices_not_ethics_consent" }
            });
            foreach (var assigned in pilotClips)
            {
                var meta = assigned.Value.Metadata;
                pilotRecorder.RecordObservation(sharedClock.Now, "yoked_assignment", new Dictionary<string, string>
                {
                    { "task", assigned.Key.ToString() }, { "clip_id", meta.ClipId },
                    { "clip_sha256", assigned.Value.SourceSha256 }, { "source_participant_id", meta.SourceParticipantId },
                    { "source_session_id", meta.SourceSessionId }, { "observer_id", meta.ObserverId },
                    { "coordinate_frame", meta.CoordinateFrameId }, { "duration_seconds", N(meta.DurationSeconds) },
                    { "timeline_basis", meta.TimelineBasis }, { "assignment_policy", "researcher_preassigned_before_training" }
                });
            }
        }

        void DrainPilotEvents()
        {
            if (pilotSession == null || pilotRecorder == null || pilotClosed) return;
            if (!TryWritePilotEvents()) FailPilot("CSV writer failed: " + pilotRecorder.Failure);
        }

        bool TryWritePilotEvents()
        {
            var events = pilotSession.Events;
            while (pilotEventCursor < events.Count)
            {
                if (!pilotRecorder.RecordEvent(events[pilotEventCursor])) return false;
                pilotEventCursor++;
            }
            return true;
        }

        void WithdrawPilot()
        {
            if (pilotSession == null || pilotClosed) return;
            pilotSession.Withdraw();
            FinishPilot();
            if (view == null) return;
            HidePilotAvatar();
            view.SetPilotNotice("Session ended", "Please speak with the researcher.");
        }

        internal void FailPilot(string reason)
        {
            if (pilotClosed) return;
            pilotNotice = reason;
            Debug.LogError("PILOT_STOP: " + reason);
            if (pilotSession != null && pilotSession.Phase != PilotPhase.Ended)
                pilotSession.TechnicalEnd(reason);
            FinishPilot();
            if (view == null) return;
            HidePilotAvatar();
            view.SetPilotNotice("Session stopped",
                "Please speak with the researcher.\nExisting data is retained. Recording is not confirmed.");
        }

        void FinishPilot()
        {
            if (pilotClosed) return;
            pilotClosed = true;
            Camera.onPostRender -= PilotAfterRender;
            // A failed writer must not recursively try to enqueue its own
            // technical-end event. The original records remain available.
            bool recorded = pilotRecorder != null && pilotRecorder.Failure == null && TryWritePilotEvents();
            StopPilotEyeCapture();
            ClosePilotSource(false);
            if (recorded && pilotRenderGate != null && pilotRenderGate.HasObservations && pilotRecorder.Failure == null)
                recorded = pilotRecorder.RecordObservation(sharedClock.Now, "render_callback_summary", pilotRenderGate.Summary());
            pilotRenderGate = null;
            pilotRenderCamera = null;
            if (pilotRecorder != null)
                pilotRecorder.RequestComplete(recorded && pilotRecorder.Failure == null ? pilotSession.EndReason : "RecordingFailed");
            if (pilotLink != null && pilotSession != null && pilotConsent >= 2)
                SendPilotPose(false, PilotBlockAdmission.StateKey(pilotSession), "", "Ended", "");
        }

        void ClosePilot()
        {
            if (!PilotSelected) return;
            if (pilotSession != null && pilotSession.Phase != PilotPhase.Ended) pilotSession.Withdraw();
            FinishPilot();
            // Bounded waits are only allowed when the XR view is shutting down.
            if (pilotRecorder != null) pilotRecorder.Complete(pilotSession.EndReason, 500);
            foreach (var clip in pilotClosingClips) clip.Dispose();
            pilotClosingClips.Clear();
            if (pilotLink != null)
            {
                pilotLink.Dispose();
                pilotLink = null;
            }
        }
    }
}
#endif
