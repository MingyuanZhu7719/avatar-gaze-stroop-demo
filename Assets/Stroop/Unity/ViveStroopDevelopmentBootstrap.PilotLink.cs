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
                return pilotLink.TryPose(key, PilotWozLink.MaximumPoseAgeSeconds, out peer);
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

        void PollPilotOperator(bool ready)
        {
            view.SetPilotNotice(null, null);
            var remote = PilotCurrentRemote;
            bool share = remote != null && remote.SharePose;
            SendPilotPose(share && ready, remote == null ? "waiting" : remote.StateKey, "",
                remote == null ? "Waiting" : remote.Phase, remote == null ? "" : remote.Condition);
            // If the remote pose has expired, the HUD must not say the participant is visible.
            view.SetPilotOperatorState(remote);
            if (share) view.ApplyPilotAvatar(remote.Position, remote.HeadRotation, remote.EyeDirection,
                remote.HeadValid, remote.EyeValid, true);
            else HidePilotAvatar();
        }

        PilotPeerFrame ExchangePilotPose(bool ready)
        {
            pilotStateKey = PilotBlockAdmission.StateKey(pilotSession);
            var phase = pilotSession.Phase;
            bool live = pilotSession.Condition == PilotCondition.Live &&
                (phase == PilotPhase.BlockReady || phase == PilotPhase.Countdown || phase == PilotPhase.Formal);
            SendPilotPose(live && ready, pilotStateKey, pilotSession.Task.ToString(),
                phase.ToString(), pilotSession.Condition.ToString());
            PilotPeerFrame peer;
            if (live && pilotLink.TryPose(pilotStateKey, PilotWozLink.MaximumPoseAgeSeconds, out peer))
                return peer;
            return null;
        }

        void SendPilotPose(bool share, string key, string task, string phase, string condition)
        {
            if (pilotLink == null || !pilotLink.Connected) return;
            string state = key + "/" + phase + "/" + share;
            if (sharedClock.Now < pilotNextSend && state == pilotLastState) return;
            // Status has no pose. Keep the heartbeat below its 300 ms lease,
            // but avoid sending 30 identical waiting packets per second.
            pilotNextSend = sharedClock.Now + (share ? 1.0 / 30 : .1);
            pilotLastState = state;
            var frame = new PilotPeerFrame
            {
                StateKey = key, Task = task, Phase = phase, Condition = condition, SharePose = share
            };
            // Do not even populate pose fields in status-only messages. The codec
            // independently rejects sharing outside a Live observer window.
            if (share)
            {
                var q = rig.PilotHeadRotation;
                frame.HeadValid = rig.HeadReady;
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
