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
                  now <= status.ReceivedAt + PilotWozLink.MaximumPoseAgeSeconds))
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
        // Return only a fresh Live pose to the renderer and recording pipeline.
        public PilotPeerFrame Advance(PilotSession session, double now, string inputWait,
            bool connected, bool participantEyeReady, PilotPeerFrame status)
        {
            bool live = session.Condition == PilotCondition.Live &&
                (session.Phase == PilotPhase.BlockReady || session.IsBlockCountdown || session.Phase == PilotPhase.Formal);
            var pose = live && connected && PilotWozLink.PoseCurrent(status, StateKey(session), now,
                PilotWozLink.MaximumPoseAgeSeconds) ? status : null;
            bool waiting = session.Phase == PilotPhase.BlockReady;
            bool counting = session.IsBlockCountdown;
            WaitReason = waiting || counting ? EquipmentWait(session, now, inputWait, connected, status, pose) : null;

            if (counting && WaitReason != null)
            {
                session.CancelBlockCountdown(inputWait != null ? "participant_not_ready" :
                    !connected ? "room_unavailable" : "operator_not_ready");
                return null;
            }

            string eyeReason = pose == null ? "operator_pose_unavailable" :
                !participantEyeReady ? (pose.EyeValid ? "participant_eye_unavailable" : "both_eyes_unavailable") :
                !pose.EyeValid ? "operator_eye_unavailable" : null;
            session.SetLiveEyeAvailability(eyeReason == null, eyeReason);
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
