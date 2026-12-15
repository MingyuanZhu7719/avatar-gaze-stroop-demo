#if STROOP_XR_PREVIEW
using System;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;

namespace AvatarStroop.Unity
{
    public sealed partial class ViveStroopDevelopmentBootstrap
    {
        readonly PilotPeerStatus pilotPeerStatus = new PilotPeerStatus();
        PilotPrompt pilotLastPrompt;

        // Status frames may describe non-Live phases, but only a fresh,
        // matching Live frame is allowed to drive a head or gaze.
        PilotPeerFrame PilotCurrentRemote
        {
            get
            {
                if (!pilotPeerStatus.Ended && (pilotClosed || pilotLink == null || !pilotLink.Connected)) return null;
                return pilotPeerStatus.Current(sharedClock.Now);
            }
        }

        bool PilotPeerPoseReady
        {
            get
            {
                var remote = PilotCurrentRemote;
                if (remote == null || !remote.SharePose || pilotClosed || pilotLink == null) return false;
                string key = PilotOperator ? remote.StateKey : pilotStateKey;
                PilotPeerFrame peer;
                return pilotLink.TryPose(key, PilotWozLink.DelayedPoseSeconds, out peer);
            }
        }

        void ObservePilotPeer()
        {
            pilotPeerStatus.Observe(pilotLink != null && pilotLink.Connected ? pilotLink.Latest : null);
            if (!PilotOperator || !pilotPeerStatus.Ended) return;
            view.SetPilotNotice(null, null);
            view.SetPilotOperatorState(PilotCurrentRemote);
            HidePilotAvatar();
            FinishPilot();
        }

        PilotReadiness PilotEquipment(bool ready)
        {
            return PilotReadinessRules.Equipment(ready || rig.HeadReady, ready, pilotRun.ExitPending);
        }

        void PollPilotOperator(bool ready)
        {
            view.SetPilotNotice(null, null);
            var remote = PilotCurrentRemote;
            bool share = remote != null && remote.SharePose;
            bool acknowledge = PilotBlockAdmission.CanAcknowledge(remote, ready && !pilotRun.ExitPending);
            SendPilotPose(share && ready, remote == null ? "waiting" : remote.StateKey, "",
                remote == null ? "Waiting" : remote.Phase, remote == null ? "" : remote.Condition, acknowledge);
            var local = PilotReadinessRules.Operator(remote, PilotEquipment(ready), pilotEyeValid);
            view.SetPilotOperatorState(remote, local, remote == null && pilotPeerStatus.HasReceived);
            if (share) view.ApplyPilotAvatar(remote.Position, remote.HeadRotation, remote.EyeDirection,
                remote.HeadValid, remote.EyeValid, true);
            else HidePilotAvatar();
        }

        void SendPilotParticipantState(bool ready)
        {
            pilotStateKey = PilotBlockAdmission.StateKey(pilotSession);
            var phase = pilotSession.Phase;
            bool live = pilotSession.Condition == PilotCondition.Live &&
                (phase == PilotPhase.BlockReady || phase == PilotPhase.Countdown || phase == PilotPhase.Formal);
            bool release = pilotController != null && (pilotController.NeutralPending ||
                (PilotControllerReady && (pilotController.TriggerHeld || pilotController.MenuHeld || pilotController.Trackpad.Pressed)));
            var readiness = PilotReadinessRules.Participant(pilotSession, PilotEquipment(ready), PilotControllerReady,
                release, pilotEyeValid);
            bool delayed = pilotAdmission.LinkDelayed && (phase == PilotPhase.BlockReady ||
                pilotSession.IsBlockCountdown || phase == PilotPhase.Formal && live);
            bool showingLive = live && ready && phase == PilotPhase.Formal && !pilotRun.ExitPending;
            var prompt = showingLive
                ? PilotPrompt.Capture(pilotSession, view.PilotTargetVisible, view.PilotTrialVisible) : null;
            SendPilotPose(live && ready, pilotStateKey, showingLive ? pilotSession.Task.ToString() : "",
                phase.ToString(), pilotSession.Condition.ToString(), false,
                pilotSession.IsBlockCountdown ? (byte)Math.Max(1, Math.Ceiling(pilotSession.CountdownRemaining)) : (byte)0,
                readiness, delayed, prompt, pilotSession.BlockSecondsRemaining, pilotSession.InterruptedRest);
        }

        void SendPilotPose(bool share, string key, string task, string phase, string condition,
            bool operatorReady = false, byte countdown = 0,
            PilotReadiness participantReadiness = PilotReadiness.Unknown, bool participantLinkDelayed = false,
            PilotPrompt prompt = null, ushort remaining = 0, bool interruptedRest = false)
        {
            if (pilotLink == null || !pilotLink.Connected) return;
            string state = key + "/" + phase + "/" + share + "/" + operatorReady + "/" + countdown +
                "/" + participantReadiness + "/" + participantLinkDelayed + "/" + remaining + "/" + interruptedRest;
            bool samePrompt = prompt == null ? pilotLastPrompt == null : prompt.SameDisplay(pilotLastPrompt);
            if (sharedClock.Now < pilotNextSend && state == pilotLastState && samePrompt) return;
            pilotLastPrompt = prompt;
            // Both directions refresh readiness. Idle setup
            // traffic remains throttled, including while the headset starts.
            bool preparing = phase == nameof(PilotPhase.BlockReady) ||
                (phase == nameof(PilotPhase.Countdown) && !String.IsNullOrEmpty(condition));
            pilotNextSend = sharedClock.Now + (share || preparing ? 1.0 / 30 : .1);
            pilotLastState = state;
            var frame = new PilotPeerFrame
            {
                StateKey = key, Task = task, Phase = phase, Condition = condition, SharePose = share,
                OperatorReady = operatorReady, CountdownSeconds = countdown,
                BlockSecondsRemaining = remaining, InterruptedRest = interruptedRest,
                ParticipantReadiness = participantReadiness, ParticipantLinkDelayed = participantLinkDelayed
            };
            // Do not even populate pose fields in status-only messages. The codec
            // independently rejects sharing outside a Live observer window.
            if (share)
            {
                var q = rig.PilotHeadRotation;
                frame.HeadValid = rig.HeadReady;
                if (frame.HeadValid && !PilotOperator) frame.Prompt = prompt;
                frame.EyeValid = frame.HeadValid && pilotEyeValid;
                frame.Position = ToVec(rig.PilotHeadPosition);
                frame.HeadRotation = new Rotation(q.x, q.y, q.z, q.w);
                frame.EyeDirection = pilotEyeDirection;
            }
            pilotLink.Send(frame);
        }

        void ReadPilotGaze()
        {
            pilotEyeValid = false;
            pilotEyeDirection = new Vec3(0, 0, 1);
            var eye = pilotPoll == null ? null : pilotPoll.Eye;
            if (eye == null || eye.NoUser || pilotPoll.Runtime != ViveEyeRuntimeState.Working ||
                !pilotPoll.EyeDeviceConnected || eye.Combined == null || !eye.Combined.DirectionReportedValid)
                return;
            double age = sharedClock.Now - eye.ObservedLocalSeconds;
            Vec3 unit;
            if (!(age >= 0 && age <= .1) ||
                !ViveProEyeSdkDirection.TryGetUnitDirection(eye.Combined.Direction, out unit)) return;
            Vector3 world = rig.PilotHeadRotation * new Vector3((float)-unit.X, (float)unit.Y, (float)unit.Z);
            pilotEyeDirection = ToVec(world.normalized);
            pilotEyeValid = rig.HeadReady;
        }
    }
}
#endif
