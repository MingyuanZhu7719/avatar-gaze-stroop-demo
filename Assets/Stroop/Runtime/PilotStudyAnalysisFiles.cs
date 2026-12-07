#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace AvatarStroop.Runtime
{
    public static class PilotStudyAnalysisFiles
    {
        sealed class Source {internal string Path,Hash;internal PilotStudyAnalysis Analysis;}
        sealed class ContrastBlock {internal string Participant,Task,Condition;internal int RtN;internal double? Median,Accuracy;}
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        public static bool IsPilotFile(string path)
        {
            if(!String.Equals(Path.GetExtension(path),".csv",StringComparison.OrdinalIgnoreCase))return false;
            using(var stream=new FileStream(FP(Path.GetFullPath(path)),FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var reader=new StreamReader(stream,Encoding.UTF8,true,1024))
            {
                var header=new char[PilotSessionRecorder.Header.Length];int n=reader.ReadBlock(header,0,header.Length);
                return n==header.Length&&new String(header)==PilotSessionRecorder.Header;
            }
        }
        public static string Run(IEnumerable<string> paths,string outputParent,Action<string> progress,CancellationToken token)
        {
            var sources=new List<Source>();var identities=new HashSet<string>(StringComparer.Ordinal);
            foreach(string path in paths)
            {
                token.ThrowIfCancellationRequested();if(progress!=null)progress("Reading pilot "+Path.GetFileName(path));
                var source=new Source{Path=Path.GetFullPath(path)};
                using(var stream=new FileStream(FP(source.Path),FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))
                {
                    source.Analysis=PilotStudyAnalysis.Read(stream,token);stream.Position=0;
                    using(var sha=SHA256.Create())
                    {
                        var buffer=new byte[65536];int read;
                        while((read=stream.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();sha.TransformBlock(buffer,0,read,buffer,0);}
                        sha.TransformFinalBlock(new byte[0],0,0);source.Hash=BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
                    }
                }
                if(!identities.Add(source.Analysis.SessionId))throw new InvalidDataException("Select one source per pilot session: "+source.Analysis.SessionId);
                sources.Add(source);
            }
            if(sources.Count==0)throw new ArgumentException("Select a pilot recording.");
            string parent=Path.GetFullPath(outputParent);Directory.CreateDirectory(FP(parent));
            string name="ContingencyPilotAnalysis-"+DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ",Inv)+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
            string stage=Path.Combine(parent,"."+name+".working"),target=Path.Combine(parent,name);Directory.CreateDirectory(FP(stage));
            try
            {
                Write(sources,stage,token);token.ThrowIfCancellationRequested();Directory.Move(FP(stage),FP(target));return Path.Combine(target,"report.html");
            }
            catch
            {
                // Only this method's uniquely created child directory is removed.
                if(Directory.Exists(FP(stage)))Directory.Delete(FP(stage),true);throw;
            }
        }
        static void Write(IList<Source> sources,string output,CancellationToken token)
        {
            var sourceTable=new StudyAnalysisFiles.Table("participant_id","session_id","path","sha256","records","session_end_reason","purpose","schema");
            var configuration=new StudyAnalysisFiles.Table("participant_id","session_id","field","value");
            var trialTable=new StudyAnalysisFiles.Table("participant_id","session_id","task","condition","block_index","original_block_index","block_attempt","is_retest","purpose","learning_stage","trial_id","stimulus","word","ink","congruent","direction","set_size","target_id","response","expected_answer","onset_seconds","response_seconds","rt_seconds","correct","outcome","reason","block_completed","accuracy_included","rt_included","flags","visual_search_layout");
            var blocks=new StudyAnalysisFiles.Table("participant_id","session_id","task","condition","block_index","block_attempt","is_retest","purpose","completion","congruence_or_set_size","planned","responded","timed_out","censored","interrupted","accuracy_n","accuracy","correct_rt_n","correct_rt_median_seconds","correct_rt_mean_seconds","primary_original_only");
            var ratings=new StudyAnalysisFiles.Table("participant_id","session_id","task","condition","block_index","block_attempt","is_retest","purpose","item","value","missing_reason","questionnaire_version","flags");
            var eye=new StudyAnalysisFiles.Table("participant_id","session_id","record_kind","capture_id","task","phase","condition","block_index","block_attempt","rows","native_identity_changes","adjacent_duplicates","valid_direction","invalid_direction","unknown_validity","first_observed_seconds","last_observed_seconds","nonincreasing_times","observed_hz","calibration_counts");
            var replay=new StudyAnalysisFiles.Table("participant_id","session_id","event_time_seconds","record_kind","field","value");
            var eyeEvents=new StudyAnalysisFiles.Table("participant_id","session_id","event_time_seconds","record_kind","field","value");
            var events=new StudyAnalysisFiles.Table("participant_id","session_id","event_kind","count");
            var eventDetails=new StudyAnalysisFiles.Table("participant_id","session_id","event_time_seconds","record_kind","field","value");
            var aoi=new StudyAnalysisFiles.Table("participant_id","session_id","task","condition","block_index","block_attempt","purpose","render_observations","eligible","task_hits","eye_hits","remaining_face_hits","other_hits","unavailable","avatar_aoi_applicability","reason_counts","interpretation");
            var contrasts=new StudyAnalysisFiles.Table("participant_id","task","live_blocks","yoked_blocks","live_correct_rt_n","yoked_correct_rt_n","live_rt_median_seconds","yoked_rt_median_seconds","live_minus_yoked_rt_seconds","live_accuracy","yoked_accuracy","flags");
            var contrastBlocks=new List<ContrastBlock>();
            var html=new StringBuilder("<!doctype html><meta charset='utf-8'><title>Contingency pilot analysis</title><style>body{font:16px/1.6 system-ui;max-width:1100px;margin:40px auto;padding:0 20px;color:#183040}table{border-collapse:collapse;width:100%}td,th{padding:9px;border-bottom:1px solid #ccd8e2;text-align:left}.note{background:#fff3d9;padding:15px}pre{white-space:pre-wrap}</style><h1>Contingency pilot analysis</h1><p class='note'>Descriptive pilot output. Original and replacement blocks remain separate. Fine eye/face accuracy has not been validated. No automatic RT trimming or perceived-evaluation composite.</p>");
            html.Append("<p>");foreach(string name in new[]{"trials","blocks","contrasts","ratings","eye_quality","eye_availability","aoi_descriptive","replay_events","configuration","sources","event_counts","event_details"})html.Append("<a href='").Append(name).Append(".csv'>").Append(name).Append("</a>　");html.Append("</p>");
            foreach(var source in sources)
            {
                token.ThrowIfCancellationRequested();var a=source.Analysis;
                sourceTable.Add(a.ParticipantId,a.SessionId,source.Path,source.Hash,a.RecordCount,a.EndReason,G(a.Configuration,"purpose"),PilotSessionRecorder.Schema);
                foreach(var pair in a.Configuration)configuration.Add(a.ParticipantId,a.SessionId,pair.Key,pair.Value);
                foreach(var trial in a.Trials)
                {
                    var f=trial.Fields;
                    trialTable.Add(a.ParticipantId,a.SessionId,trial.Get("task"),trial.Get("condition"),trial.Get("block_index"),trial.Get("original_block_index"),trial.Get("block_attempt"),trial.Get("is_retest"),trial.Get("purpose"),trial.Get("learning_stage"),trial.Get("trial_id"),trial.Get("stimulus_key"),trial.Get("word"),trial.Get("ink"),trial.Get("congruent"),trial.Get("direction"),trial.Get("set_size"),trial.Get("target_id"),trial.Get("response"),trial.Get("expected_answer"),trial.Get("onset_seconds"),trial.Get("response_seconds"),trial.ReactionSeconds,trial.Correct,trial.Get("outcome"),trial.Get("reason"),trial.CompletedBlock,trial.AccuracyIncluded,trial.RtIncluded,String.Join(";",trial.Flags),G(f,"visual_search_layout"));
                }
                html.Append("<h2>").Append(E(a.ParticipantId)).Append(" · ").Append(E(a.SessionId)).Append("</h2><p>End: ").Append(E(a.EndReason??"No session end event")).Append("; ").Append(a.Trials.Count).Append(" recorded trials; ").Append(a.Blocks.Count(x=>G(x,"record_kind")=="block_completed")).Append(" completed blocks.</p><table><tr><th>Task</th><th>Condition / attempt</th><th>Difficulty</th><th>Accuracy</th><th>Correct RT median</th><th>Inclusion</th></tr>");
                foreach(var group in a.Trials.Where(x=>x.Get("learning_stage")=="formal").GroupBy(x=>PilotStudyAnalysis.BlockKey(x.Fields)+"/"+Difficulty(x)))
                {
                    var all=group.ToList();var first=all[0];
                    var scored=all.Where(x=>x.Flags.Count==0&&(x.Get("outcome")=="Responded"||x.Get("outcome")=="TimedOut")&&x.Correct.HasValue).ToList();
                    var rt=scored.Where(x=>x.Correct==true&&x.Get("outcome")=="Responded"&&x.ReactionSeconds>0).Select(x=>x.ReactionSeconds.Value).OrderBy(x=>x).ToArray();
                    double? accuracy=scored.Count>0?(double)scored.Count(x=>x.Correct==true)/scored.Count:(double?)null,median=Median(rt),mean=rt.Length>0?rt.Average():(double?)null;
                    bool primary=first.Original&&first.CompletedBlock&&first.Get("purpose")!="independent_library";
                    blocks.Add(a.ParticipantId,a.SessionId,first.Get("task"),first.Get("condition"),first.Get("block_index"),first.Get("block_attempt"),first.Get("is_retest"),first.Get("purpose"),first.CompletedBlock?"Completed":"IncompleteOrInterrupted",Difficulty(first),all.Count,all.Count(x=>x.Get("outcome")=="Responded"),all.Count(x=>x.Get("outcome")=="TimedOut"),all.Count(x=>x.Get("outcome")=="Censored"),all.Count(x=>x.Get("outcome")=="Interrupted"),scored.Count,accuracy,rt.Length,median,mean,primary);
                    html.Append("<tr><td>").Append(E(first.Get("task"))).Append("</td><td>").Append(E(first.Get("condition"))).Append(" / ").Append(E(first.Get("block_attempt"))).Append("</td><td>").Append(E(Difficulty(first))).Append("</td><td>").Append(accuracy.HasValue?(accuracy.Value*100).ToString("F1",Inv)+"%":"—").Append("</td><td>").Append(median.HasValue?(median.Value*1000).ToString("F1",Inv)+" ms":"—").Append("</td><td>").Append(primary?"Completed original":"Separate / excluded from primary").Append("</td></tr>");
                }
                html.Append("</table>");
                foreach(var group in a.Trials.Where(x=>x.Get("learning_stage")=="formal"&&x.CompletedBlock&&x.Original&&x.Get("purpose")!="independent_library").GroupBy(x=>PilotStudyAnalysis.BlockKey(x.Fields)))
                {
                    var first=group.First();var scored=group.Where(x=>x.AccuracyIncluded).ToArray();var rt=group.Where(x=>x.RtIncluded).Select(x=>x.ReactionSeconds.Value).OrderBy(x=>x).ToArray();
                    contrastBlocks.Add(new ContrastBlock{Participant=a.ParticipantId,Task=first.Get("task"),Condition=first.Get("condition"),RtN=rt.Length,Median=Median(rt),Accuracy=scored.Length>0?(double)scored.Count(x=>x.Correct==true)/scored.Length:(double?)null});
                }
                foreach(var r in a.Ratings)
                {
                    double? value=PilotStudyAnalysis.Number(G(r,"value"));string missing=G(r,"missing_reason");
                    string flag=value.HasValue?(value<1||value>5||value!=Math.Floor(value.Value)||missing.Length>0?"invalid_rating":""):
                        missing=="CannotJudge"||missing=="NotApplicableNoAvatar"?"":"missing_reason";
                    ratings.Add(a.ParticipantId,a.SessionId,G(r,"task"),G(r,"condition"),G(r,"block_index"),G(r,"block_attempt"),G(r,"is_retest"),G(r,"purpose"),G(r,"item"),value,missing,G(r,"questionnaire_version"),flag);
                }
                foreach(var q in a.Eye)eye.Add(a.ParticipantId,a.SessionId,q.Kind,q.CaptureId,q.Task,q.Phase,q.Condition,q.Block,q.Attempt,q.Rows,q.NativeChanges,q.Duplicates,q.Valid,q.Invalid,q.Unknown,q.First,q.Last,q.NonIncreasingTimes,q.ObservedHz,String.Join(";",q.Calibration.Select(x=>x.Key+":"+x.Value)));
                foreach(var q in a.Aoi)aoi.Add(a.ParticipantId,a.SessionId,q.Task,q.Condition,q.Block,q.Attempt,q.Purpose,q.Observations,q.Eligible,q.TaskHits,q.Condition=="NoAvatar"?(long?)null:q.EyeHits,q.Condition=="NoAvatar"?(long?)null:q.FaceHits,q.Other,q.Unavailable,q.Condition=="NoAvatar"?"NOT_APPLICABLE_NO_AVATAR":"AVAILABLE_CONDITION_UNVALIDATED",String.Join(";",q.Reasons.Select(x=>x.Key+":"+x.Value)),"render_observation_counts_not_fixations_or_dwell");
                foreach(var r in a.ReplayEvents)foreach(var pair in r)replay.Add(a.ParticipantId,a.SessionId,G(r,"event_time_seconds"),G(r,"record_kind"),pair.Key,pair.Value);
                foreach(var r in a.EyeEvents)foreach(var pair in r)eyeEvents.Add(a.ParticipantId,a.SessionId,G(r,"event_time_seconds"),G(r,"record_kind"),pair.Key,pair.Value);
                foreach(var e in a.EventCounts)events.Add(a.ParticipantId,a.SessionId,e.Key,e.Value);
                foreach(var r in a.EventDetails)foreach(var pair in r)eventDetails.Add(a.ParticipantId,a.SessionId,G(r,"event_time_seconds"),G(r,"record_kind"),pair.Key,pair.Value);
            }
            foreach(var group in contrastBlocks.GroupBy(x=>x.Participant+"/"+x.Task))
            {
                var first=group.First();var live=group.Where(x=>x.Condition=="Live").ToArray();var yoked=group.Where(x=>x.Condition=="Yoked").ToArray();
                bool paired=live.Length==1&&yoked.Length==1;var l=live.Length==1?live[0]:null;var y=yoked.Length==1?yoked[0]:null;
                string flags=!paired?"requires_exactly_one_completed_original_per_condition":!l.Median.HasValue||!y.Median.HasValue?"no_eligible_correct_rt":"";
                double? difference=flags.Length==0?l.Median-y.Median:null;
                contrasts.Add(first.Participant,first.Task,live.Length,yoked.Length,l==null?(int?)null:l.RtN,y==null?(int?)null:y.RtN,l==null?null:l.Median,y==null?null:y.Median,difference,l==null?null:l.Accuracy,y==null?null:y.Accuracy,flags);
            }
            var tables=new[]{sourceTable,configuration,trialTable,blocks,ratings,eye,replay,events,eyeEvents,contrasts,aoi,eventDetails};var names=new[]{"sources","configuration","trials","blocks","ratings","eye_quality","replay_events","event_counts","eye_availability","contrasts","aoi_descriptive","event_details"};
            for(int i=0;i<tables.Length;i++){token.ThrowIfCancellationRequested();tables[i].Save(output,names[i]+".csv");}
            string methods="Protocol: new named contingency pilot; do not map conditions to old A/B/C/D. Selected tasks and orders are frozen in configuration.csv. Independent-library donor sessions are descriptive sources only, excluded from primary outcomes.\n"+
                "Tutorial/exam trials never enter formal summaries. Planned streams are balanced in full chunks; fixed-duration completed prefixes need not be exactly 50:50. Separate InkColour, WordMeaning, SameDirection, OppositeDirection and VisualSearch; search summaries split 12 and 24 items.\n"+
                "Accuracy uses unambiguous responded trials and explicit VisualSearch timeouts. Fixed-duration cutoffs and interrupted/pending trials are censored/missing, never incorrect. RT uses positive, internally consistent correct responses; no automatic outlier deletion. RT is software presentation acknowledgement to input poll, not validated photon-to-button latency.\n"+
                "blocks.csv shows all original/replacement/source-library attempts descriptively. primary_original_only marks completed original recipient blocks; trials.csv flags individual inclusion. Replacement attempts never silently replace originals. Final inferential and retest rules remain to be frozen before formal collection.\n"+
                "contrasts.csv reports participant/task Live-minus-Yoked differences between correct-RT block medians, only with exactly one completed original block in each condition. Repeated sessions are not silently pooled. These are descriptive differences across the block's recorded mixture, not inferential tests or evidence of perceived evaluation.\n"+
                "Eye recording windows begin with formal countdown and can include celebrations, questionnaires and rest until task completion. eye_quality.csv separates eye_observation rows by phase within each block, so non-answering intervals are not pooled with Formal trials. Missing phase is Unknown. Native eye_acquisition rows are grouped only by capture_id and labelled NativeTimelineUnaligned, never relabelled using drain-time task/phase. They preserve raw frame/time, validity and capture diagnostics without fabricated historical head pose or AOI; native_timestamp is opaque, not synchronized. Native observed Hz is acquisition rows over the wall-clock span within each capture_id; periods without recorded samples reduce that rate. Render observations and repeated native frames are separate and not sensor frequency. Calibration-reported-ready is not accuracy. Eye data is not captured during tutorial/exam. Immediate capture-stop events explicitly mark unverified native tail coverage.\n"+
                "Six custom ratings remain individual items; CannotJudge and NotApplicableNoAvatar remain distinct. No perceived-evaluation composite or causal inference is calculated. replay_events.csv preserves source/material/playback event details.\n"+
                "aoi_descriptive.csv counts eligible completed-render surface-proxy observations; repeated native frames remain repeated observations. Task, eyes, remaining face and other are exclusive; invalid, nonmatching-render and outside-task samples remain unavailable. No-avatar eyes/face are structurally not applicable. These are not fixation counts, dwell durations or validated spatial accuracy. event_details.csv exposes all non-frame task/status/replay metadata in readable columns; original high-rate eye and geometry payloads remain in the source.\n"+
                "Source SHA-256 identifies analyzed bytes. A close footer establishes parsed orderly closure only, not hardware correctness or power-loss durability. Preserve originals. CSV display cells are escaped against spreadsheet formulas; raw input fields_utf8_b64 preserves exact values.\n";
            File.WriteAllText(FP(Path.Combine(output,"methods.txt")),methods,new UTF8Encoding(true));
            html.Append("<h2>Analysis rules</h2><pre>").Append(E(methods)).Append("</pre>");File.WriteAllText(FP(Path.Combine(output,"report.html")),html.ToString(),new UTF8Encoding(false));
        }
        static string Difficulty(PilotAnalysisTrial trial){return trial.Get("task")=="VisualSearch"?"SetSize"+trial.Get("set_size"):
            trial.Get("task")=="InkColour"||trial.Get("task")=="WordMeaning"?trial.Get("congruent")=="true"?"Congruent":"Incongruent":"NotApplicable";}
        static double? Median(double[] values){return values.Length==0?(double?)null:values.Length%2==1?values[values.Length/2]:(values[values.Length/2-1]+values[values.Length/2])/2;}
        static string G(IDictionary<string,string> fields,string key){return PilotStudyAnalysis.Get(fields,key);}
        static string FP(string path){return StudyAnalysisFiles.FileSystemPath(path);}
        static string E(string s){return (s??"").Replace("&","&amp;").Replace("<","&lt;").Replace(">","&gt;").Replace("\"","&quot;").Replace("'","&#39;");}
    }
}
#endif
