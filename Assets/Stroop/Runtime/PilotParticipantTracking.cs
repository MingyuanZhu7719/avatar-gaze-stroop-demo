using System;

namespace AvatarStroop.Runtime
{
    // All times come from the participant poll. The headset and input device
    // have independent loss intervals. Neither uses gaze validity as a gate.
    internal sealed class PilotParticipantTracking
    {
        internal const double GraceSeconds = .3;
        internal const string Controller = "participant_controller_unavailable";
        internal const string Focus = "participant_focus_unavailable";
        internal const string Head = "participant_headset_unavailable";
        double displayLost = -1, controllerLost = -1;
        int lastState = -1;
        internal bool Changed { get; private set; }
        internal string Status { get; private set; }
        internal double LossSeconds { get; private set; }

        internal void Reset()
        {
            displayLost = controllerLost = -1;
            lastState = -1;
            Status = null;
            LossSeconds = 0;
            Changed = false;
        }

        internal string Observe(double now, bool head, bool focused, bool device, bool targetPreview)
        {
            if (now < 0 || double.IsNaN(now) || double.IsInfinity(now))
                throw new ArgumentOutOfRangeException("now");
            int state = (head ? 1 : 0) | (focused ? 2 : 0) | (device ? 4 : 0);
            Changed = lastState != state;
            lastState = state;
            bool display = head && focused;
            if (!display)
            {
                // The input adapter needs an active presentation. Do not
                // misattribute a masked controller read to a second failure.
                controllerLost = -1;
                if (displayLost < 0) displayLost = now;
                Status = !head ? Head : Focus;
                LossSeconds = now - displayLost;
                return now >= displayLost + GraceSeconds ? Status : null;
            }
            displayLost = -1;
            if (!device)
            {
                if (controllerLost < 0) controllerLost = now;
                Status = Controller;
                LossSeconds = now - controllerLost;
                // No response is possible during the target-only preview.
                // It never extends the preview, response clock or block. A
                // sustained loss still interrupts before the array is shown.
                return !targetPreview && now >= controllerLost + GraceSeconds ? Status : null;
            }
            Status = "ready";
            controllerLost = -1;
            LossSeconds = 0;
            return null;
        }
    }
}
