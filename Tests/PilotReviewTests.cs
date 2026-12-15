#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using AvatarStroop.Core;
using AvatarStroop.Runtime;

namespace AvatarStroop.Tests
{
    // Only synthetic data. No hardware, network, session archive or user data.
    public static partial class PilotReviewTests
    {
        static Dictionary<string, string> Fields(params string[] pairs)
        {
            var f = new Dictionary<string, string>();
            for (int i = 0; i < pairs.Length; i += 2)
                f[pairs[i]] = pairs[i + 1];
            return f;
        }
        static Dictionary<string, string> Aoi(string id, string area = "task", params string[] pairs)
        {
            var f = Fields("task", "InkColour", "condition", "Live", "phase", "Formal", "block_index", "0", "block_attempt", "1",
                "render_frame", id, "aoi_category", area, "native_frame", "45", "avatar_visible", "true", "participant_eye_valid", "true",
                "avatar_gaze_valid", "true", "avatar_gaze_mode", "live", "avatar_eye_origin", "0/0/0", "world_origin", "0/0/1",
                "avatar_gaze_direction", "0/0/1", "avatar_head_forward", "0/0/1", "aoi_schema", "pilot-exclusive-surface-proxy-v1",
                "aoi_reason", "valid_surface_proxy");
            foreach (var pair in Fields(pairs))
                f[pair.Key] = pair.Value;
            return f;
        }
        static PilotStudyAnalysis Frames(params Dictionary<string, string>[] rows)
        {
            var a = new PilotStudyAnalysis();
            using (var sha = SHA256.Create())
            {
                for (int i = 0; i < rows.Length; i++)
                {
                    var f = rows[i];
                    var time = PilotStudyAnalysis.Number(PilotStudyAnalysis.Get(f, "event_time_seconds")) ?? i * .01;
                    a.Frames.Observe(time, i, f, sha);
                }
            }
            a.Frames.Finish(a, CancellationToken.None);
            return a;
        }
        static PilotGazeAnalysis.Block Timeline(PilotStudyAnalysis a) => a.Gaze.GetBlock("InkColour", "0", "1", "Live");
        static PilotGazeAnalysis.Block WindowBlock(int enter, int hold = 2)
        {
            var b = new PilotGazeAnalysis.Block { Start = 10, End = 14 };
            for (int i = 0; i < 60; i++)
                b.Frames.Add(new PilotGazeAnalysis.Frame { Time = 10 + i * .05, Avatar = true, Toward = i >= enter && i <= enter + hold });
            return b;
        }

        public static void Register(TestSuite suite)
        {
            suite.Run("Clip coordinates differ from visible art and height summaries count a valid frame only once", () =>
            {
                var first=Aoi("1","task","tracking_frame","study","geometry_version","snow",
                    "world_origin","-.5/1.55/0","avatar_eye_origin",".75/1.97/1.9");
                var second=Aoi("2","task","tracking_frame","study","geometry_version","snow",
                    "world_origin","-.5/1.55/0","avatar_eye_origin",".75/1.95/1.9");
                var g=Timeline(Frames(first,first,second)).Render;
                Check.True(g.TrackingFrames.SetEquals(new[]{"study"}));
                Check.Equal(2L,g.HeightPairs);Check.Near(.41,g.MeanHeightDelta.Value);
                Check.Near(50,g.RecordedHz.Value);
                var conflict=Aoi("2","other","tracking_frame","different","geometry_version","snow");
                var bad=Timeline(Frames(first,second,conflict)).Render;
                Check.Equal(1L,bad.HeightPairs);Check.Near(.42,bad.MeanHeightDelta.Value);
                Check.True(!bad.TrackingFrames.SetEquals(new[]{"study"}));
                var legacy=Timeline(Frames(Aoi("1","task","geometry_version","old"))).Render;
                Check.True(legacy.TrackingFrames.SetEquals(new[]{"old"})&&!legacy.RecordedHz.HasValue);
                var missing=Timeline(Frames(Aoi("1","task","tracking_frame","","geometry_version","snow",
                    "avatar_eye_origin","unavailable"))).Render;
                Check.True(missing.TrackingFrames.Count==0&&!missing.MeanHeightDelta.HasValue);
            });
            suite.Run("Pilot capture skips only a committed callback in the same view", () =>
            {
                var g = new PilotRenderGate();
                Check.True(!g.HasObservations && !g.Begin(3, false, "Left"));
                Check.True(g.Begin(3, true, "Right"));
                g.Commit(3, false);
                Check.True(g.Begin(3, true, "Right"));
                g.Commit(3, true);
                Check.True(!g.Begin(3, true, "Mono"));
                Check.True(g.Begin(4, true, "Left"));
                g.Commit(4, true);
                var counts = g.Summary();
                Check.Equal("5", counts["authorized_callbacks"]);
                Check.Equal("2", counts["accepted_rows"]);
                Check.Equal("1", counts["unmatched_render"]);
                Check.Equal("1", counts["enqueue_failed"]);
                Check.Equal("1", counts["duplicate_skipped"]);
                Check.Equal("4", counts["max_callbacks_per_frame"]);
                Check.True(new PilotRenderGate().Begin(3, true, "Left"));
            });
            suite.Run("Pilot render first ordinal resolves arbitrary repeated nonadjacent callbacks", () =>
            {
                var a = Frames(Aoi("4", "task", "event_time_seconds", "0", "render_unity_seconds", "10", "render_stereo_eye", "Left"),
                    Aoi("5", "eyes"), Aoi("4", "task", "render_unity_seconds", "12", "render_stereo_eye", "Right"),
                    Aoi("4"), Aoi("6", "other"), Aoi("6", "other"));
                var r = a.Frames.Groups.Single();
                var b = Timeline(a);
                var q = a.Aoi.Single();
                Check.Equal(6L, r.Raw);
                Check.Equal(3L, r.Known);
                Check.Equal(3L, r.Redundant);
                Check.Equal(2L, r.Repeated);
                Check.Equal(0L, r.Conflicts);
                Check.Equal(0L, r.Regressions);
                Check.Equal(3, b.Frames.Count);
                Check.Equal(3L, q.Eligible);
                Check.Equal(1L, q.EyeHits);
                Check.Near(0, b.Frames[0].Time);
                Check.Near(.04, PilotGazeAnalysis.Measure(b, null).Joint);
            });
            suite.Run("Pilot render geometry trial revision validity and category conflicts all break the same timeline", () =>
            {
                foreach (string[] pair in new[]{new[]{"geometry_head","different"},new[]{"trial_id","t2"},new[]{"avatar_revision","4"},
                    new[]{"task_revision","2"},new[]{"participant_eye_valid","false"},new[]{"aoi_category","eyes"}})
                {
                    var a = Frames(Aoi("1"), Aoi("2", "task", pair), Aoi("3"), Aoi("2"));
                    var r = a.Frames.Groups.Single();
                    var q = a.Aoi.Single();
                    Check.Equal(1L, r.Conflicts);
                    Check.Equal(1L, q.Unavailable);
                    Check.Equal(2L, q.Eligible);
                    var issue = a.Frames.Issues.Single();
                    Check.Equal(1L, issue.First);
                    Check.Equal(3L, issue.Current);
                    Check.Near(0, PilotGazeAnalysis.Measure(Timeline(a), null).Joint);
                }
            });
            suite.Run("Pilot invalid first duplicates never become valid and invalid identities stay separate", () =>
            {
                var a = Frames(Aoi("1", "invalid", "aoi_reason", "invalid_ray"), Aoi("1"), Aoi("-2"), Aoi("2147483648"),
                    Aoi("4a"), Aoi(""), Aoi("5"));
                var g = a.Frames.Groups.Single();
                Check.Equal(3L, g.Invalid);
                Check.Equal(1L, g.Missing);
                Check.Equal(2L, g.Known);
                Check.Equal(1L, g.Conflicts);
                Check.Equal(6, Timeline(a).Frames.Count);
                Check.Equal(1L, g.Aoi.Eligible);
                Check.Equal(5L, g.Aoi.Unavailable);
                Check.Equal(5, a.Frames.Issues.Select(x => x.Reason).Distinct().Count());
                var legacy = Frames(Aoi(""), Aoi(""), Aoi(""));
                Check.True(legacy.Frames.Groups.Single().Legacy);
                Check.Equal(3L, legacy.Aoi.Single().Eligible);
            });
            suite.Run("Pilot render time ties preserve distinct frames and backwards clocks disable integration", () =>
            {
                var ties = Frames(Aoi("1", "task", "event_time_seconds", "0"), Aoi("2", "task", "event_time_seconds", "0"),
                    Aoi("3", "task", "event_time_seconds", "0.1"));
                Check.Equal(1L, ties.Frames.Groups.Single().Ties);
                Check.Equal(3, Timeline(ties).Frames.Count);
                Check.Near(.1, PilotGazeAnalysis.Measure(Timeline(ties), null).Joint);
                foreach (var a in new[] { Frames(Aoi("8"), Aoi("1")), Frames(Aoi("1", "task", "event_time_seconds", "2"), Aoi("2")) })
                {
                    Check.True(Timeline(a).Unordered);
                    Check.Near(0, PilotGazeAnalysis.Measure(Timeline(a), null).Joint);
                }
            });
            suite.Run("Pilot frame grouping separates sessions tasks phases attempts cameras and analysis views", () =>
            {
                foreach (var key in new[] { "task", "phase", "block_index", "block_attempt", "condition" })
                {
                    var a = Frames(Aoi("7"), Aoi("7", "other", key, "other"));
                    Check.Equal(2, a.Frames.Groups.Count);
                    Check.Equal(1, Timeline(a).Frames.Count);
                }
                var center = Aoi("7", "task", "analysis_view", "headset_centre", "render_camera_id", "main");
                var selected = Frames(center, Aoi("7", "other", "analysis_view", "left", "render_camera_id", "side"));
                Check.Equal(1L, selected.Aoi.Single().TaskHits);
                Check.Equal(1, Timeline(selected).Frames.Count);
                var ambiguous = Frames(center, Aoi("7", "eyes", "analysis_view", "headset_centre", "render_camera_id", "side"));
                Check.Equal(0, ambiguous.Aoi.Count);
                Check.Equal(0, Timeline(ambiguous).Frames.Count);
                Check.Equal(1L, Frames(center).Aoi.Single().Eligible);
            });
            suite.Run("Pilot windows include both entry endpoints and require full dwell and complete observation", () =>
            {
                foreach (int enter in new[] { 6, 40 })
                {
                    var w = PilotGazeAnalysis.Window(WindowBlock(enter), 0, 0);
                    Check.Equal("response", w.Status);
                    Check.Near(enter * .05, w.Latency.Value);
                }
                foreach (var b in new[] { WindowBlock(5), WindowBlock(41), WindowBlock(6, 1), WindowBlock(99) })
                    Check.Equal("no_response", PilotGazeAnalysis.Window(b, 0, 0).Status);
                var early = WindowBlock(10);
                early.Frames[38] = new PilotGazeAnalysis.Frame { Time = 11.9 };
                var missing = PilotGazeAnalysis.Window(early, 0, 0);
                Check.Equal("invalid_inside", missing.Reason);
                Check.Equal(1, missing.Invalid);
                Check.True(!missing.Latency.HasValue);
            });
            suite.Run("Pilot windows distinguish invalid start gap censor shifted boundary and already directed", () =>
            {
                var b = WindowBlock(0);
                Check.Equal("already_toward", PilotGazeAnalysis.Window(b, 0, 0).Status);
                Check.Equal("out_of_block", PilotGazeAnalysis.Window(b, 0, 5).Status);
                b.Frames[0] = new PilotGazeAnalysis.Frame { Time = 10 };
                Check.Equal("invalid_start", PilotGazeAnalysis.Window(b, 0, 0).Reason);
                b = WindowBlock(10);
                b.End = 12;
                Check.Equal("censored", PilotGazeAnalysis.Window(b, 0, 0).Status);
                Check.Equal("out_of_block", PilotGazeAnalysis.Window(b, 0, 2).Status);
                b = WindowBlock(10);
                b.Frames.RemoveAt(4);
                Check.Equal("response", PilotGazeAnalysis.Window(b, 0, 0).Status);
                b.Frames.RemoveAt(4);
                Check.Equal("sample_gap", PilotGazeAnalysis.Window(b, 0, 0).Reason);
                Check.True(!PilotStudyAnalysis.Number("Infinity").HasValue && !PilotStudyAnalysis.Number("NaN").HasValue);
            });
            QualityTests(suite);
            FileTests(suite);
        }
    }
}
#endif
