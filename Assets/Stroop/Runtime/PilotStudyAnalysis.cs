#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    public sealed class PilotAnalysisTrial
    {
        public readonly Dictionary<string,string> Fields=new Dictionary<string,string>(StringComparer.Ordinal);
        public int Plans,Presentations,Terminals;
        public readonly List<string> Flags=new List<string>();
        public bool AccuracyIncluded,RtIncluded,CompletedBlock,Original;
        public string Get(string key){string value;return Fields.TryGetValue(key,out value)?value??"":"";}
        public double? ReactionSeconds {get{return PilotStudyAnalysis.Number(Get("rt_seconds"));}}
        public bool? Correct {get{return PilotStudyAnalysis.Boolean(Get("correct"));}}
    }
    public sealed class PilotEyeSummary
    {
        public string Kind,Task,Phase,Condition,Block,Attempt,CaptureId;
        public long Rows,Valid,Invalid,Unknown,NativeChanges,Duplicates,NonIncreasingTimes;
        public double? First,Last,Previous;
        public string PreviousIdentity;
        public readonly Dictionary<string,long> Calibration=new Dictionary<string,long>();
        public double? ObservedHz {get{return Kind=="eye_acquisition"&&Rows>1&&First.HasValue&&Last>First&&NonIncreasingTimes==0?(Rows-1)/(Last.Value-First.Value):(double?)null;}}
    }
    public sealed class PilotAoiSummary
    {
        public string Task,Condition,Block,Attempt,Purpose;
        public long Observations,Eligible,TaskHits,EyeHits,FaceHits,Other,Unavailable;
        public readonly Dictionary<string,long> Reasons=new Dictionary<string,long>();
    }
    public sealed class PilotStudyAnalysis
    {
        public string ParticipantId,SessionId,EndReason;
        public long RecordCount;
        public bool Closed;
        public readonly Dictionary<string,string> Configuration=new Dictionary<string,string>();
        public readonly List<PilotAnalysisTrial> Trials=new List<PilotAnalysisTrial>();
        public readonly List<Dictionary<string,string>> Ratings=new List<Dictionary<string,string>>();
        public readonly List<Dictionary<string,string>> Blocks=new List<Dictionary<string,string>>();
        public readonly List<Dictionary<string,string>> ReplayEvents=new List<Dictionary<string,string>>();
        public readonly List<Dictionary<string,string>> EyeEvents=new List<Dictionary<string,string>>();
        public readonly List<PilotEyeSummary> Eye=new List<PilotEyeSummary>();
        public readonly List<PilotAoiSummary> Aoi=new List<PilotAoiSummary>();
        public readonly List<Dictionary<string,string>> EventDetails=new List<Dictionary<string,string>>();
        public readonly Dictionary<string,long> EventCounts=new Dictionary<string,long>();
        readonly Dictionary<string,PilotAnalysisTrial> byTrial=new Dictionary<string,PilotAnalysisTrial>(StringComparer.Ordinal);
        readonly Dictionary<string,string> blockEnds=new Dictionary<string,string>(StringComparer.Ordinal);
        readonly Dictionary<string,PilotEyeSummary> eyeGroups=new Dictionary<string,PilotEyeSummary>(StringComparer.Ordinal);
        readonly Dictionary<string,PilotAoiSummary> aoiGroups=new Dictionary<string,PilotAoiSummary>(StringComparer.Ordinal);
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        internal static string Get(IDictionary<string,string> fields,string key){string value;return fields.TryGetValue(key,out value)?value??"":"";}
        internal static double? Number(string text){double value;return Double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out value)&&!Double.IsNaN(value)&&!Double.IsInfinity(value)?value:(double?)null;}
        internal static bool? Boolean(string text){bool value;return BooleanTry(text,out value)?value:(bool?)null;}
        static bool BooleanTry(string text,out bool value){return System.Boolean.TryParse(text,out value);}
        internal static string BlockKey(IDictionary<string,string> fields){return Get(fields,"task")+"/"+Get(fields,"block_index")+"/"+Get(fields,"block_attempt");}
        public static PilotStudyAnalysis Read(Stream input,CancellationToken token)
        {
            if(input==null||!input.CanRead||input.CanWrite||!input.CanSeek||input.Position!=0||input.Length>8589934592L)
                throw new ArgumentException("Use a bounded, seekable, read-only pilot recording.");
            var analysis=new PilotStudyAnalysis();
            using(var reader=new StreamReader(input,Utf8,true,65536,true))
            {
                var rows=new StudyDataReader.CsvRows(reader,token);
                var header=rows.Next();if(header==null||String.Join(",",header)!=PilotSessionRecorder.Header)throw new InvalidDataException("Unsupported pilot CSV header.");
                string[] cells;
                while((cells=rows.Next())!=null)
                {
                    token.ThrowIfCancellationRequested();
                    if(analysis.Closed)throw new InvalidDataException("Data appears after the recording footer.");
                    if(cells.Length!=16||cells[0]!=PilotSessionRecorder.Schema)throw new InvalidDataException("Invalid pilot CSV row.");
                    long ordinal;if(!Int64.TryParse(cells[1],NumberStyles.None,CultureInfo.InvariantCulture,out ordinal)||ordinal!=analysis.RecordCount)
                        throw new InvalidDataException("Missing, repeated or unordered pilot record.");
                    if(analysis.RecordCount>=25000000)throw new InvalidDataException("Pilot record budget exceeded.");
                    var fields=Decode(cells[15]);
                    foreach(var pair in new[]{new[]{"participant_id",cells[3]},new[]{"session_id",cells[4]},new[]{"task",cells[6]},new[]{"phase",cells[7]},new[]{"condition",cells[8]},
                        new[]{"block_index",cells[9]},new[]{"block_attempt",cells[10]},new[]{"trial_id",cells[11]},new[]{"outcome",cells[12]},new[]{"correct",cells[13]},new[]{"rt_seconds",cells[14]}})
                    {
                        string expected=Get(fields,pair[0]);
                        if(expected.Length>0&&"=+-@\t\r".IndexOf(expected[0])>=0)expected="'"+expected;
                        if(pair[1]!=expected)throw new InvalidDataException("Pilot readable/raw field mismatch: "+pair[0]);
                    }
                    double? time=Number(cells[5]);if(!time.HasValue||time<0)throw new InvalidDataException("Invalid pilot process-clock time.");
                    string kind=cells[2];fields["record_kind"]=kind;fields["event_time_seconds"]=cells[5];
                    if(ordinal==0)
                    {
                        if(kind!="manifest")throw new InvalidDataException("Pilot manifest must be first.");
                        analysis.ParticipantId=Get(fields,"participant_id");analysis.SessionId=Get(fields,"session_id");
                    }
                    else if(kind=="manifest")throw new InvalidDataException("Duplicate pilot manifest.");
                    if(Get(fields,"participant_id")!=analysis.ParticipantId||Get(fields,"session_id")!=analysis.SessionId)throw new InvalidDataException("Mixed pilot session identities.");
                    if(kind=="recording_closed")
                    {
                        if(Get(fields,"records_before_footer")!=ordinal.ToString(CultureInfo.InvariantCulture))throw new InvalidDataException("Pilot footer count mismatch.");
                        analysis.Closed=true;
                    }
                    analysis.Accept(kind,time.Value,fields);analysis.RecordCount++;
                }
            }
            if(!analysis.Closed)throw new InvalidDataException("Pilot recording has no confirmed close footer; retain its incomplete source for diagnosis.");
            analysis.Finish();return analysis;
        }
        static Dictionary<string,string> Decode(string payload)
        {
            var raw=Utf8.GetString(Convert.FromBase64String(payload));
            if(raw.Length>PilotSessionRecorder.MaximumRecordBytes)throw new InvalidDataException("Pilot payload too large.");
            var fields=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(string line in raw.Split('\n'))
            {
                if(line.Length==0)continue;
                int at=line.IndexOf(':');if(at<0)throw new InvalidDataException("Invalid pilot field encoding.");
                string name=Utf8.GetString(Convert.FromBase64String(line.Substring(0,at))),encoded=line.Substring(at+1);
                string value=encoded=="~"?null:Utf8.GetString(Convert.FromBase64String(encoded));
                if(name.Length==0||name.Length>128||fields.Count>=256||value!=null&&value.Length>32768||fields.ContainsKey(name))throw new InvalidDataException("Invalid pilot field bounds or duplicate.");
                fields.Add(name,value);
            }
            return fields;
        }
        void Accept(string kind,double time,Dictionary<string,string> fields)
        {
            long count;EventCounts.TryGetValue(kind,out count);EventCounts[kind]=count+1;
            if(kind!="eye_acquisition"&&kind!="eye_observation"&&kind!="gaze_aoi"&&kind!="live_pose"&&kind!="replay_observation")
            {if(EventDetails.Count>=1000000)throw new InvalidDataException("Pilot event-details budget exceeded.");EventDetails.Add(fields);}
            if(kind=="session_created")foreach(var pair in fields)Configuration[pair.Key]=pair.Value;
            if(kind=="session_end")EndReason=Get(fields,"reason");
            if(kind=="trial_planned"||kind=="trial_presented"||kind=="trial_ended")
            {
                string id=Get(fields,"trial_id");if(id.Length==0)throw new InvalidDataException("Trial event lacks identity.");
                PilotAnalysisTrial trial;if(!byTrial.TryGetValue(id,out trial)){trial=new PilotAnalysisTrial();byTrial.Add(id,trial);Trials.Add(trial);}
                foreach(var item in fields)trial.Fields[item.Key]=item.Value;
                if(kind=="trial_planned")trial.Plans++;else if(kind=="trial_presented")trial.Presentations++;else trial.Terminals++;
            }
            if(kind=="rating")Ratings.Add(fields);
            if(kind=="block_completed"||kind=="block_interrupted")
            {string key=BlockKey(fields);if(blockEnds.ContainsKey(key))throw new InvalidDataException("Duplicate block terminal.");blockEnds.Add(key,kind);Blocks.Add(fields);}
            if(kind.IndexOf("replay",StringComparison.OrdinalIgnoreCase)>=0||kind.IndexOf("yoked",StringComparison.OrdinalIgnoreCase)>=0||kind.IndexOf("trajectory",StringComparison.OrdinalIgnoreCase)>=0)ReplayEvents.Add(fields);
            if(kind=="eye_status"||kind=="eye_availability"||kind=="eye_capture_stopped"||kind=="eye_capture_issue"||kind=="eye_recording_window")EyeEvents.Add(fields);
            if(kind=="eye_acquisition"||kind=="eye_observation")AcceptEye(kind,time,fields);
            if(kind=="gaze_aoi")AcceptAoi(fields);
        }
        void AcceptAoi(Dictionary<string,string> fields)
        {
            string key=BlockKey(fields)+"/"+Get(fields,"condition");PilotAoiSummary group;
            if(!aoiGroups.TryGetValue(key,out group))
            {group=new PilotAoiSummary{Task=Get(fields,"task"),Condition=Get(fields,"condition"),Block=Get(fields,"block_index"),Attempt=Get(fields,"block_attempt"),Purpose=Get(fields,"purpose")};aoiGroups.Add(key,group);Aoi.Add(group);}
            group.Observations++;string category=Get(fields,"aoi_category"),reason=Get(fields,"aoi_reason");
            long n;group.Reasons.TryGetValue(reason,out n);group.Reasons[reason]=n+1;
            bool applicable=group.Condition!="NoAvatar"&&Boolean(Get(fields,"avatar_visible"))==true;
            if(Get(fields,"phase")!="Formal"||reason!="valid_surface_proxy"||Get(fields,"aoi_schema")!="pilot-exclusive-surface-proxy-v1"||
                ((category=="eyes"||category=="remaining_face"||category=="face_remaining")&&!applicable))
            {group.Unavailable++;return;}
            if(category=="task")group.TaskHits++;
            else if(category=="eyes")group.EyeHits++;
            else if(category=="remaining_face"||category=="face_remaining")group.FaceHits++;
            else if(category=="other")group.Other++;
            else{group.Unavailable++;return;}
            group.Eligible++;
        }
        void AcceptEye(string kind,double time,Dictionary<string,string> fields)
        {
            if(Get(fields,"learning_stage")!="formal")throw new InvalidDataException("Eye record appeared outside the declared formal window.");
            string phase=kind=="eye_acquisition"?"NativeTimelineUnaligned":Get(fields,"phase");
            if(phase.Length==0)phase="Unknown";
            string key=kind=="eye_acquisition"?"native_unaligned/"+Get(fields,"capture_id"):kind+"/"+BlockKey(fields)+"/"+phase;
            PilotEyeSummary group;
            if(!eyeGroups.TryGetValue(key,out group))
            {group=new PilotEyeSummary{Kind=kind,Task=Get(fields,"task"),Phase=phase,Condition=Get(fields,"condition"),Block=Get(fields,"block_index"),Attempt=Get(fields,"block_attempt"),CaptureId=Get(fields,"capture_id")};eyeGroups.Add(key,group);Eye.Add(group);}
            group.Rows++;if(group.Previous.HasValue&&time<=group.Previous)group.NonIncreasingTimes++;
            if(!group.First.HasValue)group.First=time;group.Last=time;group.Previous=time;
            string identity=Get(fields,"native_frame")+"/"+Get(fields,"native_timestamp");
            if(identity!="/"){if(identity==group.PreviousIdentity)group.Duplicates++;else group.NativeChanges++;group.PreviousIdentity=identity;}
            bool? valid=Boolean(Get(fields,"combined_direction_valid"));if(!valid.HasValue)valid=Boolean(Get(fields,"eye_valid"));
            if(kind=="eye_acquisition")
            {
                ulong mask;double? x=Number(Get(fields,"combined_direction_x")),y=Number(Get(fields,"combined_direction_y")),z=Number(Get(fields,"combined_direction_z"));
                bool complete=UInt64.TryParse(Get(fields,"combined_validity_mask"),NumberStyles.None,CultureInfo.InvariantCulture,out mask)&&x.HasValue&&y.HasValue&&z.HasValue;
                if(Boolean(Get(fields,"combined_present"))==false||Boolean(Get(fields,"no_eye_data"))==true)valid=false;
                else if(complete)valid=valid==true&&(mask&2UL)!=0&&(x.Value*x.Value+y.Value*y.Value+z.Value*z.Value)>1e-12;
                else if(valid!=false)valid=null;
            }
            if(valid==true)group.Valid++;else if(valid==false)group.Invalid++;else group.Unknown++;
            string calibration=Get(fields,"calibration");if(calibration.Length==0)calibration="Unknown";
            long n;group.Calibration.TryGetValue(calibration,out n);group.Calibration[calibration]=n+1;
        }
        void Finish()
        {
            foreach(var trial in Trials)
            {
                string terminal;trial.CompletedBlock=blockEnds.TryGetValue(BlockKey(trial.Fields),out terminal)&&terminal=="block_completed";
                trial.Original=Boolean(trial.Get("is_retest"))==false;
                if(trial.Plans!=1)trial.Flags.Add("plan_count");if(trial.Presentations!=1)trial.Flags.Add("presentation_count");if(trial.Terminals!=1)trial.Flags.Add("terminal_count");
                double? onset=Number(trial.Get("onset_seconds")),response=Number(trial.Get("response_seconds")),rt=trial.ReactionSeconds;
                string outcome=trial.Get("outcome"),task=trial.Get("task");bool? derived=null;
                if(outcome=="Responded")
                {
                    if(task=="VisualSearch")
                    {
                        try{var layout=VisualSearchTrial.Parse(trial.Get("visual_search_layout"));
                            if(layout.TargetId!=trial.Get("target_id")||layout.SetSize.ToString(CultureInfo.InvariantCulture)!=trial.Get("set_size")||layout.FindItem(trial.Get("response"))==null)trial.Flags.Add("layout_response_conflict");
                            else derived=trial.Get("response")==layout.TargetId;}
                        catch(ArgumentException){trial.Flags.Add("layout_invalid");}
                    }
                    else
                    {
                        string expected=task=="InkColour"?trial.Get("ink"):task=="WordMeaning"?trial.Get("word"):trial.Get("expected_pad");
                        if(task=="SameDirection"||task=="OppositeDirection")
                        {
                            PilotDirection direction;
                            if(!Enum.TryParse(trial.Get("direction"),out direction)||!Enum.IsDefined(typeof(PilotDirection),direction))trial.Flags.Add("direction_invalid");
                            else
                            {
                                string derivedExpected=((PilotDirection)(((int)direction+(task=="OppositeDirection"?2:0))%4)).ToString();
                                if(expected!=derivedExpected)trial.Flags.Add("mapping_conflict");expected=derivedExpected;
                            }
                        }
                        else if(task=="InkColour"||task=="WordMeaning")
                        {
                            Colour ink,word;
                            if(!Enum.TryParse(trial.Get("ink"),out ink)||!Enum.IsDefined(typeof(Colour),ink)||
                                !Enum.TryParse(trial.Get("word"),out word)||!Enum.IsDefined(typeof(Colour),word))trial.Flags.Add("colour_invalid");
                        }
                        else trial.Flags.Add("task_unknown");
                        if(expected.Length==0)trial.Flags.Add("expected_missing");else derived=expected==trial.Get("response");
                    }
                    if(!derived.HasValue||derived!=trial.Correct)trial.Flags.Add("score_conflict");
                    if(!onset.HasValue||!response.HasValue||!rt.HasValue||rt<0||Math.Abs((response.Value-onset.Value)-rt.Value)>1e-6)trial.Flags.Add("rt_inconsistent");
                }
                else if(outcome=="TimedOut")
                {if(task!="VisualSearch"||trial.Correct!=false)trial.Flags.Add("timeout_invalid");}
                else if(outcome=="Censored"||outcome=="Interrupted"||outcome=="Pending")
                {if(trial.Correct.HasValue)trial.Flags.Add("censored_score_present");}
                else trial.Flags.Add("outcome_unknown");
                // Report originals and replacements separately; never substitute a retest silently.
                bool eligible=trial.Get("learning_stage")=="formal"&&trial.Get("purpose")!="independent_library"&&trial.CompletedBlock&&trial.Original&&trial.Flags.Count==0;
                trial.AccuracyIncluded=eligible&&(outcome=="Responded"||outcome=="TimedOut");
                trial.RtIncluded=trial.AccuracyIncluded&&outcome=="Responded"&&trial.Correct==true&&rt>0;
            }
        }
    }
}
#endif
