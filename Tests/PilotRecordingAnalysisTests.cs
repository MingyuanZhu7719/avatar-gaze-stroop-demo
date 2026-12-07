#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AvatarStroop.Core;
using AvatarStroop.Runtime;

namespace AvatarStroop.Tests
{
    public static class PilotRecordingAnalysisTests
    {
        static Dictionary<string,string> Fields(params string[] values)
        {var f=new Dictionary<string,string>();for(int i=0;i<values.Length;i+=2)f[values[i]]=values[i+1];return f;}
        static Dictionary<string,string> TrialFields(string id,string task="InkColour",string outcome="Responded",string purpose="within_participant_pilot",bool retest=false)
        {
            return Fields("participant_id","P001","session_id","unit-session","task",task,"phase","Formal","condition","Live","block_index",retest?"4":"0","block_attempt",retest?"2":"1",
                "original_block_index","0","is_retest",retest?"true":"false","purpose",purpose,"learning_stage","formal","trial_id",id,"word","Red","ink","Green","congruent","false",
                "onset_seconds","1","response_seconds",outcome=="Responded"?"1.25":"","rt_seconds",outcome=="Responded"?"0.25":"","correct",outcome=="Responded"?"true":outcome=="TimedOut"?"false":"",
                "outcome",outcome,"response",task=="WordMeaning"?"Red":"Green","expected_answer",task=="WordMeaning"?"Red":"Green","reason",outcome=="Censored"?"fixed_duration_cutoff":"");
        }
        static void Trial(PilotSessionRecorder r,Dictionary<string,string> f)
        {
            Check.True(r.RecordObservation(.9,"trial_planned",f));Check.True(r.RecordObservation(1,"trial_presented",f));Check.True(r.RecordObservation(1.25,"trial_ended",f));
        }
        static string Temp(){string p=Path.Combine(Path.GetTempPath(),"pilot-recording-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(p);return p;}
        static PilotStudyAnalysis Read(string path){using(var input=File.OpenRead(path))return PilotStudyAnalysis.Read(input,CancellationToken.None);}
        sealed class Client:IViveProEyeClient
        {
            readonly Queue<ViveProEyePoll> values=new Queue<ViveProEyePoll>();
            internal readonly AutoResetEvent Waiting=new AutoResetEvent(false),Permit=new AutoResetEvent(false);
            public string Diagnostic {get{return "pilot synthetic client";}}public bool Start(){return true;}
            public ViveProEyePoll Poll(){Waiting.Set();if(!Permit.WaitOne(3000))return null;lock(values)return values.Dequeue();}
            internal void Send(ViveProEyePoll p){lock(values)values.Enqueue(p);Permit.Set();Check.True(Waiting.WaitOne(3000));}
            internal void Unblock(){lock(values)values.Enqueue(null);Permit.Set();}
            public void Dispose(){}
        }
        public static void Register(TestSuite suite)
        {
            suite.Run("pilot recorder preserves quoted raw values and never overwrites an existing session",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {path=r.FilePath;Check.True(r.RecordObservation(0,"session_created",Fields("note","=unsafe, \"quoted\"\nnewline","purpose","within_participant_pilot")));Check.True(r.Complete("Completed"));}
                    var a=Read(path);Check.Equal("=unsafe, \"quoted\"\nnewline",a.Configuration["note"]);
                    Check.Throws<IOException>(()=>new PilotSessionRecorder(temp,"P001","unit-session"));
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot writer prohibits mismatched identities and suppresses training eye rows",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {path=r.FilePath;Check.Throws<ArgumentException>(()=>r.RecordObservation(1,"test",Fields("participant_id","P002")));
                        Check.True(!r.RecordEye(1,Fields("learning_stage","tutorial")));Check.True(!r.RecordEye(1,Fields("learning_stage","practice_exam")));
                        Check.True(r.RecordEye(2,Fields("learning_stage","formal","eye_valid","False")));Check.True(r.Complete("Completed"));Check.Equal(2L,r.SuppressedTrainingEyeRecords);}
                    var a=Read(path);Check.Equal(1L,a.Eye.Single().Rows);Check.Equal(1L,a.Eye.Single().Invalid);
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot byte budget fails closed without presenting a successful footer",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session",2048))
                    {path=r.FilePath;Check.True(!r.RecordObservation(1,"oversized",Fields("text",new String('a',4000))));Check.True(!r.Complete("Completed"));Check.Equal("Failed",r.Status);}
                    Check.Throws<InvalidDataException>(()=>Read(path));
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot cutoff is censored while original correct response contributes to RT",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {path=r.FilePath;Trial(r,TrialFields("correct"));Trial(r,TrialFields("cutoff",outcome:"Censored"));r.RecordObservation(2,"block_completed",TrialFields(""));Check.True(r.Complete("Completed"));}
                    var a=Read(path);Check.Equal(1,a.Trials.Count(x=>x.AccuracyIncluded));Check.Equal(1,a.Trials.Count(x=>x.RtIncluded));
                    var cutoff=a.Trials.Single(x=>x.Get("trial_id")=="cutoff");Check.True(!cutoff.Correct.HasValue&&!cutoff.AccuracyIncluded&&!cutoff.RtIncluded);
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot replacement and independent source library stay outside primary outcomes",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {path=r.FilePath;var original=TrialFields("original");Trial(r,original);r.RecordObservation(2,"block_interrupted",original);
                        var replacement=TrialFields("replacement",retest:true);Trial(r,replacement);r.RecordObservation(4,"block_completed",replacement);Check.True(r.Complete("Completed"));}
                    var a=Read(path);Check.True(a.Trials.All(x=>!x.AccuracyIncluded&&!x.RtIncluded));Check.True(a.Trials.Single(x=>x.Get("trial_id")=="replacement").CompletedBlock);
                    string donor=Path.Combine(temp,"donor");using(var r=new PilotSessionRecorder(donor,"P001","unit-session"))
                    {path=r.FilePath;var f=TrialFields("donor",purpose:"independent_library");Trial(r,f);r.RecordObservation(2,"block_completed",f);r.Complete("Completed");}
                    Check.True(!Read(path).Trials.Single().AccuracyIncluded);
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot analyzer separates search difficulty and verifies target identity",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {path=r.FilePath;int i=0;foreach(int size in new[]{12,24}){var layout=VisualSearchPlans.MainList(21,0).First(x=>x.VisualSearch.SetSize==size).VisualSearch;
                        var f=TrialFields("search"+(i++),"VisualSearch");f["visual_search_layout"]=layout.Serialize();f["set_size"]=size.ToString();f["target_id"]=layout.TargetId;f["response"]=layout.TargetId;
                        Trial(r,f);}r.RecordObservation(2,"block_completed",TrialFields("","VisualSearch"));r.Complete("Completed");}
                    var a=Read(path);Check.Equal(2,a.Trials.Count(x=>x.RtIncluded));
                    string report=StudyAnalysisFiles.Run(new[]{path},Path.Combine(temp,"analysis"),null,CancellationToken.None);Check.True(File.Exists(report));
                    string blocks=File.ReadAllText(Path.Combine(Path.GetDirectoryName(report),"blocks.csv"));Check.True(blocks.Contains("SetSize12")&&blocks.Contains("SetSize24"));
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot analyzer excludes incorrect response declarations and duplicate terminal events",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {path=r.FilePath;var f=TrialFields("score-conflict");f["response"]="Red";Trial(r,f);
                        var duplicate=TrialFields("duplicate");Trial(r,duplicate);r.RecordObservation(1.3,"trial_ended",duplicate);
                        r.RecordObservation(2,"block_completed",f);r.Complete("Completed");}
                    var a=Read(path);Check.True(a.Trials.All(x=>!x.RtIncluded));Check.True(a.Trials[0].Flags.Contains("score_conflict"));Check.True(a.Trials[1].Flags.Contains("terminal_count"));
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot direction analysis checks the actual mapping rather than trusting declared expected answer",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {path=r.FilePath;var f=TrialFields("wrong-map","OppositeDirection");f["direction"]="Up";f["expected_pad"]="Right";f["response"]="Right";
                        Trial(r,f);r.RecordObservation(2,"block_completed",f);r.Complete("Completed");}
                    var a=Read(path);Check.True(a.Trials.Single().Flags.Contains("mapping_conflict"));Check.True(!a.Trials.Single().AccuracyIncluded);
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot rejects missing footer and mismatch between display and raw fields",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session")){path=r.FilePath;r.Complete("Completed");}
                    string[] lines=File.ReadAllLines(path);File.WriteAllLines(Path.Combine(temp,"truncated.csv"),lines.Take(lines.Length-1));Check.Throws<InvalidDataException>(()=>Read(Path.Combine(temp,"truncated.csv")));
                    lines[1]=lines[1].Replace(",P001,",",P002,");File.WriteAllLines(Path.Combine(temp,"corrupt.csv"),lines);Check.Throws<InvalidDataException>(()=>Read(Path.Combine(temp,"corrupt.csv")));
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot native bridge reuses acquisition dedup and retains invalid eyes separately from render observations",()=>{
                string temp=Temp();var clock=new MonotonicClock("pilot-native-test");var client=new Client();var worker=new ViveProEyeWorker(clock,()=>null,()=>client);
                try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    using(var capture=new PilotEyeCapture(worker,r))
                    {
                        path=r.FilePath;Check.True(worker.Start());Check.True(client.Waiting.WaitOne(3000));Check.True(capture.TryStart(clock.Now));client.Send(null);
                        var ray=new ViveEyeRay(0,false,false,new Vec3(1,2,3),new Vec3(0,0,1));
                        var p=new ViveProEyePoll(null,new ViveEyeFrame(4,32,clock.Now,false,ray,ray,ray),ViveEyeRuntimeState.Working,ViveEyeCalibrationState.Required,true,0,2);
                        client.Send(p);client.Send(p);Check.Equal(1,capture.Drain(clock.Now,Fields("learning_stage","formal","task","InkColour","block_index","0")));
                        Check.Equal(0,capture.Drain(clock.Now,Fields("learning_stage","formal")));capture.Stop();Check.True(r.Complete("Completed"));
                    }
                    var a=Read(path);Check.Equal(1L,a.Eye.Single().Rows);Check.Equal(1L,a.Eye.Single().Invalid);Check.Equal("",a.Eye.Single().Block);
                }finally{worker.TryRequestStop();client.Unblock();worker.Stop(1000);worker.Dispose();Directory.Delete(temp,true);}
            });
            suite.Run("pilot asynchronous close remains pending or closed without a false failure",()=>{
                string temp=Temp();try{
                    using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {r.RequestComplete("Completed");Check.True(r.Status=="Closing"||r.Status=="Closed");Check.True(r.Failure==null);
                        Check.True(!r.RecordObservation(2,"too_late",Fields()));Check.True(r.Complete("Completed"));Check.True(r.WorkerExited&&r.Completed);}
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot eye quality separates answering questionnaire and rest without attributing native drain context",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {
                        path=r.FilePath;double time=10;
                        foreach(string phase in new[]{"Formal","Formal","Questionnaire","Rest"})
                            Check.True(r.RecordEye(time++,Fields("learning_stage","formal","task","InkColour","phase",phase,"condition","Live","block_index","0","block_attempt","1",
                                "eye_valid",phase=="Formal"?"true":phase=="Questionnaire"?"false":"","native_frame","7","native_timestamp","70")));
                        Check.True(r.RecordObservation(10,"eye_acquisition",Fields("learning_stage","formal","capture_id","native-1","drain_task","InkColour","drain_phase","Questionnaire",
                            "drain_condition","Live","drain_block_index","0","combined_present","false")));
                        Check.True(r.RecordObservation(14,"eye_capture_issue",Fields("issue","Native acquisition unavailable: Faulted")));
                        Check.True(r.Complete("Completed"));
                    }
                    var a=Read(path);Check.Equal(4,a.Eye.Count);
                    var formal=a.Eye.Single(x=>x.Phase=="Formal");Check.Equal(2L,formal.Rows);Check.Equal(2L,formal.Valid);Check.Equal(1L,formal.Duplicates);
                    var questionnaire=a.Eye.Single(x=>x.Phase=="Questionnaire");Check.Equal(1L,questionnaire.Rows);Check.Equal(1L,questionnaire.Invalid);
                    var rest=a.Eye.Single(x=>x.Phase=="Rest");Check.Equal(1L,rest.Rows);Check.Equal(1L,rest.Unknown);
                    var native=a.Eye.Single(x=>x.Kind=="eye_acquisition");Check.Equal("NativeTimelineUnaligned",native.Phase);Check.Equal("",native.Task);Check.Equal("",native.Condition);Check.Equal("",native.Block);
                    Check.Equal(1,a.EyeEvents.Count(x=>x["record_kind"]=="eye_capture_issue"));
                    string report=StudyAnalysisFiles.Run(new[]{path},Path.Combine(temp,"reports"),null,CancellationToken.None);
                    string csv=File.ReadAllText(Path.Combine(Path.GetDirectoryName(report),"eye_quality.csv"));
                    Check.True(csv.Contains("task,phase,condition")&&csv.Contains("Formal")&&csv.Contains("Questionnaire")&&csv.Contains("Rest")&&csv.Contains("NativeTimelineUnaligned"));
                    Check.Equal(5,File.ReadAllLines(Path.Combine(Path.GetDirectoryName(report),"eye_quality.csv")).Length);
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot AOI render counts preserve invalidity and no-avatar applicability independently of native samples",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {path=r.FilePath;
                        foreach(string category in new[]{"task","eyes","remaining_face","other","invalid"})
                            r.RecordObservation(1,"gaze_aoi",Fields("task","InkColour","condition","Live","block_index","0","block_attempt","1","phase","Formal","avatar_visible","true","aoi_schema","pilot-exclusive-surface-proxy-v1","aoi_category",category,"aoi_reason",category=="invalid"?"no_matching_completed_render":"valid_surface_proxy"));
                        r.RecordObservation(2,"gaze_aoi",Fields("task","InkColour","condition","NoAvatar","block_index","1","block_attempt","1","phase","Formal","avatar_visible","false","aoi_schema","pilot-exclusive-surface-proxy-v1","aoi_category","eyes","aoi_reason","valid_surface_proxy"));
                        r.RecordEye(1,Fields("learning_stage","formal","eye_valid","True"));r.Complete("Completed");}
                    var a=Read(path);var live=a.Aoi.Single(x=>x.Condition=="Live");Check.Equal(5L,live.Observations);Check.Equal(4L,live.Eligible);Check.Equal(1L,live.TaskHits);Check.Equal(1L,live.EyeHits);Check.Equal(1L,live.FaceHits);Check.Equal(1L,live.Other);Check.Equal(1L,live.Unavailable);
                    var no=a.Aoi.Single(x=>x.Condition=="NoAvatar");Check.Equal(0L,no.Eligible);Check.Equal(1L,no.Unavailable);Check.Equal(1L,a.Eye.Single().Rows);
                    string report=StudyAnalysisFiles.Run(new[]{path},Path.Combine(temp,"reports"),null,CancellationToken.None);
                    Check.True(File.ReadAllText(Path.Combine(Path.GetDirectoryName(report),"aoi_descriptive.csv")).Contains("NOT_APPLICABLE_NO_AVATAR"));
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot Live-Yoked contrast uses completed original correct RT medians and preserves questionnaire NAs",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {path=r.FilePath;var live=TrialFields("live");Trial(r,live);r.RecordObservation(2,"block_completed",live);
                        var yoked=TrialFields("yoked");yoked["condition"]="Yoked";yoked["block_index"]="1";yoked["response_seconds"]="1.5";yoked["rt_seconds"]=".5";
                        Trial(r,yoked);r.RecordObservation(2,"block_completed",yoked);
                        r.RecordObservation(3,"rating",Fields("task","InkColour","condition","NoAvatar","item","contingency","value","","missing_reason","NotApplicableNoAvatar"));
                        r.RecordObservation(4,"rating",Fields("task","InkColour","condition","Yoked","item","contingency","value","","missing_reason","CannotJudge"));r.Complete("Completed");}
                    string report=StudyAnalysisFiles.Run(new[]{path},Path.Combine(temp,"reports"),null,CancellationToken.None);
                    string directory=Path.GetDirectoryName(report);Check.True(File.ReadAllText(Path.Combine(directory,"contrasts.csv")).Contains("-0.25"));
                    string ratings=File.ReadAllText(Path.Combine(directory,"ratings.csv"));Check.True(ratings.Contains("NotApplicableNoAvatar")&&ratings.Contains("CannotJudge"));
                }finally{Directory.Delete(temp,true);}
            });
        }
    }
}
#endif
