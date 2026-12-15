#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AvatarStroop.Core;
using static AvatarStroop.Runtime.PilotStudyAnalysis;

namespace AvatarStroop.Runtime
{
    // Exploratory participant-view proxies. All durations use a single local
    // process clock. No extrapolation past the last row or through missing data.
    internal sealed class PilotGazeAnalysis
    {
        const double ConeDegrees=8, Gap=.1, Dwell=.1, WindowStart=.3, WindowEnd=2, Shift=5;
        const double Degrees=180/Math.PI;
        internal struct Frame
        {
            internal double Time;
            internal bool Participant,Board,Face,Avatar,Toward,Fallback;
            internal Vec3 Eye,Head;
        }

        internal sealed class Block
        {
            internal readonly List<Frame> Frames=new List<Frame>();
            internal readonly List<double> RoundTrips=new List<double>();
            internal string LastEcho,Clip="";
            internal bool Unordered;
            internal int Held,PoseRows,WarningKnown,WarningRows;
            internal double? MedianLinkSeconds()
            {
                if(RoundTrips.Count==0)return null;
                RoundTrips.Sort();int n=RoundTrips.Count;
                return (RoundTrips[n/2]+RoundTrips[(n-1)/2])*.5;
            }
        }
        readonly Dictionary<string,Block> blocks=new Dictionary<string,Block>();
        static bool Vector(string s,out Vec3 v)
        {
            v=new Vec3();
            var parts=s.Split('/');if(parts.Length!=3)return false;
            var x=Number(parts[0]);var y=Number(parts[1]);var z=Number(parts[2]);
            if(!x.HasValue||!y.HasValue||!z.HasValue)return false;
            v=new Vec3(x.Value,y.Value,z.Value);return true;
        }
        static double Angle(Vec3 a,Vec3 b)
        {
            double cosine=Vec3.Dot(a,b)/Math.Sqrt(a.LengthSquared*b.LengthSquared);
            return Math.Acos(Math.Min(1,Math.Max(-1,cosine)))*Degrees;
        }
        internal void Accept(string kind,double time,Dictionary<string,string> f)
        {
            if((kind!="gaze_aoi"&&kind!="live_pose"&&kind!="replay_started")||Get(f,"phase")!="Formal")return;
            string condition=Get(f,"condition"),key=BlockKey(f)+"/"+condition;
            Block b;if(!blocks.TryGetValue(key,out b))blocks.Add(key,b=new Block());
            if(kind=="replay_started"){b.Clip=Get(f,"clip_id");return;}
            if(kind=="live_pose")
            {
                b.PoseRows++;
                if(Boolean(Get(f,"held_over_150ms"))==true)b.Held++;
                bool? warning=Boolean(Get(f,"held_over_300ms"));
                if(warning.HasValue){b.WarningKnown++;if(warning.Value)b.WarningRows++;}
                string seq=Get(f,"echo_sequence");
                double? seconds=Number(Get(f,"application_round_trip_seconds"));
                if(seq!=""&&seq!=b.LastEcho&&seconds>=0&&Get(f,"source_phase")=="Formal")
                {b.RoundTrips.Add(seconds.Value);b.LastEcho=seq;}
                return;
            }
            string area=Get(f,"aoi_category");
            var r=new Frame{Time=time,Board=area=="task",Face=area=="eyes"||area=="remaining_face"||area=="face_remaining"};
            r.Participant=Get(f,"aoi_schema")=="pilot-exclusive-surface-proxy-v1"&&Get(f,"aoi_reason")=="valid_surface_proxy"&&
                Boolean(Get(f,"participant_eye_valid"))!=false&&(r.Board||r.Face||area=="other");
            Vec3 origin,target;
            r.Fallback=Get(f,"avatar_gaze_mode")=="head_forward";
            if(condition!="NoAvatar"&&!r.Fallback&&Boolean(Get(f,"avatar_visible"))==true&&
                Boolean(Get(f,"avatar_gaze_valid"))==true&&Vector(Get(f,"avatar_eye_origin"),out origin)&&
                Vector(Get(f,"world_origin"),out target)&&Vector(Get(f,"avatar_gaze_direction"),out r.Eye)&&
                Vector(Get(f,"avatar_head_forward"),out r.Head)&&r.Eye.IsUnit&&r.Head.IsUnit)
            {
                var axis=new Vec3(target.X-origin.X,target.Y-origin.Y,target.Z-origin.Z);
                r.Avatar=axis.IsFinite&&axis.LengthSquared>.0001&&axis.LengthSquared<1e6;
                r.Toward=r.Avatar&&Angle(r.Eye,axis)<=ConeDegrees;
            }
            if(b.Frames.Count>0)
            {
                double last=b.Frames[b.Frames.Count-1].Time;
                if(time<last)b.Unordered=true;
                if(time==last)return;
            }
            b.Frames.Add(r);
        }

        static bool Continuous(Frame a,Frame b)=>b.Time>a.Time&&b.Time-a.Time<=Gap+1e-9;
        internal sealed class Summary
        {
            internal double Avatar,Toward,Participant,Face,Joint,Mutual,HeadDegrees,EyeDegrees,GapSeconds,Fallback;
            internal int Entries,Looks,Eligible,Replies,ShiftEligible,ShiftReplies;
        }
        internal static Summary Measure(Block b,Action<double,double,string,double?> report)
        {
            var s=new Summary();
            if(b.Unordered)return s;
            var rows=b.Frames;
            double board=double.NegativeInfinity,lastLook=double.NegativeInfinity;
            for(int i=0;i+1<rows.Count;i++)
            {
                Frame a=rows[i],next=rows[i+1];double dt=next.Time-a.Time;
                if(!Continuous(a,next)){s.GapSeconds+=dt;board=double.NegativeInfinity;continue;}
                if(a.Fallback)s.Fallback+=dt;
                if(a.Avatar&&next.Avatar)
                {
                    s.Avatar+=dt;if(a.Toward)s.Toward+=dt;
                    if(!a.Toward&&next.Toward)s.Entries++;
                    s.HeadDegrees+=Angle(a.Head,next.Head);s.EyeDegrees+=Angle(a.Eye,next.Eye);
                    if(a.Participant&&next.Participant)
                    {s.Joint+=dt;if(a.Face&&a.Toward)s.Mutual+=dt;}
                }
                if(a.Participant&&next.Participant){s.Participant+=dt;if(a.Face)s.Face+=dt;}
                if(!a.Participant){board=double.NegativeInfinity;continue;}
                if(a.Board)board=a.Time;
                if(!a.Face||a.Time-board>.5)continue;
                board=double.NegativeInfinity;
                if(a.Time-lastLook<WindowEnd||!FaceHeld(rows,i))continue;
                lastLook=a.Time;s.Looks++;
                foreach(double shift in new[]{0d,Shift})
                {
                    double? latency;
                    string result=Window(rows,i,shift,out latency);
                    report(a.Time,shift,result,latency);
                    if(result!="response"&&result!="no_response")continue;
                    if(shift==0){s.Eligible++;if(latency.HasValue)s.Replies++;}
                    else{s.ShiftEligible++;if(latency.HasValue)s.ShiftReplies++;}
                }
            }
            return s;
        }
        static bool FaceHeld(List<Frame> rows,int start)
        {
            for(int i=start;i<rows.Count;i++)
            {
                if(!rows[i].Participant||!rows[i].Face||i>start&&!Continuous(rows[i-1],rows[i]))return false;
                if(rows[i].Time-rows[start].Time>=Dwell-1e-9)return true;
            }
            return false;
        }
        // Same criteria for the observed and time-shifted windows. No wrapping
        // across block boundaries. Right-censored windows never become zeros.
        static string Window(List<Frame> rows,int start,double shift,out double? latency)
        {
            latency=null;double target=rows[start].Time+shift;
            int first=start;
            while(first<rows.Count&&rows[first].Time<target)first++;
            if(first>=rows.Count||rows[first].Time-target>Gap)return "missing_window";
            if(!rows[first].Avatar)return "invalid_gaze";
            if(rows[first].Toward)return "already_toward";
            double? entered=null,hit=null;
            for(int j=first+1;j<rows.Count;j++)
            {
                Frame r=rows[j];
                if(!Continuous(rows[j-1],r)||!r.Avatar)return "missing_window";
                double elapsed=r.Time-target;
                if(!r.Toward)entered=null;
                else if(!entered.HasValue)entered=elapsed;
                else if(!hit.HasValue&&elapsed-entered.Value>=Dwell-1e-9&&entered.Value>=WindowStart-1e-9&&
                    entered.Value<=WindowEnd+1e-9)hit=entered;
                if(elapsed>=WindowEnd+Dwell-1e-9)
                {latency=hit;return hit.HasValue?"response":"no_response";}
            }
            return "censored";
        }
        static double? Ratio(double n,double d)=>d>0?(double?)(n/d):null;
        internal static void Write(IEnumerable<PilotStudyAnalysis> analyses,string output,CancellationToken token)
        {
            var distribution=new StudyAnalysisFiles.Table("participant_id","session_id","task","condition","block_index",
                "block_attempt","purpose","status","live_degraded","clip_id","proxy_status","frames","gap_seconds",
                "avatar_valid_s","avatar_toward_fraction","avatar_toward_entries","head_deg_per_s","eye_world_deg_per_s",
                "participant_valid_s","participant_face_fraction","joint_valid_s","mutual_proxy_s","avatar_head_fallback_s",
                "initiations","eligible","responses","response_fraction","shift_eligible","shift_responses","shift_fraction",
                "echo_count","application_round_trip_median_seconds","live_pose_rows","held_over_150ms_rows","cone_degrees","held_over_300ms_rows");
            var responses=new StudyAnalysisFiles.Table("participant_id","session_id","task","condition","block_index",
                "block_attempt","purpose","live_degraded","clip_id","initiation_seconds","shift_seconds","window_status","latency_seconds");
            foreach(var a in analyses)foreach(var audit in a.Audit)
            {
                token.ThrowIfCancellationRequested();
                string key=audit.Task+"/"+audit.Index+"/"+audit.Attempt+"/"+audit.Condition;
                Block b;if(!a.Gaze.blocks.TryGetValue(key,out b))b=new Block();
                var s=Measure(b,(time,shift,status,latency)=>responses.Add(a.ParticipantId,a.SessionId,audit.Task,audit.Condition,
                    audit.Index,audit.Attempt,audit.Purpose,audit.LiveDegraded,b.Clip,time,shift,status,latency));
                bool noAvatar=audit.Condition=="NoAvatar";
                string state=noAvatar?"not_applicable":b.Unordered?"nonmonotonic_time":s.Avatar==0?"no_valid_avatar_axis":
                    audit.Condition=="SustainedGaze"?"synthetic":"exploratory_unvalidated";
                distribution.Add(a.ParticipantId,a.SessionId,audit.Task,audit.Condition,audit.Index,audit.Attempt,audit.Purpose,
                    audit.Status,audit.LiveDegraded,b.Clip,state,b.Frames.Count,s.GapSeconds,s.Avatar,Ratio(s.Toward,s.Avatar),
                    s.Avatar>0?(int?)s.Entries:null,Ratio(s.HeadDegrees,s.Avatar),Ratio(s.EyeDegrees,s.Avatar),
                    s.Participant,noAvatar?null:Ratio(s.Face,s.Participant),s.Joint,s.Joint>0?(double?)s.Mutual:null,s.Fallback,
                    s.Looks,s.Eligible,s.Replies,Ratio(s.Replies,s.Eligible),s.ShiftEligible,s.ShiftReplies,Ratio(s.ShiftReplies,s.ShiftEligible),
                    b.RoundTrips.Count,b.MedianLinkSeconds(),b.PoseRows,b.Held,ConeDegrees,
                    b.PoseRows>0&&b.WarningKnown==b.PoseRows?(int?)b.WarningRows:null);
            }
            distribution.Save(output,"gaze_distribution.csv");responses.Save(output,"gaze_responses.csv");
        }
    }
}
#endif
