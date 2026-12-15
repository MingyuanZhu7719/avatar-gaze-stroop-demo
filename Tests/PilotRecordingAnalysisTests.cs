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
        internal static Dictionary<string,string> TrialFields(string id,string task="InkColour",string outcome="Responded",string purpose="within_participant_pilot",bool retest=false)
        {
            return Fields("participant_id","P001","session_id","unit-session","task",task,"phase","Formal","condition","Live","block_index",retest?"4":"0","block_attempt",retest?"2":"1",
                "original_block_index","0","is_retest",retest?"true":"false","purpose",purpose,"learning_stage","formal","trial_id",id,"word","Red","ink","Green","congruent","false",
                "onset_seconds","1","response_seconds",outcome=="Responded"?"1.25":"","rt_seconds",outcome=="Responded"?"0.25":"","correct",outcome=="Responded"?"true":outcome=="TimedOut"?"false":"",
                "outcome",outcome,"response",task=="WordMeaning"?"Red":"Green","expected_answer",task=="WordMeaning"?"Red":"Green","reason",outcome=="Censored"?"fixed_duration_cutoff":"");
        }
        internal static void Trial(PilotSessionRecorder r,Dictionary<string,string> f)
        {
            Check.True(r.RecordObservation(.9,"trial_planned",f));Check.True(r.RecordObservation(1,"trial_presented",f));Check.True(r.RecordObservation(1.25,"trial_ended",f));
        }
        internal static string Temp(){string p=Path.Combine(Path.GetTempPath(),"pilot-recording-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(p);return p;}
        internal static PilotStudyAnalysis Read(string path){using(var input=File.OpenRead(path))return PilotStudyAnalysis.Read(input,CancellationToken.None);}
        internal static List<Dictionary<string,string>> Table(string report,string table)
        {
            var result=new List<Dictionary<string,string>>();
            using(var reader=File.OpenText(Path.Combine(Path.GetDirectoryName(report),table+".csv")))
            {
                var rows=new StudyDataReader.CsvRows(reader,CancellationToken.None);
                var header=rows.Next();string[] row;
                while((row=rows.Next())!=null)
                {
                    Check.Equal(header.Length,row.Length);
                    var fields=new Dictionary<string,string>();
                    for(int i=0;i<header.Length;i++)fields.Add(header[i],row[i]);
                    result.Add(fields);
                }
            }
            return result;
        }
        static string RecordedBlocks(string temp,string session,params string[] conditions)
        {
            using(var r=new PilotSessionRecorder(temp,"P001",session))
            {
                int i=0;
                foreach(string condition in conditions)
                {
                    var f=TrialFields("t"+i);
                    f["session_id"]=session;f["condition"]=condition;
                    f["block_index"]=f["original_block_index"]=(i++).ToString();
                    Trial(r,f);r.RecordObservation(2,"block_completed",f);
                }
                Check.True(r.Complete("Completed"));return r.FilePath;
            }
        }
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
            PilotReviewTests.Register(suite);
            suite.Run("pilot recorder preserves quoted raw values and never overwrites an existing session",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {path=r.FilePath;Check.True(r.RecordObservation(0,"session_created",Fields("note","=unsafe, \"quoted\"\nnewline","purpose","within_participant_pilot")));Check.True(r.Complete("Completed"));}
                    var a=Read(path);Check.Equal("=unsafe, \"quoted\"\nnewline",a.Configuration["note"]);
                    var manifest=a.EventDetails.Single(f=>f["record_kind"]=="manifest");
                    Check.Equal("0.3",manifest["pose_warning_seconds"]);
                    Check.Equal("0.5",manifest["pose_delayed_seconds"]);
                    Check.True(!manifest.ContainsKey("pose_expiry_seconds"));
                    Check.Equal("hold_head_until_update_no_age_stop_v1",manifest["live_network_policy"]);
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
                    Check.Equal("legacy_unknown",Table(report,"contrasts").Single()["live_degraded"]);
                    string ratings=File.ReadAllText(Path.Combine(directory,"ratings.csv"));Check.True(ratings.Contains("NotApplicableNoAvatar")&&ratings.Contains("CannotJudge"));
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot never pairs complementary sessions, even with the same participant and task",()=>{
                string temp=Temp();try{
                    var live=RecordedBlocks(temp,"single-live","Live");var yoked=RecordedBlocks(temp,"single-yoked","Yoked");
                    var complete=RecordedBlocks(temp,"intact","Live","Yoked");
                    string report=StudyAnalysisFiles.Run(new[]{live,yoked,complete},temp,null,CancellationToken.None);
                    var rows=Table(report,"contrasts");Check.Equal(3,rows.Count);
                    Check.True(rows.All(x=>x["participant_task_sessions_in_export"]=="3"));
                    Check.True(rows.Where(x=>x["session_id"]!="intact").All(x=>x["live_minus_yoked_rt_seconds"]==""&&x["flags"]!=""));
                    Check.Equal("0",rows.Single(x=>x["session_id"]=="intact")["live_minus_yoked_rt_seconds"]);
                    var copy=Path.Combine(temp,"copy.csv");File.Copy(live,copy);
                    Check.Throws<InvalidDataException>(()=>StudyAnalysisFiles.Run(new[]{live,copy},temp,null,CancellationToken.None));
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot duplicate originals cannot produce a pair or primary trials",()=>{
                string temp=Temp();try{
                    var path=RecordedBlocks(temp,"ambiguous","Live","Live","Yoked");
                    var report=StudyAnalysisFiles.Run(new[]{path},temp,null,CancellationToken.None);
                    var pair=Table(report,"contrasts").Single();
                    Check.True(pair["flags"].Contains("ambiguous_original")&&pair["live_minus_yoked_rt_seconds"]=="");
                    Check.True(Table(report,"trials").Where(x=>x["condition"]=="Live").All(x=>x["rt_included"]=="false"));
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot degradation preserves descriptive responses but excludes the entire Live block from pairing",()=>{
                string temp=Temp();try{
                    var config=Enumerable.Range(0,4).Select(slot=>new PilotConfiguration("P001",slot,new[]{PilotTask.InkColour},blockSeconds:5,sessionId:"unit-session"))
                        .Single(c=>c.Conditions(PilotTask.InkColour)[0]==PilotCondition.Live);
                    var clock=new ManualClock();var session=new PilotSession(config,clock);
                    session.BeginTutorial();session.RequestExam();session.BeginExam();clock.Advance(5);session.Tick();
                    Action answer=()=>{session.MarkPresented(session.CurrentTrial.Id);clock.Advance(.25);Check.True(session.SubmitPad(session.CurrentTrial.ExpectedPad.Value));};
                    for(int i=0;i<10;i++)answer();session.Continue();
                    Check.True(session.Condition==PilotCondition.Live);session.SetLiveEyeAvailability(true);
                    session.BeginBlock();clock.Advance(5);session.Tick();answer();
                    session.SetLiveEyeAvailability(false,"operator_eye_unavailable");clock.Advance(1.5);session.SetLiveEyeAvailability(true);
                    answer();clock.Advance(3);session.Tick();clock.Advance(6);session.Tick();
                    while(session.Phase==PilotPhase.Questionnaire)session.SubmitRating(3);
                    clock.Advance(30);session.Continue();Check.True(session.Condition==PilotCondition.Yoked);
                    session.BeginBlock();clock.Advance(5);session.Tick();answer();clock.Advance(5);session.Tick();session.Withdraw();
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {
                        path=r.FilePath;foreach(var e in session.Events)Check.True(r.RecordEvent(e));
                        var sample=TrialFields("sample");sample["eye_valid"]="false";Check.True(r.RecordEye(12,sample));
                        sample["phase"]="Rest";Check.True(r.RecordEye(19,sample));
                        Check.True(r.Complete(session.EndReason));
                    }
                    var report=StudyAnalysisFiles.Run(new[]{path},temp,null,CancellationToken.None);
                    var settings=Table(report,"configuration").ToDictionary(x=>x["field"],x=>x["value"]);
                    Check.Equal("seminar-room-3-wall-metaperson-5",settings["presentation_version"]);
                    Check.Equal("seminar-close-pair-v1",settings["tracking_frame"]);
                    Check.Equal("formal_live_only",settings["operator_prompt_policy"]);
                    string html=File.ReadAllText(report);
                    Check.True(html.Contains("seminar-room-3-wall-metaperson-5")&&html.Contains("seminar-close-pair-v1")&&html.Contains("Current stimulus during formal Live trials only"));
                    var pair=Table(report,"contrasts").Single();Check.True(pair["flags"].Contains("live_degraded"));
                    Check.Equal("",pair["live_minus_yoked_rt_seconds"]);Check.Equal("0.25",pair["yoked_rt_median_seconds"]);
                    var audit=Table(report,"block_audit");Check.Equal(4,audit.Count);Check.Equal(2,audit.Count(x=>x["status"]=="not_reached"));
                    var live=audit.Single(x=>x["condition"]=="Live");Check.Equal("true",live["live_degraded"]);
                    Check.Equal("1.5",live["live_degraded_seconds"]);Check.Equal("1",live["live_fallback_episodes"]);
                    Check.Equal("operator_eye_unavailable",live["live_formal_loss_reasons"]);
                    Check.Equal("1",live["invalid_eye_rows"]);Check.Equal("1",live["participant_formal_eye_rows"]);
                    Check.Equal("contingency-stimuli-v2",live["stimulus_version"]);
                    var responses=Table(report,"trials").Where(x=>x["condition"]=="Live"&&x["outcome"]=="Responded").ToArray();
                    Check.Equal(2,responses.Length);Check.True(responses.All(x=>x["rt_included"]=="false"&&x["block_exclusions"]=="live_degraded"));
                    Check.True(Table(report,"blocks").Any(x=>x["condition"]=="Live"&&x["primary_original_only"]=="false"&&x["correct_rt_median_seconds"]=="0.25"));
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot countdown interruptions and queued replacements are audited without trials",()=>{
                string temp=Temp();try{
                    string path;using(var r=new PilotSessionRecorder(temp,"P001","unit-session"))
                    {
                        path=r.FilePath;
                        var f=TrialFields("");f["phase"]="Countdown";f["reason"]="headset_or_focus_unavailable";
                        r.RecordObservation(1,"formal_countdown",f);r.RecordObservation(2,"block_interrupted",f);
                        r.RecordObservation(2,"replacement_queued",f);Check.True(r.Complete("Withdrawn"));
                    }
                    string report=StudyAnalysisFiles.Run(new[]{path},temp,null,CancellationToken.None);
                    Check.True(File.ReadAllText(report).Contains("The exact cause was not logged."));
                    var rows=Table(report,"block_audit");Check.Equal(2,rows.Count);
                    Check.Equal("false",rows.Single(x=>x["status"]=="interrupted")["formal_started"]);
                    Check.Equal("true",rows.Single(x=>x["status"]=="queued_only")["is_retest"]);
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot all four recorded conditions produce one session pair and a replacement cannot fill an interrupted original",()=>{
                string temp=Temp();try{
                    foreach(bool interrupt in new[]{false,true})
                    {
                        var clock=new ManualClock();var config=new PilotConfiguration("P001",0,new[]{PilotTask.InkColour},blockSeconds:3);
                        var s=new PilotSession(config,clock);s.BeginTutorial();s.RequestExam();s.BeginExam();clock.Advance(5);s.Tick();
                        Action answer=()=>{s.MarkPresented(s.CurrentTrial.Id);clock.Advance(s.Condition==PilotCondition.Live?.5:.25);
                            Check.True(s.SubmitPad(s.CurrentTrial.ExpectedPad.Value));};
                        for(int i=0;i<10;i++)answer();s.Continue();
                        for(int i=0;i<5&&s.Phase!=PilotPhase.Ended;i++)
                        {
                            s.SetLiveEyeAvailability(true);clock.Advance(3);s.BeginBlock();clock.Advance(5);s.Tick();answer();
                            if(interrupt&&s.Condition==PilotCondition.Live&&!s.IsRetest)s.InterruptBlock("operator_pose_expired_500ms");
                            else
                            {
                                clock.Advance(3);s.Tick();clock.Advance(6);s.Tick();
                                while(s.Phase==PilotPhase.Questionnaire)s.SubmitRating(3);
                            }
                            if(s.Phase==PilotPhase.Rest){clock.Advance(30);s.Continue();}
                        }
                        Check.Equal("Completed",s.EndReason);
                        string path;using(var r=new PilotSessionRecorder(temp,config.ParticipantId,config.SessionId))
                        {
                            path=r.FilePath;foreach(var e in s.Events)Check.True(r.RecordEvent(e));Check.True(r.Complete(s.EndReason));
                        }
                        var report=StudyAnalysisFiles.Run(new[]{path},temp,null,CancellationToken.None);
                        var audit=Table(report,"block_audit");
                        Check.Equal(4,audit.Count(x=>x["scheduled_original"]=="true"));
                        Check.Equal(4,audit.Count(x=>x["status"]=="completed"));
                        Check.Equal(interrupt?3:4,audit.Count(x=>x["primary_original_only"]=="true"));
                        if(interrupt)Check.Equal("true",audit.Single(x=>x["is_retest"]=="true")["replacement_queued"]);
                        var pair=Table(report,"contrasts").Single();
                        Check.Equal(interrupt?"":"0.25",pair["live_minus_yoked_rt_seconds"]);
                        Check.Equal(interrupt,pair["flags"]!="");
                    }
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot Live brief fallback stays eligible and degraded declaration missing under new policy is excluded",()=>{
                string temp=Temp();try{
                    foreach(bool declared in new[]{true,false})
                    {
                        string path;using(var r=new PilotSessionRecorder(Path.Combine(temp,declared.ToString()),"P001","unit-session"))
                        {
                            path=r.FilePath;r.RecordObservation(0,"session_created",Fields("live_eye_policy","head_forward_on_loss_v1"));
                            var f=TrialFields("live");Trial(r,f);f["live_fallback_seconds"]="0.1";if(declared)f["live_degraded"]="false";
                            r.RecordObservation(2,"block_completed",f);Check.True(r.Complete("Completed"));
                        }
                        var trial=Read(path).Trials.Single();Check.Equal(declared,trial.RtIncluded);
                    }
                }finally{Directory.Delete(temp,true);}
            });
            suite.Run("pilot block terminals with mismatched condition or enrollment slot cannot validate trials",()=>{
                string temp=Temp();try{
                    foreach(string field in new[]{"condition","enrollment_slot"})
                    {
                        string path;using(var r=new PilotSessionRecorder(Path.Combine(temp,field),"P001","unit-session"))
                        {
                            path=r.FilePath;r.RecordObservation(0,"session_created",Fields("enrollment_slot","0"));
                            var f=TrialFields("live");Trial(r,f);f[field]=field=="condition"?"Yoked":"1";
                            r.RecordObservation(2,"block_completed",f);Check.True(r.Complete("Completed"));
                        }
                        Check.True(!Read(path).Trials.Single().RtIncluded);
                    }
                }finally{Directory.Delete(temp,true);}
            });
        }
    }
}
#endif
