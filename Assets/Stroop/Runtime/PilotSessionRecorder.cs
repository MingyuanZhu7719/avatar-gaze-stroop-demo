using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // A separate, versioned study format: never relabels this protocol as legacy A/B/C/D.
    // Task and eye records share a process-clock timeline; native frame identity remains separate.
    public sealed class PilotSessionRecorder : IDisposable
    {
        public const string Schema="vive-contingency-pilot-csv-v1";
        public const string Header="pilot_schema,sequence,record_kind,participant_id,session_id,time_seconds,task,phase,condition,block_index,block_attempt,trial_id,outcome,correct,rt_seconds,fields_utf8_b64";
        public const int MaximumRecordBytes=262144;
        readonly object gate=new object();
        readonly BlockingCollection<byte[]> queue=new BlockingCollection<byte[]>(512);
        readonly FileStream output;
        readonly Thread writer;
        readonly long maximumBytes;
        readonly string participant,session;
        long sequence,acceptedBytes;
        bool closing;
        volatile string status="Open",failure;
        public string FilePath {get;private set;}
        public string Status {get{return status;}}
        public string Failure {get{return failure;}}
        public bool WorkerExited {get{return !writer.IsAlive;}}
        public bool Completed {get{return status=="Closed";}}
        public long DroppedRecords {get;private set;}
        public long SuppressedTrainingEyeRecords {get;private set;}
        public long AcceptedRecords {get{lock(gate)return sequence;}}

        public PilotSessionRecorder(string directory,string participantId,string sessionId,long maxBytes=2147483648L)
        {
            ValidateIdentity(participantId,"participantId");ValidateIdentity(sessionId,"sessionId");
            if(maxBytes<1024||maxBytes>8589934592L)throw new ArgumentOutOfRangeException("maxBytes");
            participant=participantId;session=sessionId;maximumBytes=maxBytes;
            Directory.CreateDirectory(directory);
            FilePath=Path.GetFullPath(Path.Combine(directory,"pilot-"+sessionId+".csv"));
            output=new FileStream(FilePath,FileMode.CreateNew,FileAccess.Write,FileShare.Read,65536,FileOptions.SequentialScan);
            byte[] header=Encoding.UTF8.GetBytes(Header+"\n");output.Write(header,0,header.Length);acceptedBytes=header.Length;
            writer=new Thread(WriteLoop){IsBackground=true,Name="Pilot session CSV writer"};writer.Start();
            RecordObservation(0,"manifest",new Dictionary<string,string>{{"schema",Schema},{"participant_id",participant},{"session_id",session},
                {"created_utc",DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture)},{"clock_basis","process_monotonic_seconds"},
                {"pose_warning_seconds",PilotWozLink.WarningPoseAgeSeconds.ToString(CultureInfo.InvariantCulture)},
                {"pose_delayed_seconds",PilotWozLink.DelayedPoseSeconds.ToString(CultureInfo.InvariantCulture)},
                {"live_network_policy","hold_head_until_update_no_age_stop_v1"},
                {"eye_policy","formal_only_no_training"},{"eye_accuracy","NOT_VALIDATED"},{"storage_scope","local_pilot_no_upload"}});
        }
        static void ValidateIdentity(string value,string name)
        {
            if(String.IsNullOrWhiteSpace(value)||value.Length>100)throw new ArgumentException("A short anonymous identity is required.",name);
            foreach(char c in value)if(!Char.IsLetterOrDigit(c)&&c!='-'&&c!='_')throw new ArgumentException("Identity must contain only letters, digits, hyphens or underscores.",name);
        }
        public bool RecordEvent(PilotEvent value)
        {
            if(value==null)throw new ArgumentNullException("value");
            var fields=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var item in value.Fields)fields.Add(item.Key,item.Value);
            fields["event_sequence"]=value.Sequence.ToString(CultureInfo.InvariantCulture);
            return RecordObservation(value.Time,value.Kind,fields);
        }
        public bool RecordEye(double time,IDictionary<string,string> contextAndSample)
        {
            if(contextAndSample==null)throw new ArgumentNullException("contextAndSample");
            string stage;
            if(!contextAndSample.TryGetValue("learning_stage",out stage)||!String.Equals(stage,"formal",StringComparison.OrdinalIgnoreCase))
            {lock(gate)SuppressedTrainingEyeRecords++;return false;}
            return RecordObservation(time,"eye_observation",contextAndSample);
        }
        public bool RecordObservation(double time,string kind,IDictionary<string,string> fields)
        {
            if(Double.IsNaN(time)||Double.IsInfinity(time)||time<0)throw new ArgumentOutOfRangeException("time");
            if(String.IsNullOrWhiteSpace(kind)||fields==null)throw new ArgumentException("Record kind and fields are required.");
            lock(gate)
            {
                if(closing||failure!=null)return false;
                var copy=new Dictionary<string,string>(fields,StringComparer.Ordinal);
                string supplied;
                if(copy.TryGetValue("participant_id",out supplied)&&supplied!=participant||copy.TryGetValue("session_id",out supplied)&&supplied!=session)
                    throw new ArgumentException("Record identity differs from the opened session.");
                copy["participant_id"]=participant;copy["session_id"]=session;
                return Enqueue(time,kind,copy);
            }
        }
        bool Enqueue(double time,string kind,IDictionary<string,string> fields)
        {
            byte[] bytes=Encoding.UTF8.GetBytes(Serialize(sequence,time,kind,fields));
            if(bytes.Length>MaximumRecordBytes||acceptedBytes>maximumBytes-bytes.Length)
            {Fail("Recording byte limit reached; no completion footer was written.");DroppedRecords++;return false;}
            if(!queue.TryAdd(bytes))
            {Fail("Recording queue saturated; the session is incomplete.");DroppedRecords++;return false;}
            acceptedBytes+=bytes.Length;sequence++;return true;
        }
        public void RequestComplete(string endReason)
        {
            lock(gate)
            {
                if(!closing)
                {
                    if(failure==null)Enqueue(0,"recording_closed",new Dictionary<string,string>{{"participant_id",participant},{"session_id",session},
                        {"records_before_footer",sequence.ToString(CultureInfo.InvariantCulture)},{"end_reason",endReason??"Unspecified"},
                        {"suppressed_training_eye_records",SuppressedTrainingEyeRecords.ToString(CultureInfo.InvariantCulture)}});
                    closing=true;if(failure==null)status="Closing";queue.CompleteAdding();
                }
            }
        }
        public bool Complete(string endReason,int waitMilliseconds=5000)
        {
            if(waitMilliseconds<0||waitMilliseconds>60000)throw new ArgumentOutOfRangeException("waitMilliseconds");
            RequestComplete(endReason);
            if(!writer.Join(waitMilliseconds))return false;
            return status=="Closed";
        }
        public void Dispose(){Complete("Disposed");}
        void Fail(string message){failure=message;status="Failed";}
        void WriteLoop()
        {
            try
            {
                foreach(byte[] bytes in queue.GetConsumingEnumerable())output.Write(bytes,0,bytes.Length);
                output.Flush();output.Dispose();
                if(failure==null)status="Closed";
            }
            catch(Exception e){Fail(e.GetType().Name+": "+e.Message);try{output.Dispose();}catch{}}
        }
        static string Get(IDictionary<string,string> fields,string key){string value;return fields.TryGetValue(key,out value)?value??"":"";}
        static string Serialize(long ordinal,double time,string kind,IDictionary<string,string> fields)
        {
            var raw=new StringBuilder();
            if(fields.Count>256)throw new ArgumentException("Too many record fields.");
            var names=new List<string>(fields.Keys);names.Sort(StringComparer.Ordinal);
            foreach(string name in names)
            {
                string value=fields[name];
                if(name.Length==0||name.Length>128||value!=null&&value.Length>32768)throw new ArgumentException("Record field exceeds its bounded schema.");
                raw.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(name))).Append(':');
                raw.Append(value==null?"~":Convert.ToBase64String(Encoding.UTF8.GetBytes(value))).Append('\n');
            }
            var cells=new[]{Schema,ordinal.ToString(CultureInfo.InvariantCulture),kind,Get(fields,"participant_id"),Get(fields,"session_id"),time.ToString("R",CultureInfo.InvariantCulture),
                Get(fields,"task"),Get(fields,"phase"),Get(fields,"condition"),Get(fields,"block_index"),Get(fields,"block_attempt"),Get(fields,"trial_id"),
                Get(fields,"outcome"),Get(fields,"correct"),Get(fields,"rt_seconds"),Convert.ToBase64String(Encoding.UTF8.GetBytes(raw.ToString()))};
            for(int i=0;i<cells.Length;i++)cells[i]=CsvCell(cells[i]);return String.Join(",",cells)+"\n";
        }
        internal static string CsvCell(string value)
        {
            value=value??"";
            if(value.Length>0&&("=+-@\t\r".IndexOf(value[0])>=0))value="'"+value;
            return value.IndexOfAny(new[]{',','"','\r','\n'})>=0?"\""+value.Replace("\"","\"\"")+"\"":value;
        }
    }
}
