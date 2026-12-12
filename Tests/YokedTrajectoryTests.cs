using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using AvatarStroop.Core;
using AvatarStroop.Runtime;

namespace AvatarStroop.Tests
{
    public static class YokedTrajectoryTests
    {
        static YokedClipMetadata Metadata(double duration = 1)
        { return new YokedClipMetadata("clip-01", "DONOR001", "source-session", "O01", "InkColor", "classroom-v1", duration, recordingClockId:"participant-clock", observerClockId:"observer-clock"); }
        static YokedTrajectorySample Sample(long sequence, double elapsed, bool eye = true, bool head = true, Vec3? position = null, Vec3? direction = null)
        { return new YokedTrajectorySample(sequence, elapsed, position ?? new Vec3(0, 1, 0), Rotation.Identity,
            direction ?? new Vec3(0, 0, 1), head, eye, sequence + 100, elapsed + 11, elapsed + 25); }
        static YokedTrajectory Clip(params YokedTrajectorySample[] samples) { return new YokedTrajectory(Metadata(), samples); }
        static string Temp() { return System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stroop-yoked-" + Guid.NewGuid().ToString("N") + ".csv"); }
        static YokedTrajectory ReadText(string text)
        { using (var input = new MemoryStream(Encoding.UTF8.GetBytes(text))) return YokedTrajectoryFile.Read(input); }
        public static void Register(TestSuite suite)
        {
            suite.Run("Yoked metadata rejects own participant wrong task geometry and short duration", () => {
                var m = Metadata(); m.ValidateRecipient("P002", "InkColor", "classroom-v1", 1);
                Check.Throws<InvalidOperationException>(() => m.ValidateRecipient("donor001", "InkColor", "classroom-v1", 1));
                Check.Throws<InvalidOperationException>(() => m.ValidateRecipient("P002", "WordMeaning", "classroom-v1", 1));
                Check.Throws<InvalidOperationException>(() => m.ValidateRecipient("P002", "InkColor", "other-frame", 1));
                Check.Throws<InvalidOperationException>(() => m.ValidateRecipient("P002", "InkColor", "classroom-v1", 1.001));
                Check.Throws<ArgumentException>(() => new YokedClipMetadata("=formula", "D", "S", "O", "T", "F", 1));
                Check.Throws<ArgumentOutOfRangeException>(() => Metadata(Double.NaN));
            });
            suite.Run("Yoked clip enforces increasing source order and bounded duration", () => {
                Check.Throws<ArgumentException>(() => Clip(Sample(1, .2), Sample(1, .3)));
                Check.Throws<ArgumentException>(() => Clip(Sample(1, .2), Sample(2, .2)));
                Check.Throws<ArgumentException>(() => Clip(Sample(1, .2), Sample(2, .1)));
                Check.Throws<ArgumentException>(() => Clip(Sample(1, 1.1)));
                Check.Throws<ArgumentException>(() => Clip());
                var source = new List<YokedTrajectorySample> { Sample(1, 0) }; var clip = new YokedTrajectory(Metadata(), source);
                source.Clear(); Check.Equal(1, clip.Samples.Count);
            });
            suite.Run("Yoked fixed speed uses elapsed clock not render count and never loops", () => {
                var clip = Clip(Sample(1, 0), Sample(2, .2, position:new Vec3(2, 1, 0)), Sample(3, .4), Sample(4, .6), Sample(5, .8));
                var a = new YokedTrajectoryPlayer(clip); var b = new YokedTrajectoryPlayer(clip);
                a.Start(10); b.Start(20);
                for (int i = 0; i < 10; i++) a.Advance(10 + i * .01);
                var af = a.Advance(10.1); var bf = b.Advance(20.1);
                Check.Near(af.HeadPosition.X, bf.HeadPosition.X); Check.Near(1, af.HeadPosition.X);
                Check.Equal(af.SourceSequence, a.Advance(10.1).SourceSequence);
                Check.True(af.Interpolated); Check.Equal(1L, af.SourceSequence); Check.Equal(2L, af.NextSourceSequence);
                Check.Equal(YokedReplayStatus.Ended, a.Advance(11).Status);
                Check.Equal(YokedReplayStatus.Ended, a.Advance(12).Status);
                Check.Throws<InvalidOperationException>(() => a.Start(12));
                Check.Throws<InvalidOperationException>(() => a.Advance(11.9));
            });
            suite.Run("Yoked gap clears at cap without interpolation across outage", () => {
                var p = new YokedTrajectoryPlayer(Clip(Sample(1, 0), Sample(2, .8)));
                p.Start(0); Check.True(!p.Advance(.2).Interpolated); Check.Equal(YokedReplayStatus.Available, p.Advance(.3).Status);
                var gap = p.Advance(.301); Check.Equal(YokedReplayStatus.Gap, gap.Status); Check.True(!gap.HeadValid && !gap.EyeValid);
                Check.Equal(YokedReplayStatus.Available, p.Advance(.8).Status);
            });
            suite.Run("Yoked invalid eyes retain valid head and do not become valid by interpolation", () => {
                var p = new YokedTrajectoryPlayer(Clip(Sample(1, 0, eye:false), Sample(2, .2)));
                p.Start(0); var value = p.Advance(.1);
                Check.Equal(YokedReplayStatus.HeadOnly, value.Status); Check.True(value.HeadValid && !value.EyeValid);
                Check.Equal(YokedReplayStatus.Available, p.Advance(.2).Status);
                var invalid = new YokedTrajectorySample(1, 0, new Vec3(Double.NaN, 0, 0), Rotation.Identity, new Vec3(0,0,0), true, true);
                Check.True(!invalid.HeadValid && !invalid.EyeValid);
                var q = new YokedTrajectoryPlayer(Clip(invalid)); q.Start(0);
                Check.Equal(YokedReplayStatus.Invalid, q.Advance(0).Status);
            });
            suite.Run("Yoked no sample before first timestamp and explicit start required", () => {
                var p = new YokedTrajectoryPlayer(Clip(Sample(1, .1)));
                Check.Throws<InvalidOperationException>(() => p.Advance(0)); p.Start(0);
                Check.Equal(YokedReplayStatus.BeforeFirstSample, p.Advance(.09).Status);
                Check.Equal(YokedReplayStatus.Available, p.Advance(.1).Status);
                Check.Throws<ArgumentOutOfRangeException>(() => p.Advance(Double.PositiveInfinity));
            });
            suite.Run("Yoked coverage checks both clip ends and interior gaps", () => {
                Clip(Sample(1, 0), Sample(2, .25), Sample(3, .5), Sample(4, .75)).ValidateCoverage(.3);
                Check.Throws<InvalidOperationException>(() => Clip(Sample(1, .4), Sample(2, .7), Sample(3, .9)).ValidateCoverage(.3));
                Check.Throws<InvalidOperationException>(() => Clip(Sample(1, 0), Sample(2, .25)).ValidateCoverage(.3));
                Check.Throws<InvalidOperationException>(() => Clip(Sample(1, 0), Sample(2, .9)).ValidateCoverage(.3));
            });
            suite.Run("Yoked pilot source rejects every invalid head without changing generic playback", () => {
                var clip=Clip(Sample(1,0),Sample(2,.25,head:false),Sample(3,.26),Sample(4,.5),Sample(5,.75));
                clip.ValidateCoverage(.3);
                Check.Throws<InvalidOperationException>(()=>clip.ValidatePilotSource());
                var invalidGeometry=Clip(Sample(1,0),Sample(2,.25,position:new Vec3(Double.NaN,1,0)),Sample(3,.5),Sample(4,.75));
                Check.Throws<InvalidOperationException>(()=>invalidGeometry.ValidatePilotSource());
                var allEyesInvalid=Clip(Sample(1,0,eye:false),Sample(2,.25,eye:false),Sample(3,.5,eye:false),Sample(4,.75,eye:false));
                Check.Throws<InvalidOperationException>(()=>allEyesInvalid.ValidatePilotSource());
                var player=new YokedTrajectoryPlayer(allEyesInvalid);player.Start(0);
                Check.Equal(YokedReplayStatus.HeadOnly,player.Advance(.5).Status);
            });
            suite.Run("Yoked pilot source measures continuous invalid eye time including exact boundary and final tail", () => {
                var rows=new List<YokedTrajectorySample>();
                for(int i=0;i<=8;i++)rows.Add(Sample(i+1,i*.125,eye:i==8));
                var boundary=new YokedTrajectory(Metadata(1.1),rows);
                Check.Throws<InvalidOperationException>(()=>boundary.ValidatePilotSource());
                // Validity at 0.999 breaks the invalid run just before its limit.
                rows[8]=Sample(9,.999);new YokedTrajectory(Metadata(1.1),rows).ValidatePilotSource();
                var tail=new List<YokedTrajectorySample>{Sample(1,0)};
                for(int i=1;i<=4;i++)tail.Add(Sample(i+1,i*.25,eye:false));
                Check.Throws<InvalidOperationException>(()=>new YokedTrajectory(Metadata(1.25),tail).ValidatePilotSource());
                // An invalid direction with its reported flag true still counts.
                var geometry=new List<YokedTrajectorySample>();
                for(int i=0;i<4;i++)geometry.Add(Sample(i+1,i*.25,direction:new Vec3(0,0,0)));
                Check.Throws<InvalidOperationException>(()=>new YokedTrajectory(Metadata(),geometry).ValidatePilotSource());
            });
            suite.Run("Yoked pilot source preserves separate short blinks and enforces coverage and policy bounds", () => {
                Clip(Sample(1,.1),Sample(2,.25,eye:false),Sample(3,.5),Sample(4,.75,eye:false)).ValidatePilotSource();
                Check.Throws<InvalidOperationException>(()=>Clip(Sample(1,.31),Sample(2,.6),Sample(3,.8)).ValidatePilotSource());
                Check.Throws<InvalidOperationException>(()=>Clip(Sample(1,0),Sample(2,.5),Sample(3,.75)).ValidatePilotSource());
                Check.Throws<InvalidOperationException>(()=>Clip(Sample(1,0),Sample(2,.25)).ValidatePilotSource());
                var clip=Clip(Sample(1,0),Sample(2,.25),Sample(3,.5),Sample(4,.75));
                Check.Throws<ArgumentOutOfRangeException>(()=>clip.ValidatePilotSource(maximumInvalidSeconds:0));
                Check.Throws<ArgumentOutOfRangeException>(()=>clip.ValidatePilotSource(maximumInvalidSeconds:Double.NaN));
                Check.Throws<ArgumentOutOfRangeException>(()=>clip.ValidatePilotSource(maximumGapSeconds:0));
            });
            suite.Run("Yoked recorder roundtrip preserves independent clocks flags and invariant numeric values", () => {
                string path = Temp(); var culture = CultureInfo.CurrentCulture;
                try
                {
                    CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
                    using (var writer = new YokedTrajectoryRecorder(path, Metadata()))
                    {
                        Check.True(writer.TryAppend(Sample(1, .125, eye:false, position:new Vec3(.1, 1.2, -.3))));
                        Check.True(writer.TryAppend(Sample(2, .875)));
                        Check.True(writer.Complete()); Check.True(writer.Completed); Check.Equal(2, writer.WrittenCount);
                        Check.True(!writer.TryAppend(Sample(3, .9)));
                    }
                    var read = YokedTrajectoryFile.Load(path); Check.Equal(2, read.Samples.Count); Check.Equal(64, read.SourceSha256.Length);
                    Check.Equal("participant-presented-monotonic", read.Metadata.TimelineBasis);
                    Check.Equal("participant-clock", read.Metadata.RecordingClockId); Check.Equal("observer-clock", read.Metadata.ObserverClockId);
                    Check.Near(.125, read.Samples[0].ElapsedSeconds); Check.Near(.1, read.Samples[0].HeadPosition.X);
                    Check.True(read.Samples[0].HeadValid && !read.Samples[0].EyeReportedValid);
                    Check.Equal((long?)101, read.Samples[0].SourceSampleSequence); Check.Near(11.125, read.Samples[0].SourceCaptureSeconds.Value);
                    Check.Near(25.125, read.Samples[0].ReceiptLocalSeconds.Value);
                    Check.Throws<IOException>(() => new YokedTrajectoryRecorder(path, Metadata()));
                }
                finally { CultureInfo.CurrentCulture = culture; if (File.Exists(path)) File.Delete(path); }
            });
            suite.Run("Yoked interrupted near the deadline drains rows but never becomes a usable clip", () => {
                foreach (bool interrupted in new[] { true, false })
                {
                    string path = Temp();
                    try
                    {
                        using (var writer = new YokedTrajectoryRecorder(path, Metadata()))
                        {
                            // All numeric coverage checks pass, even for a late interruption.
                            for (int i = 0; i < 4; i++) Check.True(writer.TryAppend(Sample(i, i * .25)));
                            if (interrupted) writer.RequestAbort();
                            else writer.RequestComplete();
                            Check.True(!writer.TryAppend(Sample(4, .9)));
                            Check.True(System.Threading.SpinWait.SpinUntil(() => writer.WorkerExited, 5000));
                            Check.Equal(4, writer.WrittenCount);
                            Check.Equal(!interrupted, writer.Completed);
                        }
                        if (interrupted) Check.Throws<InvalidDataException>(() => YokedTrajectoryFile.Load(path));
                        else YokedTrajectoryFile.Load(path).ValidatePilotSource();
                    }
                    finally { if (File.Exists(path)) File.Delete(path); }
                }
            });
            suite.Run("Yoked disposed or empty recordings cannot be replayed", () => {
                string aborted = Temp(), empty = Temp();
                try
                {
                    using (var writer = new YokedTrajectoryRecorder(aborted, Metadata())) Check.True(writer.TryAppend(Sample(1, 0)));
                    Check.Throws<InvalidDataException>(() => YokedTrajectoryFile.Load(aborted));
                    using (var writer = new YokedTrajectoryRecorder(empty, Metadata())) Check.True(!writer.Complete());
                    Check.Throws<InvalidDataException>(() => YokedTrajectoryFile.Load(empty));
                }
                finally { if (File.Exists(aborted)) File.Delete(aborted); if (File.Exists(empty)) File.Delete(empty); }
            });
            suite.Run("Yoked reader rejects truncated altered completion and trailing data", () => {
                string path = Temp();
                try
                {
                    using (var writer = new YokedTrajectoryRecorder(path, Metadata()))
                    { writer.TryAppend(Sample(1, 0)); Check.True(writer.Complete()); }
                    string text = File.ReadAllText(path), prefix = text.Substring(0, text.IndexOf("completed,", StringComparison.Ordinal));
                    Check.Throws<InvalidDataException>(() => ReadText(prefix));
                    Check.Throws<InvalidDataException>(() => ReadText(text + "trailing\n"));
                    Check.Throws<InvalidDataException>(() => ReadText(text.Replace("completed,1,0", "completed,2,0")));
                    Check.Throws<InvalidDataException>(() => ReadText(text.Replace(",LiveWoz,", ",Yoked,")));
                    Check.Throws<InvalidDataException>(() => ReadText(text.Replace(YokedTrajectoryFile.Columns, "other-columns")));
                }
                finally { if (File.Exists(path)) File.Delete(path); }
            });
        }
    }
}
