#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static AvatarStroop.Runtime.PilotStudyAnalysis;

namespace AvatarStroop.Runtime
{
    internal sealed class PilotEyeReview
    {
        internal sealed class Sequence
        {
            internal long? First, Last;
            internal long Unknown, Breaks, GapCount, Repeats, Resets;
            internal void Add(string value)
            {
                long current;
                if (!Int64.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out current))
                {
                    Unknown++;
                    Last = null;
                    return;
                }
                if (!First.HasValue)
                    First = current;
                if (Last.HasValue)
                {
                    if (current == Last)
                        Repeats++;
                    else if (current < Last)
                        Resets++;
                    else if (current - Last > 1)
                    {
                        Breaks++;
                        long gap = current - Last.Value - 1;
                        if (Int64.MaxValue - GapCount >= gap)
                            GapCount += gap;
                        else
                            Unknown++;
                    }
                }
                Last = current;
            }
        }

        internal readonly Sequence Native = new Sequence(), Acquisition = new Sequence();
        internal readonly Dictionary<string, int> Runtime = new Dictionary<string, int>();
        internal readonly PilotLiveQuality.Signal Connected = new PilotLiveQuality.Signal(), NoUser = new PilotLiveQuality.Signal();
        internal int RequiredRuns, Required, Ready;
        internal string Tail = "";
        internal double? DeclaredRecords;
        internal bool? NativeRecordsMatch;
        string lastCalibration;
        internal void Add(Dictionary<string, string> f, string calibration)
        {
            if (calibration == "Required")
            {
                if (lastCalibration != "Required")
                    RequiredRuns++;
                Required++;
            }
            if (calibration == "ReportedReady")
                Ready++;
            lastCalibration = calibration;
            string runtime = Get(f, "runtime");
            if (runtime == "")
                runtime = "Unknown";
            int n;
            Runtime.TryGetValue(runtime, out n);
            Runtime[runtime] = n + 1;
            Connected.Add(Boolean(Get(f, "device_connected")));
            NoUser.Add(Boolean(Get(f, "no_eye_data")));
            Native.Add(Get(f, "native_frame"));
            Acquisition.Add(Get(f, "acquisition_sequence"));
        }
        internal void Close(PilotStudyAnalysis a, PilotEyeSummary q)
        {
            if (q.Kind != "eye_acquisition")
                return;
            var stops = a.EyeEvents.Where(x => Get(x, "record_kind") == "eye_capture_stopped" &&
                Get(x, "capture_id") == q.CaptureId).ToArray();
            Tail = stops.Length == 0 ? "MISSING_CAPTURE_STOP" : stops.Length > 1 ? "AMBIGUOUS_CAPTURE_STOP" : Get(stops[0], "tail_coverage");
            if (Tail == "")
                Tail = "UNKNOWN";
            if (stops.Length == 1)
                DeclaredRecords = Number(Get(stops[0], "native_records"));
            if (DeclaredRecords.HasValue)
                NativeRecordsMatch = DeclaredRecords == q.Rows;
        }
    }

    internal sealed class PilotFallbackReview
    {
        internal sealed class Episode
        {
            internal string Id, Reason, EndReason;
            internal double? Start, End, ReportedDuration;
            internal int Starts, Ends;
            internal string Status;
            internal double? Seconds => Status == "paired" ? End - Start : null;
        }
        internal readonly List<Episode> Episodes = new List<Episode>();
        internal double? Union, Median, Maximum;
        internal int Overlaps, ReasonChanges;
        internal string Status = "unobserved";
        internal int Count(string reason) => Episodes.Count(x => x.Reason == reason && x.Starts == 1);

        internal void Inspect(PilotBlockAudit b, IEnumerable<Dictionary<string, string>> events)
        {
            var byId = new Dictionary<string, Episode>();
            bool? available = null;
            string lastReason = "";
            foreach (var f in events)
            {
                if (Get(f, "phase") != "Formal" || Get(f, "condition") != "Live")
                    continue;
                if (Get(f, "record_kind") == "eye_availability")
                {
                    bool? next = Boolean(Get(f, "available"));
                    string reason = Get(f, "reason");
                    if (available == false && next == false && lastReason != reason)
                        ReasonChanges++;
                    available = next;
                    lastReason = reason;
                }
                if (Get(f, "record_kind") != "live_eye_fallback")
                    continue;
                string id = Get(f, "episode");
                Episode e;
                if (!byId.TryGetValue(id, out e))
                {
                    e = new Episode { Id = id };
                    Episodes.Add(e);
                    byId.Add(id, e);
                }
                var active = Boolean(Get(f, "active"));
                if (active == true)
                {
                    if (e.Starts++ == 0)
                    {
                        e.Start = Number(Get(f, "start_seconds"));
                        e.Reason = Get(f, "reason");
                    }
                }
                else if (active == false)
                {
                    if (e.Ends++ == 0)
                    {
                        e.End = Number(Get(f, "end_seconds"));
                        e.EndReason = Get(f, "reason");
                        e.ReportedDuration = Number(Get(f, "duration_seconds"));
                    }
                }
                else
                    e.Status = "invalid_boundary";
            }
            foreach (var e in Episodes)
            {
                if (e.Status != null)
                    continue;
                e.Status = e.Id == "" ? "missing_id" : e.Starts > 1 || e.Ends > 1 ? "duplicate_boundary" :
                    e.Starts == 0 ? "missing_start" : e.Ends == 0 ? "missing_end" :
                    !e.Start.HasValue || !e.End.HasValue || e.End < e.Start || e.Start < 0 ? "invalid_time" :
                    e.Start < b.Start - 1e-6 || e.End > b.End + 1e-6 ? "outside_block" :
                    e.ReportedDuration.HasValue && Math.Abs(e.ReportedDuration.Value - (e.End.Value - e.Start.Value)) > 1e-6 ?
                    "duration_conflict" : "paired";
            }
            if (Episodes.Count == 0 && b.FallbackEpisodes != 0)
            {
                Status = b.FallbackEpisodes.HasValue ? "missing_boundaries" : "unobserved";
                return;
            }
            if (Episodes.Any(e => e.Status != "paired"))
            {
                Status = "boundary_errors";
                return;
            }
            double right = Double.NegativeInfinity, total = 0;
            foreach (var e in Episodes.OrderBy(x => x.Start))
            {
                if (e.Start < right)
                    Overlaps++;
                total += Math.Max(0, e.End.Value - Math.Max(e.Start.Value, right));
                right = Math.Max(right, e.End.Value);
            }
            Union = total;
            if (Overlaps > 0)
            {
                Status = "overlap_union_only";
                return;
            }
            var durations = Episodes.Select(e => e.Seconds.Value).OrderBy(x => x).ToArray();
            Median = PilotStats.Quantile(durations, .5);
            Maximum = PilotStats.Quantile(durations, 1);
            Status = !b.FallbackEpisodes.HasValue || !b.FallbackSeconds.HasValue ? "paired_no_terminal_totals" :
                b.FallbackEpisodes != Episodes.Count || Math.Abs(b.FallbackSeconds.Value - total) > 1e-6 ?
                "terminal_mismatch" : "matched";
        }
    }
}
#endif
