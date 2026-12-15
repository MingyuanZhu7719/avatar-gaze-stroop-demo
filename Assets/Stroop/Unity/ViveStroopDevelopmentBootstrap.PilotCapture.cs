#if STROOP_XR_PREVIEW
using System;
using System.Collections.Generic;
using System.Globalization;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;

namespace AvatarStroop.Unity
{
    public sealed partial class ViveStroopDevelopmentBootstrap
    {
        PilotRenderGate pilotRenderGate;
        Camera pilotRenderCamera;
        int pilotCameraOrdinal;

        void PilotAfterRender(Camera camera)
        {
            if (!PilotSelected || pilotSession == null || pilotConsent < 2 || pilotClosed ||
                camera == null || camera != view.PilotCamera || !rig.HeadReady || !rig.XrFocused || camera.cullingMask == 0)
                return;

            // A search cue and a rendered search array have different onsets.
            // Mark only the same pending trial that the classroom actually drew.
            var trial = pilotSession.CurrentTrial;
            if (trial != null && !trial.Onset.HasValue && !pilotSession.TargetPreviewActive &&
                view.PilotRenderedTrialId == trial.Id && (pilotSession.Phase == PilotPhase.Tutorial ||
                    pilotSession.Phase == PilotPhase.Exam || pilotSession.Phase == PilotPhase.Formal))
                PilotAction(() => pilotSession.MarkPresented(trial.Id));

            if (pilotClosed || pilotRecorder == null || !pilotSession.EyeRecordingRequested) return;
            int frame = Time.frameCount;
            var activeEye = camera.stereoActiveEye;
            string pass = activeEye == Camera.MonoOrStereoscopicEye.Left ? "Left" :
                activeEye == Camera.MonoOrStereoscopicEye.Right ? "Right" : "Mono";
            if (!pilotRenderGate.Begin(frame, view.PilotAoiRenderMatches, pass)) return;
            if (pilotRenderCamera != camera) { pilotRenderCamera = camera; pilotCameraOrdinal++; }
            var direction = new Vector3((float)pilotEyeDirection.X, (float)pilotEyeDirection.Y, (float)pilotEyeDirection.Z);
            var fields = view.PilotGazeAoi(rig.PilotHeadPosition, direction, pilotEyeValid);
            foreach (var context in PilotContext()) fields[context.Key] = context.Value;
            AddPilotFrameIdentity(fields);
            fields["analysis_view"] = PilotRenderGate.View;
            fields["render_camera_id"] = "participant_" + pilotCameraOrdinal.ToString(CultureInfo.InvariantCulture);
            fields["render_stereo_eye"] = pass;
            fields["participant_eye_valid"] = pilotEyeValid ? "true" : "false";
            fields["live_eye_fallback"] = pilotSession.LiveEyeFallback ? "true" : "false";
            if (pilotSession.Condition == PilotCondition.Live && pilotSession.Phase == PilotPhase.Formal)
                fields["network_hold"] = pilotAdmission.LinkDelayed ? "true" : "false";
            fields["live_degraded"] = pilotSession.LiveDegraded ? "true" : "false";
            fields["ray_origin_basis"] = "headset_centre_approximation_not_anatomical_eye_origin";
            pilotRenderGate.Commit(frame, pilotRecorder.RecordObservation(sharedClock.Now, "gaze_aoi", fields));
        }

        void UpdatePilotCapture()
        {
            if (pilotRecorder == null) return;
            if (!pilotSession.EyeRecordingRequested)
            {
                StopPilotEyeCapture();
                return;
            }
            if (pilotEyeCapture == null && rig.PilotWorker != null)
            {
                pilotEyeBoundary = sharedClock.Now;
                pilotEyeCapture = new PilotEyeCapture(rig.PilotWorker, pilotRecorder);
            }
            if (pilotEyeCapture != null && pilotEyeCapture.TryStart(pilotEyeBoundary))
                pilotEyeCapture.Drain(sharedClock.Now, PilotContext());

            string issue = pilotEyeCapture == null ? "Native eye capture unavailable: no worker." : pilotEyeCapture.CurrentIssue;
            if (issue != pilotLastCaptureIssue)
            {
                if (pilotNotice == pilotLastCaptureIssue) pilotNotice = null;
                pilotLastCaptureIssue = issue;
                var changed = PilotContext();
                changed["capture_issue"] = issue ?? "";
                changed["capture_id"] = pilotEyeCapture == null ? "" : pilotEyeCapture.CaptureId;
                changed["state"] = issue == null ? "NoCurrentIssue" : "UnavailableOrIncomplete";
                pilotRecorder.RecordObservation(sharedClock.Now, "eye_capture_issue", changed);
                if (issue != null) pilotNotice = issue;
            }
            RecordPilotRenderObservation(issue);
        }

        // Render and SDK acquisition records have different timing bases.
        // Keep the opaque native identity for alignment without conflating them.
        void RecordPilotRenderObservation(string issue)
        {
            var fields = PilotContext();
            fields["eye_valid"] = pilotEyeValid ? "true" : "false";
            fields["head_valid"] = rig.HeadReady ? "true" : "false";
            fields["native_capture_issue"] = issue ?? "";
            fields["native_capture_started"] = (pilotEyeCapture != null && pilotEyeCapture.Started).ToString();
            AddPilotFrameIdentity(fields);
            fields["eye_observed_seconds"] = pilotPoll == null || pilotPoll.Eye == null ? "" : N(pilotPoll.Eye.ObservedLocalSeconds);
            fields["runtime"] = pilotPoll == null ? "Unknown" : pilotPoll.Runtime.ToString();
            fields["calibration"] = pilotPoll == null ? "Unknown" : pilotPoll.Calibration.ToString();
            var p = rig.PilotHeadPosition;
            var q = rig.PilotHeadRotation;
            fields["head_x"] = N(p.x);
            fields["head_y"] = N(p.y);
            fields["head_z"] = N(p.z);
            fields["head_qx"] = N(q.x);
            fields["head_qy"] = N(q.y);
            fields["head_qz"] = N(q.z);
            fields["head_qw"] = N(q.w);
            fields["gaze_world_x"] = N(pilotEyeDirection.X);
            fields["gaze_world_y"] = N(pilotEyeDirection.Y);
            fields["gaze_world_z"] = N(pilotEyeDirection.Z);
            fields["observation_basis"] = "Unity_update_current_head_not_native_capture";
            pilotRecorder.RecordEye(sharedClock.Now, fields);
        }

        void AddPilotFrameIdentity(Dictionary<string, string> fields)
        {
            var eye = pilotPoll == null ? null : pilotPoll.Eye;
            fields["native_frame"] = eye == null ? "" : eye.FrameSequence.ToString(CultureInfo.InvariantCulture);
            fields["native_timestamp"] = eye == null ? "" : eye.Timestamp.ToString(CultureInfo.InvariantCulture);
        }

        Dictionary<string, string> PilotContext()
        {
            return new Dictionary<string, string>
            {
                { "task", pilotSession.Task.ToString() }, { "phase", pilotSession.Phase.ToString() },
                { "condition", pilotSession.Condition.ToString() },
                { "block_index", pilotSession.BlockIndex.ToString(CultureInfo.InvariantCulture) },
                { "block_attempt", pilotSession.BlockAttempt.ToString(CultureInfo.InvariantCulture) },
                { "learning_stage", "formal" },
                { "trial_id", pilotSession.CurrentTrial == null ? "" : pilotSession.CurrentTrial.Id },
                { "purpose", pilotSession.Configuration.SourceLibraryOnly ? "independent_library" : "within_participant_pilot" }
            };
        }

        static string N(double value) { return value.ToString("R", CultureInfo.InvariantCulture); }

        internal void StopPilotEyeCapture()
        {
            if (pilotEyeCapture == null) return;
            pilotEyeCapture.Stop();
            pilotEyeCapture = null;
        }
    }
}
#endif
