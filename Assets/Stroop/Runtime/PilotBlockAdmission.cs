using System;
using System.Globalization;
using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // Only the participant's input poll drives the protocol clock. Desktop
    // rendering and button events cannot arm or advance a formal countdown.
    public sealed class PilotBlockAdmission
    {
        public string WaitReason { get; private set; }
        public bool LinkDelayed { get; private set; }
        PilotPeerFrame lastHead, heldHead;

        // Waiting and a skipped dispatcher poll are both gaps, not a negative
        // headset acknowledgement. Never carry a pose across a different key.
        static bool WaitingForLink(PilotPeerFrame status, string key, string condition, double now, bool playing)
        {
            if (status == null) return true;
            if (status.StateKey == "waiting" && status.Phase == "Waiting" && !status.SharePose) return true;
            if (status.StateKey != key || status.Condition != condition) return false;
            if (playing && (!status.SharePose || !status.HeadValid ||
                (status.Phase != nameof(PilotPhase.Countdown) && status.Phase != nameof(PilotPhase.Formal))))
                return false;
            return status.ReceivedAt >= 0 && now > status.ReceivedAt + PilotWozLink.DelayedPoseSeconds;
        }

        void ForgetHead()
        {
            lastHead = null;
            heldHead = null;
        }

        PilotPeerFrame ContinueLive(PilotSession session, string key, bool connected, PilotPeerFrame pose)
        {
            if (pose != null && pose.Phase != nameof(PilotPhase.BlockReady)) return pose;
            if (connected && LinkDelayed)
            {
                // Retain the last rendered orientation, but never its measured
                // gaze, readiness or RTT. No elapsed duration ends this block.
                if (lastHead == null || lastHead.StateKey != key) return null;
                return heldHead ?? (heldHead = lastHead.HoldHead());
            }

            // An explicit tracking failure, wrong stream or lost room is not
            // packet delay. The scheduled block end still wins at its deadline.
            session.Tick();
            if (session.Phase == PilotPhase.Formal)
                session.InterruptBlock(connected ? "operator_pose_invalid" : "room_unavailable");
            ForgetHead();
            return null;
        }

        public static string StateKey(PilotSession session)
        {
            return session.Configuration.SessionId + ":" +
                session.TaskIndex.ToString(CultureInfo.InvariantCulture) + ":" +
                session.BlockIndex.ToString(CultureInfo.InvariantCulture);
        }

        // The operator only acknowledges a current request. Non-Live conditions
        // use status alone. Eye availability is a separate Live admission check.
        public static bool CanAcknowledge(PilotPeerFrame request, bool headsetReady)
        {
            return headsetReady && request != null && !String.IsNullOrEmpty(request.Condition) &&
                (request.Phase == nameof(PilotPhase.BlockReady) ||
                 request.Phase == nameof(PilotPhase.Countdown) && request.CountdownSeconds > 0) &&
                (request.Condition != nameof(PilotCondition.Live) || request.SharePose && request.HeadValid);
        }

        static string EquipmentWait(PilotSession session, double now, string inputWait,
            bool connected, PilotPeerFrame status, PilotPeerFrame pose)
        {
            if (inputWait != null) return inputWait;
            if (!connected) return "Ask the operator to confirm this participant in the room.";
            // Do not accept a delayed acknowledgement from a previous task,
            // block, replacement attempt or cancelled countdown.
            if (status == null || status.StateKey != StateKey(session) ||
                status.Condition != session.Condition.ToString() ||
                !(status.ReceivedAt >= 0 && now >= status.ReceivedAt &&
                  now <= status.ReceivedAt + PilotWozLink.DelayedPoseSeconds))
                return "Waiting for the operator to receive this block.";
            bool acknowledged = status.Phase == nameof(PilotPhase.BlockReady);
            if (session.IsBlockCountdown)
            {
                // The first replies still refer to BlockReady for one round trip.
                acknowledged = status.Phase == nameof(PilotPhase.Countdown) ||
                    (acknowledged && session.CountdownRemaining > session.Configuration.CountdownSeconds - 1);
            }
            if (!acknowledged || !status.OperatorReady)
                return "Waiting for the operator's headset and classroom view.";
            if (session.Condition == PilotCondition.Live && pose == null)
                return "Waiting for the operator's head pose.";
            return null;
        }

        // Advance once per participant poll. Validate equipment BEFORE the call
        // to SetLiveEyeAvailability, which can tick across the countdown deadline.
        // Delayed formal frames are marked for display and recording only.
        public PilotPeerFrame Advance(PilotSession session, double now, string inputWait,
            bool connected, bool participantEyeReady, PilotPeerFrame status)
        {
            bool live = session.Condition == PilotCondition.Live &&
                (session.Phase == PilotPhase.BlockReady || session.IsBlockCountdown || session.Phase == PilotPhase.Formal);
            bool waiting = session.Phase == PilotPhase.BlockReady;
            bool counting = session.IsBlockCountdown;
            bool playing = live && session.Phase == PilotPhase.Formal;
            string key = StateKey(session);
            if (!playing || lastHead?.StateKey != key) ForgetHead();
            LinkDelayed = connected && (playing || waiting || counting) &&
                WaitingForLink(status, key, session.Condition.ToString(), now, playing);
            var pose = live && connected && PilotWozLink.PoseCurrent(status, key, now,
                PilotWozLink.DelayedPoseSeconds) ? status : null;
            WaitReason = waiting || counting ? EquipmentWait(session, now, inputWait, connected, status, pose) : null;

            if (counting && WaitReason != null)
            {
                // Keep the original countdown deadline during a transport gap.
                // Do not call Tick at zero until a matching reply comes back.
                if (LinkDelayed && inputWait == null)
                {
                    WaitReason = "Waiting for the operator signal to resume.";
                    return null;
                }
                session.CancelBlockCountdown(inputWait != null ? "participant_not_ready" :
                    !connected ? "room_unavailable" : "operator_not_ready");
                return null;
            }

            if (playing) pose = ContinueLive(session, key, connected, pose);
            string eyeReason = playing && LinkDelayed ? "operator_network_gap" :
                pose == null ? "operator_pose_unavailable" :
                !participantEyeReady ? (pose.EyeValid ? "participant_eye_unavailable" : "both_eyes_unavailable") :
                !pose.EyeValid ? "operator_eye_unavailable" : null;
            session.SetLiveEyeAvailability(eyeReason == null, eyeReason);
            if (session.Phase == PilotPhase.Formal && live && pose != null && !pose.NetworkHeld)
            {
                lastHead = pose;
                heldHead = null;
            }
            if (session.Phase != PilotPhase.Formal)
            {
                ForgetHead();
                if (!session.IsBlockCountdown && session.Phase != PilotPhase.BlockReady) LinkDelayed = false;
            }
            if (!waiting || WaitReason != null) return pose;

            if (live && !participantEyeReady)
                WaitReason = "Waiting for the participant's eye signal. Look ahead and check the headset fit.";
            else if (live && !pose.EyeValid)
                WaitReason = "Waiting for the operator's eye signal. Check HTC eye tracking.";
            else if (session.LiveRecoveryRemaining > 0)
                WaitReason = "Keep both gaze signals stable for " +
                    Math.Ceiling(session.LiveRecoveryRemaining).ToString(CultureInfo.InvariantCulture) + " s.";
            else if (session.CanBeginBlock)
                session.BeginBlock();
            else
                WaitReason = "Waiting for the block to become ready.";
            return pose;
        }
    }
}
