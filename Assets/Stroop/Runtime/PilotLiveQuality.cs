#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static AvatarStroop.Runtime.PilotStudyAnalysis;

namespace AvatarStroop.Runtime
{
    internal static class PilotStats
    {
        // Inclusive sample quantile, R type 7. Caller sorts once.
        internal static double? Quantile(double[] sorted, double p)
        {
            if (sorted.Length == 0)
                return null;
            double index = (sorted.Length - 1) * p;
            int i = (int) index;
            return sorted[i] + (sorted[(int) Math.Ceiling(index)] - sorted[i]) * (index - i);
        }
        internal static double? Ratio(double n, double d) => d > 0 ? (double?) (n / d) : null;
    }

    // Times are participant-local unless explicitly identified as source times.
    // A later operator packet may legitimately acknowledge the same echo.
    internal sealed class PilotLiveQuality
    {
        internal sealed class Signal
        {
            internal int Valid, Invalid, Unknown;
            internal void Add(bool? value)
            {
                if (value == true)
                    Valid++;
                else if (value == false)
                    Invalid++;
                else
                    Unknown++;
            }
        }

        internal sealed class Echo
        {
            internal string Clock, Sequence;
            internal double Time, Rtt;
            internal double? Sent, Receipt;
            internal int Repetitions, LaterReplies;
            internal bool Conflict;
        }

        internal sealed class Segment
        {
            internal string Clock, Sequence;
            internal double First, Last;
            internal int Count;
            internal double? Peak;
        }

        internal sealed class Hold
        {
            internal readonly int Threshold;
            internal readonly List<Segment> Segments = new List<Segment>();
            readonly HashSet<object> sources = new HashSet<object>();
            int rows, runs;
            bool active, unidentified;
            double last;
            string lastClock;
            Segment current;
            internal int Known, Unknown, FlagConflicts;
            internal int? Rows => Known > 0 && Unknown == 0 ? (int?) rows : null;
            internal int? Runs => Rows.HasValue ? (int?) runs : null;
            internal int? Sources => Rows.HasValue && !unidentified ? (int?) sources.Count : null;
            internal int? SameSourceRuns => Sources.HasValue ? (int?) Segments.Count : null;

            internal Hold(int threshold)
            {
                Threshold = threshold;
            }
            internal void Observe(string clock, string sequence, double time, double? age, bool? flag)
            {
                bool? over = age.HasValue ? (bool?) (age.Value > Threshold / 1000d) : flag;
                if (flag.HasValue && age.HasValue && flag != over && Math.Abs(age.Value - Threshold / 1000d) > 1e-9)
                    FlagConflicts++;
                if (over.HasValue)
                    Known++;
                else
                    Unknown++;
                if (over != true)
                {
                    active = false;
                    return;
                }
                rows++;
                bool continuous = active && clock == lastClock && time > last && time - last <= .1 + 1e-9;
                if (!continuous)
                    runs++;
                if (sequence == "")
                    unidentified = true;
                else
                    sources.Add(new
                    {
                        clock,
                        sequence
                    });
                if (!continuous || sequence == "" || sequence != current.Sequence)
                {
                    current = new Segment { Clock = clock, Sequence = sequence, First = time };
                    Segments.Add(current);
                }
                current.Count++;
                current.Last = time;
                if (age.HasValue && (!current.Peak.HasValue || age > current.Peak))
                    current.Peak = age;
                last = time;
                lastClock = clock;
                active = true;
            }
        }

        internal struct PoseSource
        {
            internal string Sequence;
            internal double? Sent, Receipt;
        }
        internal readonly List<PoseSource> Provenance = new List<PoseSource>();
        internal readonly HashSet<string> SourceClocks = new HashSet<string>();
        internal readonly HashSet<object> SkippedEchoes = new HashSet<object>();
        internal int Rows, SkippedPhase, MissingEcho, MissingClock;
        internal int NetworkHoldRows, UnknownHoldRows;
        internal readonly Hold[] Holds = { new Hold(150), new Hold(300), new Hold(500) };
        internal readonly Signal Participant = new Signal(), Operator = new Signal(), Joint = new Signal();
        internal readonly List<double> ServerMs = new List<double>(), PoseAge = new List<double>();
        readonly Dictionary<object, Echo> replies = new Dictionary<object, Echo>();
        internal readonly List<Echo> FirstReplies = new List<Echo>();
        double[] sorted;
        internal double[] Echoes => sorted ?? (sorted = FirstReplies.Where(x => !x.Conflict).Select(x => x.Rtt).OrderBy(x => x).ToArray());
        internal double? Quantile(double p) => PilotStats.Quantile(Echoes, p);

        static string Sequence(string text)
        {
            long n;
            return Int64.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out n)
                ? n.ToString(CultureInfo.InvariantCulture) : "";
        }

        internal void Observe(double time, Dictionary<string, string> f)
        {
            Rows++;
            var p = Boolean(Get(f, "participant_eye_valid"));
            var o = Boolean(Get(f, "operator_eye_valid")) ?? Boolean(Get(f, "eye_valid"));
            var held = Boolean(Get(f, "network_hold"));
            if (!held.HasValue) UnknownHoldRows++;
            if (held == true)
            {
                NetworkHoldRows++;
                o = false;
            }
            Participant.Add(p);
            Operator.Add(o);
            Joint.Add(p & o);
            var age = Number(Get(f, "pose_age_seconds"));
            if (age < 0)
                age = null;
            if (age.HasValue)
                PoseAge.Add(age.Value);
            var server = Number(Get(f, "round_trip_ms"));
            if (server >= 0)
                ServerMs.Add(server.Value);
            string clock = Get(f, "source_clock_id"), connection = Get(f, "connection_id"), epoch = Get(f, "connection_epoch");
            if (clock == "")
                MissingClock++;
            else
                SourceClocks.Add(clock);
            if (connection != "" || epoch != "")
                clock = clock.Length + "#" + clock + connection.Length + "#" + connection + epoch;
            string source = Sequence(Get(f, "source_sequence"));
            Provenance.Add(new PoseSource
            {
                Sequence = source,
                Sent = Number(Get(f, "source_sent_seconds")),
                Receipt = Number(Get(f,
                "receipt_seconds"))
            });
            Holds[0].Observe(clock, source, time, age, Boolean(Get(f, "held_over_150ms")));
            Holds[1].Observe(clock, source, time, age, Boolean(Get(f, "held_over_300ms")));
            Holds[2].Observe(clock, source, time, age, Boolean(Get(f, "held_over_500ms")));
            // The recorded source times describe the retained head, not a
            // new network reply. Keep provenance but never replay its echo.
            if (held == true) return;
            string seq = Sequence(Get(f, "echo_sequence"));
            if (Get(f, "source_phase") != "Formal")
            {
                SkippedPhase++;
                if (seq != "")
                    SkippedEchoes.Add(new
                    {
                        clock,
                        seq
                    });
                return;
            }
            var seconds = Number(Get(f, "application_round_trip_seconds"));
            if (seq == "" || !seconds.HasValue || seconds < 0)
            {
                MissingEcho++;
                return;
            }
            var sent = Number(Get(f, "echo_sent_seconds"));
            var receipt = Number(Get(f, "receipt_seconds"));
            var key = new
            {
                clock,
                seq
            };
            Echo echo;
            sorted = null;
            if (!replies.TryGetValue(key, out echo))
            {
                echo = new Echo { Clock = clock, Sequence = seq, Time = time, Rtt = seconds.Value, Sent = sent, Receipt = receipt };
                replies.Add(key, echo);
                FirstReplies.Add(echo);
            }
            else
            {
                echo.Repetitions++;
                // Different receipt instants with the same send time are valid
                // repeat acknowledgements, not independent samples or a minimum.
                if (echo.Sent != sent)
                    echo.Conflict = true;
                else if (Math.Abs(echo.Rtt - seconds.Value) > 1e-8)
                {
                    if (!sent.HasValue || receipt == echo.Receipt)
                        echo.Conflict = true;
                    else
                        echo.LaterReplies++;
                }
            }
            if (sent < 0 || receipt < 0 || (sent.HasValue && receipt.HasValue &&
                Math.Abs(receipt.Value - sent.Value - seconds.Value) > 1e-6))
                echo.Conflict = true;
        }
    }
}
#endif
