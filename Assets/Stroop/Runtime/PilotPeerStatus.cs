using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // A delayed status cannot drive a new readiness label. A terminal announcement
    // has no pose and is sent only once, so it must survive a peer disconnect.
    public sealed class PilotPeerStatus
    {
        PilotPeerFrame latest;
        public bool Ended { get; private set; }
        public bool HasReceived { get; private set; }

        // The link supplies only decoded, ordered frames from the paired peer.
        public void Observe(PilotPeerFrame frame)
        {
            if (Ended) return;
            if (frame != null) HasReceived = true;
            latest = frame;
            Ended = frame != null && frame.Phase == nameof(PilotPhase.Ended) && !frame.SharePose;
        }

        public PilotPeerFrame Current(double now)
        {
            if (Ended) return latest;
            if (latest == null || !(now >= latest.ReceivedAt) || latest.ReceivedAt < 0) return null;
            if (latest.SharePose && !PilotWozLink.PoseCurrent(latest, latest.StateKey, now,
                PilotWozLink.DelayedPoseSeconds)) return null;
            return now <= latest.ReceivedAt + PilotWozLink.DelayedPoseSeconds ? latest : null;
        }
    }
}
