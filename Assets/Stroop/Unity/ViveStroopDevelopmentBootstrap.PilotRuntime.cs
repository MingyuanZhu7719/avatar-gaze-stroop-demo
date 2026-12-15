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
        bool pilotHeadsetRetry;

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
                if (rig == null || !rig.ViewRunning) return "Waiting for the headset.";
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

        string PilotInputWait(bool ready)
        {
            if (pilotRun.ExitPending) return "Resolve the exit or withdrawal prompt to continue.";
            if (!ready || !PilotControllerReady) return PilotControllerStatus;
            if (pilotController.TriggerHeld) return "Release the trigger.";
            if (pilotController.MenuHeld) return "Release the Menu button.";
            if (pilotController.Trackpad.Pressed) return "Release the trackpad.";
            return null;
        }

        // Connected means the explicit operator confirmation and the peer
        // handshake succeeded. Never start XR from a repaint or a room join.
        bool CanStartPilotHeadset => pilotPrepared && !pilotClosed && !pilotRun.ExitPending &&
            pilotLink?.Connected == true && !rig.PilotQuitting && !rig.ViewRunning &&
            pilotConsent == 0 && pilotRecorder == null;

        void StartPairedPilotHeadset()
        {
            if ((pilotScreen.ViewAttempted && !pilotHeadsetRetry) || !CanStartPilotHeadset) return;
            bool initial = !pilotScreen.ViewAttempted;
            pilotScreen.ViewAttempted = true;
            pilotHeadsetRetry = false;
            if (initial && !PilotOperator) pilotSetup.RememberSettings();
            // BeginView can synchronously close the pilot on an XR failure.
            rig.PilotStartView();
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
                else
                {
                    DrainPilotEvents();
                    StartPairedPilotHeadset();
                }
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
                else if (pilotConsent < 2)
                {
                    // Before the recording choices, only advertise generic setup.
                    SendPilotPose(false, "setup", "", nameof(PilotPhase.Setup), "",
                        participantReadiness: PilotReadiness.Setup);
                    PollPilotRecordingChoice(ready && !pilotRun.ExitPending);
                }
                else PollPilotParticipant(ready);
            }
            catch (Exception e) { FailPilot("Pilot frame: " + e.Message); }
        }

        void PollPilotParticipant(bool ready)
        {
            // Reset input gates before reading an answer on a new panel.
            ResetPilotInputOnTransition();
            var inputPhase = pilotSession.Phase;
            ObservePilotTracking(ready);
            SendPilotParticipantState(ready);
            double admissionTime = sharedClock.Now;
            var peer = pilotAdmission.Advance(pilotSession, admissionTime, PilotInputWait(ready),
                pilotLink.Connected, pilotEyeValid, pilotLink.Latest);

            UpdatePilotSource(peer, admissionTime);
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
            // Pre-start loss returns to readiness without consuming an attempt.
            if (pilotSession.Phase == PilotPhase.Formal && sharedClock.Now - pilotTrackingLost >= .3)
                pilotSession.InterruptBlock("headset_or_focus_unavailable");
        }
    }
}
#endif
