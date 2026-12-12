using System;
using System.Collections.Generic;

namespace AvatarStroop.Core
{
    public sealed partial class PilotSession
    {
        // A brief fallback (e.g. a blink) is logged immediately. Only sustained
        // gaps invalidate the block for paired inference and future playback.
        double? fallbackStart;
        int fallbackEpisodes, sustainedEpisodes;
        double fallbackSeconds, sustainedSeconds;
        bool sustained;
        public bool LiveDegraded => sustainedEpisodes != 0;
        public bool LiveEyeFallback => fallbackStart.HasValue;

        void ResetLiveEyeState()
        {
            liveValidSince = fallbackStart = null;
            liveEyeAvailable = null;
            liveEyeReason = null;
            fallbackSeconds = sustainedSeconds = 0;
            fallbackEpisodes = sustainedEpisodes = 0;
            sustained = false;
        }

        public void SetLiveEyeAvailability(bool available, string reason = null)
        {
            if (Condition != PilotCondition.Live || (Phase != PilotPhase.BlockReady &&
                Phase != PilotPhase.Countdown && Phase != PilotPhase.Formal))
            {
                Tick();
                return;
            }
            double now = Now();
            if (Phase == PilotPhase.Formal && now >= blockEnd)
            {
                Tick();
                return;
            }
            string next = available ? "recovered_or_ready" : reason ?? "unavailable";
            if (available != liveEyeAvailable || next != liveEyeReason)
            {
                // A late recovery poll must account for the whole preceding gap.
                // If the failing side changes, retain the original start time.
                if (available) CloseFallback(now, "recovered");
                else CheckSustainedLoss(now);
                liveEyeAvailable = available;
                liveEyeReason = next;
                liveValidSince = available ? (double?)now : null;
                Emit("eye_availability", "required_for_live", "true", "available", B(available), "reason", next);
                if (!available && Phase == PilotPhase.Formal && !LiveEyeFallback) StartFallback(now);
            }
            Tick();
        }

        void StartFallback(double now)
        {
            fallbackStart = now;
            fallbackEpisodes++;
            Emit("live_eye_fallback", "active", "true", "reason", liveEyeReason ?? "unavailable",
                "start_seconds", N(now), "episode", I(fallbackEpisodes));
        }

        void CheckSustainedLoss(double now)
        {
            if (!fallbackStart.HasValue || sustained ||
                now < fallbackStart.Value + Configuration.LiveEyeLossSeconds) return;
            sustained = true;
            sustainedEpisodes++;
            Emit("live_eye_degradation", "active", "true", "reason", liveEyeReason ?? "unavailable",
                "start_seconds", N(fallbackStart.Value), "episode", I(fallbackEpisodes),
                "threshold_seconds", N(Configuration.LiveEyeLossSeconds));
        }

        void CloseFallback(double end, string reason)
        {
            if (!fallbackStart.HasValue) return;
            CheckSustainedLoss(end);
            double duration = end - fallbackStart.Value;
            fallbackSeconds += duration;
            if (sustained)
            {
                sustainedSeconds += duration;
                Emit("live_eye_degradation", "active", "false", "reason", reason, "episode", I(fallbackEpisodes),
                    "end_seconds", N(end), "duration_seconds", N(duration));
            }
            Emit("live_eye_fallback", "active", "false", "reason", reason, "episode", I(fallbackEpisodes),
                "end_seconds", N(end), "duration_seconds", N(duration), "sustained", B(sustained));
            fallbackStart = null;
            sustained = false;
        }

        void WriteLiveEyeSummary(Dictionary<string,string> fields)
        {
            fields["live_fallback_seconds"] = N(fallbackSeconds);
            fields["live_fallback_episodes"] = I(fallbackEpisodes);
            fields["live_degraded"] = B(LiveDegraded);
            fields["live_degraded_seconds"] = N(sustainedSeconds);
            fields["live_degraded_episodes"] = I(sustainedEpisodes);
        }
    }
}
