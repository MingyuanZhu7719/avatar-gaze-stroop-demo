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
        sealed class ContrastBlock {internal int RtN;internal double? Median,Accuracy;}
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
            var trialTable=new StudyAnalysisFiles.Table("participant_id","session_id","task","condition","block_index","original_block_index","block_attempt","is_retest","purpose","learning_stage","trial_id","stimulus","word","ink","congruent","direction","set_size","target_id","response","expected_answer","onset_seconds","response_seconds","rt_seconds","correct","outcome","reason","block_completed","accuracy_included","rt_included","flags","visual_search_layout","live_degraded","block_exclusions");
            var blocks=new StudyAnalysisFiles.Table("participant_id","session_id","task","condition","block_index","block_attempt","is_retest","purpose","completion","congruence_or_set_size","planned","responded","timed_out","censored","interrupted","accuracy_n","accuracy","correct_rt_n","correct_rt_median_seconds","correct_rt_mean_seconds","primary_original_only","live_degraded","block_exclusions");
            var audit=new StudyAnalysisFiles.Table("participant_id","session_id","task","condition","block_index","original_block_index","block_attempt","is_retest","purpose",
                "scheduled_original","replacement_queued","prepared","countdown_recorded","formal_started","status","interruption_reason","live_degraded",
                "live_degraded_seconds","live_degraded_episodes","live_fallback_seconds","live_fallback_episodes","live_formal_eye_loss_events","live_formal_loss_reasons",
                "participant_formal_eye_rows","invalid_eye_rows","unknown_eye_rows","primary_original_only","block_exclusions","session_end_reason","enrollment_slot","stimulus_version");
            var ratings=new StudyAnalysisFiles.Table("participant_id","session_id","task","condition","block_index","block_attempt","is_retest","purpose","item","value","missing_reason","questionnaire_version","flags");
            var eye=new StudyAnalysisFiles.Table("participant_id","session_id","record_kind","capture_id","task","phase","condition","block_index","block_attempt","rows","native_identity_changes","adjacent_duplicates","valid_direction","invalid_direction","unknown_validity","first_observed_seconds","last_observed_seconds","nonincreasing_times","observed_hz","calibration_counts");
            var replay=new StudyAnalysisFiles.Table("participant_id","session_id","event_time_seconds","record_kind","field","value");
            var eyeEvents=new StudyAnalysisFiles.Table("participant_id","session_id","event_time_seconds","record_kind","field","value");
            var events=new StudyAnalysisFiles.Table("participant_id","session_id","event_kind","count");
            var eventDetails=new StudyAnalysisFiles.Table("participant_id","session_id","event_time_seconds","record_kind","field","value");
            var aoi=new StudyAnalysisFiles.Table("participant_id","session_id","task","condition","block_index","block_attempt","purpose","render_observations","eligible","task_hits","eye_hits","remaining_face_hits","other_hits","unavailable","avatar_aoi_applicability","reason_counts","interpretation");
            var contrasts=new StudyAnalysisFiles.Table("participant_id","session_id","task","live_blocks","yoked_blocks","live_correct_rt_n","yoked_correct_rt_n","live_rt_median_seconds","yoked_rt_median_seconds","live_minus_yoked_rt_seconds","live_accuracy","yoked_accuracy","flags",
                "live_block_index","yoked_block_index","live_degraded","enrollment_slot","block_seconds","stimulus_version","participant_task_sessions_in_export");
            var sessionCounts=sources.SelectMany(s=>s.Analysis.Audit.Where(b=>b.Purpose=="within_participant_pilot")
                .Select(b=>new{s.Analysis.ParticipantId,b.Task}).Distinct()).GroupBy(x=>x).ToDictionary(g=>g.Key,g=>g.Count());
            var html=new StringBuilder("<!doctype html><meta charset='utf-8'><title>Contingency pilot analysis</title><style>body{font:16px/1.6 system-ui;max-width:1100px;margin:40px auto;padding:0 20px;color:#183040}table{border-collapse:collapse;width:100%}td,th{padding:9px;border-bottom:1px solid #ccd8e2;text-align:left}.note{background:#fff3d9;padding:15px}pre{white-space:pre-wrap}</style><h1>Contingency pilot analysis</h1><p class='note'>Descriptive pilot output. Original and replacement blocks remain separate. Fine eye/face accuracy has not been validated. No automatic RT trimming or perceived-evaluation composite.</p>");
            html.Append("<p>");foreach(string name in new[]{"trials","blocks","block_audit","contrasts","ratings","eye_quality","eye_availability","aoi_descriptive","gaze_distribution","gaze_responses","replay_events","configuration","sources","event_counts","event_details"})html.Append("<a href='").Append(name).Append(".csv'>").Append(name).Append("</a>　");html.Append("</p>");
            AppendFlow(html,sources,sessionCounts.Values.Any(n=>n>1));
            foreach(var source in sources)
            {
                token.ThrowIfCancellationRequested();var a=source.Analysis;
                sourceTable.Add(a.ParticipantId,a.SessionId,source.Path,source.Hash,a.RecordCount,a.EndReason,G(a.Configuration,"purpose"),PilotSessionRecorder.Schema);
                foreach(var pair in a.Configuration)configuration.Add(a.ParticipantId,a.SessionId,pair.Key,pair.Value);
                foreach(var trial in a.Trials)
                {
                    var f=trial.Fields;
                    trialTable.Add(a.ParticipantId,a.SessionId,trial.Get("task"),trial.Get("condition"),trial.Get("block_index"),trial.Get("original_block_index"),trial.Get("block_attempt"),trial.Get("is_retest"),trial.Get("purpose"),trial.Get("learning_stage"),trial.Get("trial_id"),trial.Get("stimulus_key"),trial.Get("word"),trial.Get("ink"),trial.Get("congruent"),trial.Get("direction"),trial.Get("set_size"),trial.Get("target_id"),trial.Get("response"),trial.Get("expected_answer"),trial.Get("onset_seconds"),trial.Get("response_seconds"),trial.ReactionSeconds,trial.Correct,trial.Get("outcome"),trial.Get("reason"),trial.CompletedBlock,trial.AccuracyIncluded,trial.RtIncluded,String.Join(";",trial.Flags),G(f,"visual_search_layout"),trial.Block?.LiveDegraded,Exclusions(trial.Block));
                }
                html.Append("<h2>").Append(E(a.ParticipantId)).Append(" · ").Append(E(a.SessionId)).Append("</h2><p>End: ").Append(E(a.EndReason??"No session end event")).Append("; ").Append(a.Trials.Count).Append(" recorded trials; ").Append(a.Blocks.Count(x=>G(x,"record_kind")=="block_completed")).Append(" completed blocks.</p><table><tr><th>Task</th><th>Condition / attempt</th><th>Difficulty</th><th>Accuracy</th><th>Correct RT median</th><th>Inclusion</th></tr>");
                foreach(var group in a.Trials.Where(x=>x.Get("learning_stage")=="formal").GroupBy(x=>PilotStudyAnalysis.BlockKey(x.Fields)+"/"+Difficulty(x)))
                {
                    var all=group.ToList();var first=all[0];
                    var scored=all.Where(x=>x.Flags.Count==0&&(x.Get("outcome")=="Responded"||x.Get("outcome")=="TimedOut")&&x.Correct.HasValue).ToList();
                    var rt=scored.Where(x=>x.Correct==true&&x.Get("outcome")=="Responded"&&x.ReactionSeconds>0).Select(x=>x.ReactionSeconds.Value).OrderBy(x=>x).ToArray();
                    double? accuracy=scored.Count>0?(double)scored.Count(x=>x.Correct==true)/scored.Count:(double?)null,median=Median(rt),mean=rt.Length>0?rt.Average():(double?)null;
                    bool primary=first.Block.Primary;
                    blocks.Add(a.ParticipantId,a.SessionId,first.Get("task"),first.Get("condition"),first.Get("block_index"),first.Get("block_attempt"),first.Get("is_retest"),first.Get("purpose"),first.CompletedBlock?"Completed":"IncompleteOrInterrupted",Difficulty(first),all.Count,all.Count(x=>x.Get("outcome")=="Responded"),all.Count(x=>x.Get("outcome")=="TimedOut"),all.Count(x=>x.Get("outcome")=="Censored"),all.Count(x=>x.Get("outcome")=="Interrupted"),scored.Count,accuracy,rt.Length,median,mean,primary,first.Block.LiveDegraded,Exclusions(first.Block));
                    string inclusion=primary?"Completed original":"Excluded · "+Exclusions(first.Block).Replace('_',' ');
                    html.Append("<tr><td>").Append(E(first.Get("task"))).Append("</td><td>").Append(E(first.Get("condition"))).Append(" / ").Append(E(first.Get("block_attempt"))).Append("</td><td>").Append(E(Difficulty(first))).Append("</td><td>").Append(accuracy.HasValue?(accuracy.Value*100).ToString("F1",Inv)+"%":"—").Append("</td><td>").Append(median.HasValue?(median.Value*1000).ToString("F1",Inv)+" ms":"—").Append("</td><td>").Append(E(inclusion)).Append("</td></tr>");
                }
                html.Append("</table>");
                string version=G(a.Configuration,"stimulus_version"),slot=G(a.Configuration,"enrollment_slot");
                foreach(var b in a.Audit)
                {
                    audit.Add(a.ParticipantId,a.SessionId,b.Task,b.Condition,b.Index,b.OriginalIndex,b.Attempt,b.Retest,b.Purpose,
                        b.Planned,b.Queued,b.Prepared,b.Countdown,b.Formal,b.Status,b.Reason,b.LiveDegraded,b.DegradedSeconds,b.DegradedEpisodes,b.FallbackSeconds,b.FallbackEpisodes,
                        b.Condition=="Live"&&b.Formal?(int?)b.AvailabilityLosses.Count:null,String.Join(";",b.AvailabilityLosses),b.EyeRows,b.EyeInvalid,b.EyeUnknown,
                        b.Primary,Exclusions(b),a.EndReason,slot,version);
                }
                foreach(var task in a.Audit.Where(b=>b.Purpose=="within_participant_pilot").GroupBy(b=>b.Task))
                    WriteContrast(a,task,contrasts,sessionCounts[new{a.ParticipantId,Task=task.Key}]);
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
            PilotGazeAnalysis.Write(sources.Select(s=>s.Analysis),output,token);
            var tables=new[]{sourceTable,configuration,trialTable,blocks,ratings,eye,replay,events,eyeEvents,contrasts,aoi,eventDetails,audit};var names=new[]{"sources","configuration","trials","blocks","ratings","eye_quality","replay_events","event_counts","eye_availability","contrasts","aoi_descriptive","event_details","block_audit"};
            for(int i=0;i<tables.Length;i++){token.ThrowIfCancellationRequested();tables[i].Save(output,names[i]+".csv");}
            string methods="Protocol: new named contingency pilot; do not map conditions to old A/B/C/D. Selected tasks and orders are frozen in configuration.csv. Independent-library donor sessions are descriptive sources only, excluded from primary outcomes.\n"+
                "Tutorial/exam trials never enter formal summaries. Planned streams are balanced in full chunks; fixed-duration completed prefixes need not be exactly 50:50. Separate InkColour, WordMeaning, SameDirection, OppositeDirection and VisualSearch; search summaries split 12 and 24 items.\n"+
                "Accuracy uses unambiguous responded trials and explicit VisualSearch timeouts. Fixed-duration cutoffs and interrupted/pending trials are censored/missing, never incorrect. RT uses positive, internally consistent correct responses; no automatic outlier deletion. RT is software presentation acknowledgement to input poll, not validated photon-to-button latency.\n"+
                "blocks.csv describes attempts with trials. primary_original_only marks eligible completed original recipient blocks. trials.csv records individual inclusion. Replacements, interrupted attempts and degraded Live blocks remain descriptive only. Live status legacy_unknown identifies earlier recordings without a degradation declaration. Brief fallback alone does not exclude a block.\n"+
                "block_audit.csv includes scheduled originals even if never started, queued replacements and observed attempts. Without a schedule only observed attempts are known. Count scheduled originals, countdowns, formal starts and interruptions separately by condition. Participant invalid and unknown eye rows use participant_formal_eye_rows as denominator. Zero rows means no observations. Live formal loss events count unavailable notifications, including changes in reason. Use fallback episodes for contiguous gaps. Fallback includes brief losses. Degraded duration includes sustained episodes from the first invalid sample. Blank durations are unavailable.\n"+
                "contrasts.csv reports Live minus Yoked correct RT medians within one participant, session and task only. Each condition requires one eligible completed original and at least one accepted correct RT. Flags explain withheld contrasts. Check participant_task_sessions_in_export before pooling repeated participants. The differences describe the observed difficulty mixture. No inferential tests or perceived-evaluation claims are made.\n"+
                "gaze_distribution.csv and gaze_responses.csv use exploratory gaze proxies from the participant view. They do not establish validated fixations, causal effects or true operator latency. Missing observations or no eligible initiations leave response rates unevaluable. held_over_300ms_rows counts Live observations using a pose received more than 300 ms earlier. Each held pose can span multiple observations. Blank means no pose rows or incomplete flag coverage.\n"+
                "Eye recording windows begin with formal countdown and can include celebrations, questionnaires and rest until task completion. eye_quality.csv separates eye_observation rows by phase within each block, so non-answering intervals are not pooled with Formal trials. Missing phase is Unknown. Native eye_acquisition rows are grouped only by capture_id and labelled NativeTimelineUnaligned, never relabelled using drain-time task/phase. They preserve raw frame/time, validity and capture diagnostics without fabricated historical head pose or AOI; native_timestamp is opaque, not synchronized. Native observed Hz is acquisition rows over the wall-clock span within each capture_id; periods without recorded samples reduce that rate. Render observations and repeated native frames are separate and not sensor frequency. Calibration-reported-ready is not accuracy. Eye data is not captured during tutorial/exam. Immediate capture-stop events explicitly mark unverified native tail coverage.\n"+
                "Six custom ratings remain individual items; CannotJudge and NotApplicableNoAvatar remain distinct. No perceived-evaluation composite or causal inference is calculated. replay_events.csv preserves source/material/playback event details.\n"+
                "aoi_descriptive.csv counts eligible completed-render surface-proxy observations; repeated native frames remain repeated observations. Task, eyes, remaining face and other are exclusive; invalid, nonmatching-render and outside-task samples remain unavailable. No-avatar eyes/face are structurally not applicable. These are not fixation counts, dwell durations or validated spatial accuracy. event_details.csv exposes all non-frame task/status/replay metadata in readable columns; original high-rate eye and geometry payloads remain in the source.\n"+
                "Source SHA-256 identifies analyzed bytes. A close footer establishes parsed orderly closure only, not hardware correctness or power-loss durability. Preserve originals. CSV display cells are escaped against spreadsheet formulas; raw input fields_utf8_b64 preserves exact values.\n";
            File.WriteAllText(FP(Path.Combine(output,"methods.txt")),methods,new UTF8Encoding(true));
            html.Append("<h2>Analysis rules</h2><pre>").Append(E(methods)).Append("</pre>");File.WriteAllText(FP(Path.Combine(output,"report.html")),html.ToString(),new UTF8Encoding(false));
        }
        static void AppendFlow(StringBuilder html,IEnumerable<Source> sources,bool repeated)
        {
            var originals=sources.SelectMany(s=>s.Analysis.Audit)
                .Where(b=>!b.Retest&&b.Purpose=="within_participant_pilot").GroupBy(b=>b.Condition).ToList();
            if(originals.Count==0)return;
            html.Append("<h2>Original blocks by condition</h2><p>Counts across recipient sessions and tasks. Interruptions include countdown failures. A degraded Live block can finish while remaining excluded from primary comparisons.</p>");
            if(repeated)html.Append("<p class='note'>Some participants have multiple sessions for the same task. Check the session IDs before combining results.</p>");
            html.Append("<table><tr><th>Condition</th><th>Scheduled</th><th>Formal starts</th><th>Interrupted</th><th>Completed</th><th>Completed with degraded gaze</th><th>Eligible originals</th></tr>");
            foreach(var group in originals)
            {
                bool live=group.Key=="Live";
                var completed=group.Where(b=>b.Completed).ToArray();
                string degraded=live&&completed.All(b=>b.LiveDegraded=="true"||b.LiveDegraded=="false")?
                    completed.Count(b=>b.LiveDegraded=="true").ToString(Inv):"—";
                html.Append("<tr><td>").Append(E(group.Key)).Append("</td><td>").Append(group.All(b=>b.Planned)?group.Count().ToString(Inv):"—")
                    .Append("</td><td>").Append(group.Count(b=>b.Formal)).Append("</td><td>").Append(group.Count(b=>b.Terminal=="block_interrupted"))
                    .Append("</td><td>").Append(completed.Length).Append("</td><td>").Append(degraded).Append("</td><td>").Append(group.Count(b=>b.Primary)).Append("</td></tr>");
            }
            html.Append("</table><p>— indicates unavailable or inapplicable information. See block_audit.csv for all attempts, missing blocks and reasons.</p>");
        }
        static string Exclusions(PilotBlockAudit b)
        {
            if(b==null)return "";
            var reasons=new List<string>(b.Exclusions);
            if(!b.Completed)reasons.Add(b.Status);
            if(b.Retest)reasons.Add("replacement");
            if(b.Purpose!="within_participant_pilot")reasons.Add("outside_recipient_protocol");
            return String.Join(";",reasons);
        }
        static ContrastBlock Summarize(PilotStudyAnalysis analysis,PilotBlockAudit block)
        {
            if(block==null||!block.Primary)return null;
            var scored=analysis.Trials.Where(x=>x.Block==block&&x.AccuracyIncluded).ToArray();
            var rt=scored.Where(x=>x.RtIncluded).Select(x=>x.ReactionSeconds.Value).OrderBy(x=>x).ToArray();
            return new ContrastBlock{RtN=rt.Length,Median=Median(rt),Accuracy=scored.Length>0?(double)scored.Count(x=>x.Correct==true)/scored.Length:(double?)null};
        }
        static void WriteContrast(PilotStudyAnalysis a,IGrouping<string,PilotBlockAudit> task,StudyAnalysisFiles.Table contrasts,int sessions)
        {
            var live=task.Where(b=>!b.Retest&&b.Condition=="Live").ToArray();
            var yoked=task.Where(b=>!b.Retest&&b.Condition=="Yoked").ToArray();
            var liveBlock=live.Length==1?live[0]:null;
            var yokedBlock=yoked.Length==1?yoked[0]:null;
            var l=Summarize(a,liveBlock);var y=Summarize(a,yokedBlock);
            var flags=new List<string>();
            if(l==null||y==null)
            {
                flags.Add("requires_exactly_one_completed_original_per_condition");
                if(live.Length>1||yoked.Length>1)flags.Add("ambiguous_original");
                if(liveBlock!=null&&!liveBlock.Primary)flags.Add("Live_"+Exclusions(liveBlock));
                if(yokedBlock!=null&&!yokedBlock.Primary)flags.Add("Yoked_"+Exclusions(yokedBlock));
            }
            else if(!l.Median.HasValue||!y.Median.HasValue)flags.Add("no_eligible_correct_rt");
            double? difference=flags.Count==0?l.Median-y.Median:null;
            contrasts.Add(a.ParticipantId,a.SessionId,task.Key,live.Count(b=>b.Completed),yoked.Count(b=>b.Completed),
                l?.RtN,y?.RtN,l?.Median,y?.Median,difference,l?.Accuracy,y?.Accuracy,String.Join(";",flags),
                liveBlock?.Index,yokedBlock?.Index,liveBlock?.LiveDegraded,G(a.Configuration,"enrollment_slot"),
                G(a.Configuration,"block_seconds"),G(a.Configuration,"stimulus_version"),sessions);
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
