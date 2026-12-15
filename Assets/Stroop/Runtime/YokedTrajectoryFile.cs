using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // A separately versioned, bounded source-clip format. It does not replace
    // native participant VRAW. A completed marker means the writer returned,
    // not that spatial accuracy or power-loss durability has been established.
    public static class YokedTrajectoryFile
    {
        public const long MaximumFileBytes = 128L * 1024 * 1024;
        public const string Columns = "sequence,elapsed_seconds,head_x,head_y,head_z,head_qx,head_qy,head_qz,head_qw,eye_dx,eye_dy,eye_dz,head_reported_valid,eye_reported_valid,source_sequence,source_capture_seconds,receipt_local_seconds";
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        internal static string D(double value) { return value.ToString("R", Invariant); }
        internal static string Header(YokedClipMetadata m)
        {
            return String.Join(",", new[] { "metadata", m.ClipId, m.SourceParticipantId, m.SourceSessionId,
                m.ObserverId, m.TaskId, m.CoordinateFrameId, D(m.DurationSeconds), m.SourceCondition,
                m.TimelineBasis, m.RecordingClockId, m.ObserverClockId });
        }
        internal static string Row(YokedTrajectorySample s)
        {
            return String.Join(",", new[] { s.Sequence.ToString(Invariant), D(s.ElapsedSeconds), D(s.HeadPosition.X),
                D(s.HeadPosition.Y), D(s.HeadPosition.Z), D(s.HeadRotation.X), D(s.HeadRotation.Y), D(s.HeadRotation.Z),
                D(s.HeadRotation.W), D(s.EyeDirection.X), D(s.EyeDirection.Y), D(s.EyeDirection.Z),
                s.HeadReportedValid ? "1" : "0", s.EyeReportedValid ? "1" : "0",
                s.SourceSampleSequence.HasValue ? s.SourceSampleSequence.Value.ToString(Invariant) : "",
                s.SourceCaptureSeconds.HasValue ? D(s.SourceCaptureSeconds.Value) : "",
                s.ReceiptLocalSeconds.HasValue ? D(s.ReceiptLocalSeconds.Value) : "" });
        }
        static double Number(string value) { return Double.Parse(value, NumberStyles.Float, Invariant); }
        static long Integer(string value) { return Int64.Parse(value, NumberStyles.None, Invariant); }
        static bool Flag(string value)
        { if (value == "1") return true; if (value == "0") return false; throw new InvalidDataException("Invalid validity flag"); }

        public static YokedTrajectory Load(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return Read(stream);
        }

        public static YokedTrajectory Read(Stream input)
        {
            return Read(input,CancellationToken.None);
        }

        public static YokedTrajectory Read(Stream input,CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (input == null || !input.CanRead || !input.CanSeek || input.Position != 0 || input.Length > MaximumFileBytes)
                throw new ArgumentException("A bounded seekable clip stream positioned at zero is required", "input");
            string hash;
            using (var sha = SHA256.Create())
            {
                var buffer=new byte[65536]; int read;
                while((read=input.Read(buffer,0,buffer.Length))>0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    sha.TransformBlock(buffer,0,read,buffer,0);
                }
                sha.TransformFinalBlock(new byte[0],0,0);
                hash=BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            }
            input.Position = 0;
            using (var reader = new StreamReader(input, new UTF8Encoding(false, true), true, 65536, true))
            {
                if (ReadLine(reader) != YokedClipMetadata.SchemaVersion) throw new InvalidDataException("Not a supported yoked trajectory");
                var meta = Split(reader, 12);
                if (meta[0] != "metadata" || meta[8] != "LiveWoz") throw new InvalidDataException("A Live WoZ source clip is required");
                YokedClipMetadata metadata;
                try { metadata = new YokedClipMetadata(meta[1], meta[2], meta[3], meta[4], meta[5], meta[6], Number(meta[7]), meta[9], meta[10], meta[11]); }
                catch (ArgumentException e) { throw new InvalidDataException("Invalid clip metadata", e); }
                if (ReadLine(reader) != Columns) throw new InvalidDataException("Unexpected trajectory columns");
                var samples = new List<YokedTrajectorySample>();
                while (true)
                {
                    cancellation.ThrowIfCancellationRequested();
                    string line = ReadLine(reader);
                    if (line == null) throw new InvalidDataException("Clip has no completed writer marker");
                    string[] row = line.Split(',');
                    if (row[0] == "completed")
                    {
                        if (row.Length != 3 || samples.Count == 0 || Integer(row[1]) != samples.Count ||
                            Number(row[2]) != samples[samples.Count - 1].ElapsedSeconds || ReadLine(reader) != null)
                            throw new InvalidDataException("Invalid completion marker or trailing content");
                        return new YokedTrajectory(metadata, samples, hash);
                    }
                    if (row.Length != 17 || samples.Count >= YokedTrajectory.MaximumSamples)
                        throw new InvalidDataException("Invalid row or sample budget exceeded");
                    try
                    {
                        var sample = new YokedTrajectorySample(Integer(row[0]), Number(row[1]),
                            new Vec3(Number(row[2]), Number(row[3]), Number(row[4])),
                            new Rotation(Number(row[5]), Number(row[6]), Number(row[7]), Number(row[8])),
                            new Vec3(Number(row[9]), Number(row[10]), Number(row[11])), Flag(row[12]), Flag(row[13]),
                            row[14].Length == 0 ? (long?)null : Integer(row[14]),
                            row[15].Length == 0 ? (double?)null : Number(row[15]),
                            row[16].Length == 0 ? (double?)null : Number(row[16]));
                        YokedTrajectory.ValidateNext(metadata, samples.Count == 0 ? null : samples[samples.Count - 1], sample);
                        samples.Add(sample);
                    }
                    catch (ArgumentException e) { throw new InvalidDataException("Invalid trajectory ordering or values", e); }
                    catch (FormatException e) { throw new InvalidDataException("Invalid trajectory number", e); }
                    catch (OverflowException e) { throw new InvalidDataException("Trajectory number overflow", e); }
                }
            }
        }
        // The format contains no multiline or quoted text fields. Identifiers
        // are validated at construction; raw numerics use invariant round-trip.
        static string ReadLine(TextReader reader)
        {
            var result = new StringBuilder();
            while (true)
            {
                int next = reader.Read();
                if (next < 0) return result.Length == 0 ? null : result.ToString();
                if (next == '\n') return result.ToString().TrimEnd('\r');
                if (result.Length >= 4096) throw new InvalidDataException("Clip line exceeds its byte/character budget");
                result.Append((char)next);
            }
        }
        static string[] Split(TextReader reader, int count)
        {
            var line = ReadLine(reader);
            if (line == null) throw new InvalidDataException("Missing clip header");
            var cells = line.Split(',');
            if (cells.Length != count) throw new InvalidDataException("Invalid clip header fields");
            return cells;
        }
    }

    // Adapts 3DGaze/HandAndTorsoRecorder's ordered buffered writes. The old
    // implementation retains an unbounded static list and reopens the file for
    // every row. This adapter owns one bounded queue and one background writer.
    public sealed class YokedTrajectoryRecorder : IDisposable
    {
        readonly object gate = new object();
        readonly Queue<YokedTrajectorySample> pending = new Queue<YokedTrajectorySample>();
        readonly YokedClipMetadata metadata;
        readonly int maximumPending;
        readonly Thread worker;
        readonly FileStream file;
        YokedTrajectorySample lastAccepted;
        bool finishRequested, abortRequested, completed, disposed, workerExited;
        int accepted, written;
        string fault;
        public string Path { get; private set; }
        public bool Completed { get { lock (gate) return completed; } }
        public bool WorkerExited { get { lock (gate) return workerExited; } }
        public string Fault { get { lock (gate) return fault; } }
        public int AcceptedCount { get { lock (gate) return accepted; } }
        public int WrittenCount { get { lock (gate) return written; } }

        public YokedTrajectoryRecorder(string path, YokedClipMetadata metadata, int maximumPendingSamples = 4096)
        {
            if (metadata == null) throw new ArgumentNullException("metadata");
            if (maximumPendingSamples < 1 || maximumPendingSamples > YokedTrajectory.MaximumSamples)
                throw new ArgumentOutOfRangeException("maximumPendingSamples");
            this.metadata = metadata; maximumPending = maximumPendingSamples;
            Path = System.IO.Path.GetFullPath(path);
            file = new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
            worker = new Thread(WriteLoop) { IsBackground = true, Name = "Yoked trajectory writer" };
            try { worker.Start(); } catch { file.Dispose(); throw; }
        }
        public bool TryAppend(YokedTrajectorySample sample)
        {
            lock (gate)
            {
                if (disposed || finishRequested || abortRequested || fault != null) return false;
                YokedTrajectory.ValidateNext(metadata, lastAccepted, sample);
                if (accepted >= YokedTrajectory.MaximumSamples || pending.Count >= maximumPending)
                { fault = "Trajectory buffer/sample limit exceeded"; abortRequested = true; Monitor.PulseAll(gate); return false; }
                pending.Enqueue(sample); lastAccepted = sample; accepted++; Monitor.PulseAll(gate); return true;
            }
        }
        // Prefer RequestComplete + polling WorkerExited from the render loop.
        public void RequestComplete()
        {
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException("YokedTrajectoryRecorder");
                finishRequested = true; Monitor.PulseAll(gate);
            }
        }
        // Stop accepting samples and drain accepted rows without a replay marker.
        // Unlike Dispose this never waits for disk I/O on the headset thread.
        public void RequestAbort()
        {
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException("YokedTrajectoryRecorder");
                if (finishRequested) return;
                abortRequested = true;
                Monitor.PulseAll(gate);
            }
        }
        public bool Complete(int timeoutMilliseconds = 5000)
        {
            if (timeoutMilliseconds < 0 || timeoutMilliseconds > 60000) throw new ArgumentOutOfRangeException("timeoutMilliseconds");
            RequestComplete(); worker.Join(timeoutMilliseconds); return Completed;
        }
        void WriteLoop()
        {
            try
            {
                using (file)
                using (var writer = new StreamWriter(file, new UTF8Encoding(false), 65536))
                {
                    writer.NewLine = "\n";
                    writer.WriteLine(YokedClipMetadata.SchemaVersion); writer.WriteLine(YokedTrajectoryFile.Header(metadata));
                    writer.WriteLine(YokedTrajectoryFile.Columns);
                    double lastTime = 0;
                    bool terminal = false;
                    while (true)
                    {
                        YokedTrajectorySample sample = null;
                        lock (gate)
                        {
                            while (pending.Count == 0 && !finishRequested && !abortRequested) Monitor.Wait(gate);
                            if (pending.Count != 0) sample = pending.Dequeue();
                            else { terminal = finishRequested && !abortRequested && fault == null && written > 0; break; }
                        }
                        writer.WriteLine(YokedTrajectoryFile.Row(sample)); lastTime = sample.ElapsedSeconds;
                        lock (gate) written++;
                        if (file.Position > YokedTrajectoryFile.MaximumFileBytes - 65536)
                            throw new IOException("Trajectory file budget exceeded");
                    }
                    if (terminal)
                        writer.WriteLine("completed," + written.ToString(CultureInfo.InvariantCulture) + "," + YokedTrajectoryFile.D(lastTime));
                    writer.Flush();
                    // Set completed after the stream close below, not on Flush.
                    lock (gate) finishRequested = terminal;
                }
                lock (gate) completed = finishRequested && !abortRequested && fault == null;
            }
            catch (Exception e)
            {
                lock (gate) { fault = e.GetType().Name + ": " + e.Message; completed = false; }
            }
            finally { lock (gate) { workerExited = true; Monitor.PulseAll(gate); } }
        }
        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                if (!finishRequested) abortRequested = true;
                Monitor.PulseAll(gate);
            }
            // Bounded shutdown; a still-running writer remains unconfirmed.
            worker.Join(2000);
        }
    }
}
