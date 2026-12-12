using System;
using System.Globalization;
using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // A desktop click belongs to the exact BlockReady panel that was shown.
    // Only the next input poll can start its countdown. No GUI callback reads
    // the controller, updates eye availability or advances the protocol.
    public sealed class PilotBlockAdmission
    {
        const double MaximumClickAgeSeconds = .3;
        PilotSession observed;
        int block, frame;
        double observedAt;
        string wait;
        bool requested;

        public static string StateKey(PilotSession session)
        {
            return session.Configuration.SessionId + ":" +
                session.TaskIndex.ToString(CultureInfo.InvariantCulture) + ":" +
                session.BlockIndex.ToString(CultureInfo.InvariantCulture);
        }

        public string WaitReason(PilotSession session, int currentFrame, double now)
        {
            if (session == null || session.Phase != PilotPhase.BlockReady)
                return "Finish the current step first.";
            if (requested) return "Checking the start request.";
            if (!SameBlock(session) || frame != currentFrame || !Fresh(now))
                return "Waiting for a current headset and controller check.";
            return wait;
        }

        public void Request(PilotSession session, int currentFrame, double now)
        {
            var reason = WaitReason(session, currentFrame, now);
            if (reason != null) throw new InvalidOperationException(reason);
            requested = true;
        }

        bool SameBlock(PilotSession session)
        {
            // BlockIndex increases across tasks and replacement attempts.
            return ReferenceEquals(session, observed) && session.BlockIndex == block;
        }

        bool Fresh(double now)
        {
            return observedAt >= 0 && now >= observedAt && now - observedAt <= MaximumClickAgeSeconds;
        }

        // Returns a one-time cancellation notice only if a click was rejected.
        // 'peer' has already passed the matching-state and receipt-age checks in TryPose.
        public string Observe(PilotSession session, int currentFrame, double now, string inputWait,
            bool connected, bool participantEyeReady, PilotPeerFrame peer)
        {
            bool consume = requested;
            requested = false;
            bool current = consume && SameBlock(session) && frame + 1 == currentFrame && Fresh(now);
            observed = session;
            block = session.BlockIndex;
            frame = currentFrame;
            observedAt = now;
            wait = Eligibility(session, inputWait, connected, participantEyeReady, peer);
            if (!consume) return null;
            if (!current) return "Start request expired. Check the current block and select Begin block again.";
            if (wait != null) return "Block did not start. " + wait + " Select Begin block again when ready.";
            session.BeginBlock();
            return null;
        }

        static string Eligibility(PilotSession session, string inputWait, bool connected,
            bool participantEyeReady, PilotPeerFrame peer)
        {
            if (session.Phase != PilotPhase.BlockReady) return "The session has moved to another step.";
            if (inputWait != null) return inputWait;
            if (session.Condition == PilotCondition.Live)
            {
                if (!connected) return "Ask the operator to confirm this participant in the room.";
                if (!participantEyeReady) return "Check the participant's headset fit and HTC eye tracking.";
                if (peer == null) return "Waiting for the operator's head pose. Check their headset and room connection.";
                if (!peer.EyeValid) return "Ask the operator to check their HTC eye tracking.";
                var remaining = session.LiveRecoveryRemaining;
                if (remaining > 0)
                    return "Keep both gaze signals stable for " +
                        Math.Ceiling(remaining).ToString(CultureInfo.InvariantCulture) + " s.";
            }
            return session.CanBeginBlock ? null : "Waiting for the block to become ready.";
        }
    }
}
