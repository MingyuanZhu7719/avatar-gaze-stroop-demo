using System.Collections.Generic;
using System.Globalization;

namespace AvatarStroop.Runtime
{
    // Only the participant's selected headset-centre view calls this gate.
    // Unity frameCount is monotone on its main thread. Commit *after* enqueue.
    // Do not gate presentation acknowledgements, native samples or live poses.
    public sealed class PilotRenderGate
    {
        public const string View = "headset_centre";
        int writtenFrame = -1;
        int seenFrame = -1;
        long perFrame, maximum, attempts, unmatched, skipped, written, failed;
        long left, right, mono, other;
        public bool Begin(int frame, bool matches, string pass)
        {
            attempts++;
            if (seenFrame != frame)
            {
                seenFrame = frame;
                perFrame = 0;
            }
            if (++perFrame > maximum)
                maximum = perFrame;
            if (pass == "Left")
                left++;
            else if (pass == "Right")
                right++;
            else if (pass == "Mono")
                mono++;
            else
                other++;
            if (!matches || frame < 0)
            {
                unmatched++;
                return false;
            }
            if (frame <= writtenFrame)
            {
                skipped++;
                return false;
            }
            return true;
        }

        public void Commit(int frame, bool accepted)
        {
            if (!accepted)
            {
                failed++;
                return;
            }
            writtenFrame = frame;
            written++;
        }

        public bool HasObservations
        {
            get
            {
                return attempts != 0;
            }
        }
        static string N(long n)
        {
            return n.ToString(CultureInfo.InvariantCulture);
        }
        public Dictionary<string, string> Summary()
        {
            return new Dictionary<string, string> {
                {"analysis_view",View}, {"authorized_callbacks",N(attempts)}, {"unmatched_render",N(unmatched)},
                {"duplicate_skipped",N(skipped)}, {"accepted_rows",N(written)}, {"enqueue_failed",N(failed)},
                {"left_callbacks",N(left)}, {"right_callbacks",N(right)}, {"mono_callbacks",N(mono)},
                {"other_callbacks",N(other)}, {"max_callbacks_per_frame",N(maximum)}
            };
        }
    }
}
