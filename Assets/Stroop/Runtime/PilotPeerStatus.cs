using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // Ordinary room status and pose expire together. A terminal announcement
    // has no pose and is sent only once, so it must survive a peer disconnect.
    public sealed class PilotPeerStatus
    {
        PilotPeerFrame latest;
        public bool Ended { get; private set; }

        // The link supplies only decoded, ordered frames from the paired peer.
        public void Observe(PilotPeerFrame frame)
        {
            if (Ended) return;
            latest = frame;
            Ended = frame != null && frame.Phase == nameof(PilotPhase.Ended) && !frame.SharePose;
        }

        public PilotPeerFrame Current(double now)
        {
            if (Ended) return latest;
            if (latest == null || !(now >= latest.ReceivedAt) || latest.ReceivedAt < 0) return null;
            if (latest.SharePose && !PilotWozLink.PoseCurrent(latest, latest.StateKey, now,
                PilotWozLink.MaximumPoseAgeSeconds)) return null;
            return now <= latest.ReceivedAt + PilotWozLink.MaximumPoseAgeSeconds ? latest : null;
        }
    }
}
