using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // Values are part of the pilot wire format. Only the participant transmits
    // them. The observer computes its own line from the local headset poll.
    public enum PilotReadiness : byte
    {
        Unknown, Ready, Headset, Focus, Controller, ReleaseButtons, CheckGaze,
        HeadOnly, Setup, ExitPrompt, Recovering, Trigger, Resting, Syncing
    }

    public static class PilotReadinessRules
    {
        public static PilotReadiness Equipment(bool tracked, bool focused, bool exiting)
        {
            if (exiting) return PilotReadiness.ExitPrompt;
            if (!tracked) return PilotReadiness.Headset;
            return focused ? PilotReadiness.Ready : PilotReadiness.Focus;
        }

        public static PilotReadiness Operator(PilotPeerFrame peer, PilotReadiness equipment, bool eyeValid)
        {
            if (equipment != PilotReadiness.Ready || peer == null || peer.Condition != nameof(PilotCondition.Live) || eyeValid)
                return equipment;
            if (peer.Phase == nameof(PilotPhase.BlockReady)) return PilotReadiness.CheckGaze;
            if (peer.Phase == nameof(PilotPhase.Countdown) || peer.Phase == nameof(PilotPhase.Formal))
                return PilotReadiness.HeadOnly;
            return equipment;
        }

        public static PilotReadiness Participant(PilotSession session, PilotReadiness equipment,
            bool controllerReady, bool releaseButtons, bool eyeValid)
        {
            if (equipment != PilotReadiness.Ready) return equipment;
            if (session == null || session.Phase == PilotPhase.Setup) return PilotReadiness.Setup;
            if (session.Phase == PilotPhase.Ended) return PilotReadiness.Unknown;
            bool preparing = session.Phase == PilotPhase.BlockReady || session.IsBlockCountdown;
            if (preparing && releaseButtons) return PilotReadiness.ReleaseButtons;
            if (!controllerReady) return PilotReadiness.Controller;
            if (session.Phase == PilotPhase.Rest)
                return session.RestRemaining > 0 ? PilotReadiness.Resting : PilotReadiness.Trigger;
            if (session.Phase == PilotPhase.ExamReady || session.Phase == PilotPhase.ExamResult ||
                session.Phase == PilotPhase.TaskComplete) return PilotReadiness.Trigger;
            if (session.Condition == PilotCondition.Live)
            {
                if (session.Phase == PilotPhase.BlockReady)
                {
                    if (!eyeValid) return PilotReadiness.CheckGaze;
                    if (session.LiveRecoveryRemaining > 0) return PilotReadiness.Recovering;
                }
                if (!eyeValid && (session.IsBlockCountdown || session.Phase == PilotPhase.Formal))
                    return PilotReadiness.HeadOnly;
            }
            return PilotReadiness.Ready;
        }

        internal static bool ValidPacket(PilotPeerFrame frame)
        {
            var state = frame.ParticipantReadiness;
            if ((byte)state > (byte)PilotReadiness.Resting) return false; // Syncing is local only.
            if (frame.OperatorReady && (state != PilotReadiness.Unknown || frame.ParticipantLinkDelayed))
                return false;
            if (frame.ParticipantLinkDelayed && frame.Phase != nameof(PilotPhase.BlockReady) &&
                frame.Phase != nameof(PilotPhase.Countdown) && frame.Phase != nameof(PilotPhase.Formal)) return false;
            if (state == PilotReadiness.CheckGaze || state == PilotReadiness.HeadOnly || state == PilotReadiness.Recovering)
            {
                if (frame.Condition != nameof(PilotCondition.Live) || !frame.SharePose || !frame.HeadValid) return false;
                if (state == PilotReadiness.HeadOnly)
                    return !frame.EyeValid && (frame.Phase == nameof(PilotPhase.Countdown) || frame.Phase == nameof(PilotPhase.Formal));
                return frame.Phase == nameof(PilotPhase.BlockReady) && frame.EyeValid == (state == PilotReadiness.Recovering);
            }
            return true;
        }

        public static string Caption(PilotReadiness state)
        {
            switch (state)
            {
                case PilotReadiness.Ready: return "Ready";
                case PilotReadiness.Headset: return "Check headset";
                case PilotReadiness.Focus: return "Close VR menu";
                case PilotReadiness.Controller: return "Check controller";
                case PilotReadiness.ReleaseButtons: return "Release buttons";
                case PilotReadiness.CheckGaze: return "Check gaze";
                case PilotReadiness.HeadOnly: return "Head only";
                case PilotReadiness.Setup: return "Setup";
                case PilotReadiness.ExitPrompt: return "Exit prompt";
                case PilotReadiness.Recovering: return "Stabilising";
                case PilotReadiness.Trigger: return "Pull trigger";
                case PilotReadiness.Resting: return "Resting";
                case PilotReadiness.Syncing: return "Signal delayed";
                default: return "Waiting";
            }
        }
    }
}
