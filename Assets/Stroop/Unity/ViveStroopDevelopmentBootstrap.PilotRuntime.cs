#if STROOP_XR_PREVIEW
using System;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;

namespace AvatarStroop.Unity
{
    public sealed partial class ViveStroopDevelopmentBootstrap
    {
        readonly PilotBlockAdmission pilotAdmission = new PilotBlockAdmission();
        ViveStroopDeviceFrame pilotController;
        double pilotInputSampleTime;
        string pilotLastStartRejection;

        // These are snapshots of the input adapter's single read for this frame.
        // Re-reading from OnGUI would consume trigger edges.
        bool PilotControllerReady
        {
            get { return !pilotClosed && pilotInputFrame == Time.frameCount &&
                pilotController != null && pilotController.InputReady; }
        }

        string PilotControllerStatus
        {
            get
            {
                if (pilotClosed) return "Session ended.";
                if (rig == null || !rig.ViewRunning) return "Start the headset view.";
                if (!rig.HeadReady) return "Put on the headset and restore tracking.";
                if (!rig.XrFocused) return "Close the SteamVR menu and return to the classroom.";
                if (pilotInputFrame != Time.frameCount || pilotController == null)
                    return "Waiting for controller input.";
                if (pilotController.InputReady) return "Controller ready";
                if (pilotController.NeutralPending) return "Release Trigger, Menu and the trackpad.";
                if (pilotController.ActionActivationPending) return "Waiting for SteamVR controller actions.";
                return pilotController.Diagnostic ?? "Connect one tracked VIVE controller.";
            }
        }

        string PilotBlockWaitReason
        {
            get
            {
                if (pilotClosed || !pilotPrepared || PilotOperator) return "No participant block is ready.";
                return pilotAdmission.WaitReason(pilotSession, Time.frameCount, sharedClock.Now);
            }
        }

        void RequestPilotBlockStart()
        {
            string reason = PilotBlockWaitReason;
            if (reason != null) throw new InvalidOperationException(reason);
            pilotAdmission.Request(pilotSession, Time.frameCount, sharedClock.Now);
            if (pilotNotice == pilotLastStartRejection) pilotNotice = null;
            pilotLastStartRejection = null;
        }

        string PilotInputWait(bool ready)
        {
            if (!ready || !PilotControllerReady) return PilotControllerStatus;
            if (pilotController.TriggerHeld) return "Release the trigger.";
            if (pilotController.MenuHeld) return "Release the Menu button.";
            if (pilotController.Trackpad.Pressed) return "Release the trackpad.";
            return null;
        }

        // The Photon pump and writer completions also run before XR starts.
        void ServicePilot()
        {
            if (!pilotPrepared) return;
            try
            {
                if (pilotLink != null) pilotLink.Service();
                ReleaseClosedPilotClips();
                if (!pilotClosed) ObservePilotPeer();
                if (pilotClosed) return;
                if (pilotLink != null && pilotLink.Room.Terminal)
                    FailPilot("Photon connection ended: " + (pilotLink.Failure ?? "closed"));
                else if (pilotRecorder != null && pilotRecorder.Failure != null)
                    FailPilot("CSV writer failed: " + pilotRecorder.Failure);
                else DrainPilotEvents();
            }
            catch (Exception e) { FailPilot("Service: " + e.Message); }
        }

        internal void PollPilot(bool ready)
        {
            if (!pilotPrepared || pilotClosed || pilotInputFrame == Time.frameCount) return;
            pilotInputFrame = Time.frameCount;
            try
            {
                var phase = pilotSession == null ? Phase.Preparation : PilotLegacyPhase(pilotSession.Phase);
                pilotController = device == null ? null : device.Read(phase, ready);
                pilotInputSampleTime = sharedClock.Now;
                pilotPoll = rig.PilotEyePoll;
                ReadPilotGaze();
                if (PilotOperator) PollPilotOperator(ready);
                else if (pilotConsent < 2) PollPilotRecordingChoice(ready);
                else PollPilotParticipant(ready);
            }
            catch (Exception e) { FailPilot("Pilot frame: " + e.Message); }
        }

        void PollPilotParticipant(bool ready)
        {
            // A desktop action may have changed the panel since the last XR frame.
            ResetPilotInputOnTransition();
            var inputPhase = pilotSession.Phase;
            ObservePilotTracking(ready);
            var peer = ExchangePilotPose(ready);
            // SetLiveEyeAvailability also ticks the protocol clock and may advance the phase.
            string eyeReason = peer == null ? "operator_pose_unavailable" :
                !pilotEyeValid ? (peer.EyeValid ? "participant_eye_unavailable" : "both_eyes_unavailable") :
                !peer.EyeValid ? "operator_eye_unavailable" : null;
            pilotSession.SetLiveEyeAvailability(eyeReason == null, eyeReason);
            if (pilotSession.Phase == PilotPhase.Formal && pilotSession.Condition == PilotCondition.Live && peer == null)
                pilotSession.InterruptBlock("operator_pose_expired_300ms");

            string rejection = pilotAdmission.Observe(pilotSession, Time.frameCount, sharedClock.Now,
                PilotInputWait(ready), pilotLink.Connected, pilotEyeValid, peer);
            if (rejection != null) pilotNotice = pilotLastStartRejection = rejection;
            UpdatePilotSource(peer);
            UpdatePilotCapture();

            // A press sampled on an old panel cannot acknowledge the next one.
            if (ready && PilotControllerReady && inputPhase == pilotSession.Phase)
                PollPilotAnswer(pilotController);
            ResetPilotInputOnTransition();
            view.ApplyPilotSession(pilotSession, pilotRating, pilotTutorialSelection);
            DrainPilotEvents();
            if (pilotSession.Phase == PilotPhase.Ended) FinishPilot();
        }

        void ObservePilotTracking(bool ready)
        {
            if (ready && pilotController != null && pilotController.DeviceReady)
            {
                pilotTrackingLost = -1;
                return;
            }
            if (pilotTrackingLost < 0) pilotTrackingLost = sharedClock.Now;
            bool active = pilotSession.Phase == PilotPhase.Formal ||
                (pilotSession.Phase == PilotPhase.Countdown && pilotSession.EyeRecordingRequested);
            if (active && sharedClock.Now - pilotTrackingLost >= .3)
                pilotSession.InterruptBlock("headset_or_focus_unavailable");
        }
    }
}
#endif
