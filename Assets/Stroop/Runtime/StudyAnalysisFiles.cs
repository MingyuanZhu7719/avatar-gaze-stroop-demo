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
    public sealed class StudyAnalysisSource
    {
        public string Path, Sha256;
        public StudyAnalysis Analysis;
        public StudyDataReadSummary Read;
    }

    public static class StudyAnalysisFiles
    {
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        // Keep the normalized original path in provenance and the UI. Windows
        // extended paths are needed at filesystem boundaries: modern
        // Framework normalization alone does not opt every host into long
        // Win32 paths, and an 8.3 alias may expand back past MAX_PATH.
        internal static string FileSystemPath(string fullPath)
        {
            if(System.IO.Path.DirectorySeparatorChar!='\\'||fullPath.StartsWith(@"\\?\",StringComparison.Ordinal))return fullPath;
            return fullPath.StartsWith(@"\\",StringComparison.Ordinal)?@"\\?\UNC\"+fullPath.Substring(2):@"\\?\"+fullPath;
        }
        public static string Run(IEnumerable<string> paths,string outputParent,Action<string> progress,CancellationToken token)
        {
            if(paths==null)throw new ArgumentNullException("paths");
            var inputs=paths.Select(System.IO.Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(inputs.Length==0||inputs.Length>1000)throw new ArgumentException("Select between 1 and 1000 participant VRAW or CSV files.");
            // Only explicitly selected companion trajectories may be opened.
            var clips=inputs.Where(x=>x.EndsWith(".yoked.csv",StringComparison.OrdinalIgnoreCase)).ToArray();
            inputs=inputs.Except(clips,StringComparer.OrdinalIgnoreCase).ToArray();
            int pilotInputs=inputs.Count(PilotStudyAnalysisFiles.IsPilotFile);
            if(pilotInputs>0)
            {
                if(pilotInputs!=inputs.Length)throw new ArgumentException("Analyze the new contingency-pilot recordings separately from legacy A/B/C/D recordings; their conditions and protocols differ.");
                return PilotStudyAnalysisFiles.Run(inputs,outputParent,progress,token,clips);
            }
            if(clips.Length>0)throw new ArgumentException("Select a completed pilot CSV with optional .yoked.csv trajectories.");
            var sessions=new HashSet<string>(StringComparer.Ordinal);var sources=new List<StudyAnalysisSource>();
            foreach(string path in inputs)
            {
                token.ThrowIfCancellationRequested();if(progress!=null)progress("Reading "+System.IO.Path.GetFileName(path));
                var source=new StudyAnalysisSource{Path=path,Analysis=new StudyAnalysis()};
                // FileShare.Read prevents opening an actively written recording
                // and keeps the exact bytes stable through verification+hashing.
                using(var stream=new FileStream(FileSystemPath(path),FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))
                {
                    source.Read=StudyDataReader.Read(stream,System.IO.Path.GetExtension(path),source.Analysis.Accept,token);
                    if(source.Read.Status=="Cancelled")throw new OperationCanceledException(token);
                    if(source.Read.Status!="Complete")throw new InvalidDataException(System.IO.Path.GetFileName(path)+": "+source.Read.Message+" No report has been published. Use a completed recording/export.");
                    stream.Position=0;using(var sha=SHA256.Create())
                    {
                        var buffer=new byte[65536];int read;
                        while((read=stream.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();sha.TransformBlock(buffer,0,read,buffer,0);}
                        token.ThrowIfCancellationRequested();sha.TransformFinalBlock(new byte[0],0,0);
                        source.Sha256=BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
                    }
                }
                token.ThrowIfCancellationRequested();source.Analysis.Finish();
                if(!sessions.Add(source.Analysis.SessionId))throw new InvalidDataException("The same session was selected more than once (for example its VRAW and CSV). Select one source per session: "+source.Analysis.SessionId);
                sources.Add(source);
            }
            token.ThrowIfCancellationRequested();string parent=System.IO.Path.GetFullPath(outputParent);Directory.CreateDirectory(FileSystemPath(parent));
            string name="StroopAnalysis-"+DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ",Inv)+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
            string target=System.IO.Path.Combine(parent,name),stage=System.IO.Path.Combine(parent,"."+name+".working");
            Directory.CreateDirectory(FileSystemPath(stage));
            try
            {
                if(progress!=null)progress("Writing report and analysis tables");
                Write(sources,stage,token);token.ThrowIfCancellationRequested();Directory.Move(FileSystemPath(stage),FileSystemPath(target));
                return System.IO.Path.Combine(target,"report.html");
            }
            catch
            {
                // Only our newly-created, uniquely-named staging directory.
                if(Directory.Exists(FileSystemPath(stage)))Directory.Delete(FileSystemPath(stage),true);throw;
            }
        }

        public static void Write(IList<StudyAnalysisSource> sources,string directory,CancellationToken token)
        {
            directory=System.IO.Path.GetFullPath(directory);
            var trials=new Table("session_id","trial_id","scope","block_index","condition","segment","response_rule","rule_provenance","word","ink","expected_response","response","congruence","correct_recomputed","rt_seconds","onset_local_seconds","response_local_seconds","response_event_local_seconds","task_clock_id","onset_basis","unity_render_seconds","unity_render_basis","planned_events","presented_events","response_events","accuracy_included","correct_rt_included","flags","list_id","retry_of","task_kind","set_size","target_item","selected_item","outcome","search_selection_seconds","timeout_elapsed_seconds","timeout_local_seconds","timeout_event_local_seconds","search_schema","layout_seed","training_protocol","learning_stage","practice_attempt","tutorial_round","eye_recording_policy","eye_recording_expectation","participant_id","participant_task","control_mode");
            var blocks=new Table("session_id","scope","block_index","condition","response_rule","congruence","trial_rows","planned_trials","presented_trials","responded_trials","interrupted_trials","accuracy_n","correct_n","accuracy_proportion","correct_rt_n","mean_rt_seconds","median_rt_seconds","sd_rt_seconds","p95_rt_seconds","task_kind","set_size","timed_out_trials","training_protocol","practice_attempt","tutorial_round","participant_id","participant_task","control_mode");
            var training=new Table("session_id","scope","training_protocol","task_kind","response_rule","practice_attempt","tutorial_round","completion_observed","completion_summary_events","planned_trials","correct_first_declared","pass_threshold","threshold_provenance","passed_declared","completion_local_seconds","reconstructed_trial_rows","reconstructed_accuracy_eligible","reconstructed_correct","flags","participant_id","participant_task","control_mode");
            var contrasts=new Table("session_id","block_index","condition","response_rule","congruent_correct_rt_n","incongruent_correct_rt_n","incongruent_minus_congruent_median_seconds","incongruent_minus_congruent_mean_seconds","participant_id","participant_task","control_mode");
            var ratings=new Table("session_id","block_index","condition","response_rule","item","value","language","questionnaire_version","event_local_seconds","flags","participant_id","participant_task","control_mode");
            var eyes=new Table("session_id","block_index","condition","segment","phase","acquisition_rows","native_identity_changes","adjacent_native_duplicates","nonincreasing_native_frame_transitions","callback_time_n","callback_span_seconds","callback_receipt_observed_hz","nonincreasing_callback_times","combined_valid_n","combined_invalid_n","combined_unknown_n","calibration_state_counts","runtime_state_counts","observation_rows","aoi_eligible_observations","aoi_ineligible_observations","owner_quality_marker_counts","eye_recording_policy","eye_recording_expectation","participant_id","participant_task","control_mode");
            var aoi=new Table("session_id","block_index","condition","segment","phase","category","observation_n","eligible_observation_n","observation_proportion","avatar_aoi_applicability","accuracy_status","eye_recording_policy","eye_recording_expectation","participant_id","participant_task","control_mode");
            var provenance=new Table("session_id","source_file","source_sha256","input_format","record_count","source_terminal","chain_verified_by_analyzer","source_chain_digest","run_kind","source","design","planned_blocks","blocks_ended","session_end_reason","analyzer_version","training_protocol","eye_recording_policy","training_eye_expectation","unexpected_preformal_eye_rows","formal_eye_window_open_events","formal_eye_window_open_local_seconds","participant_id","participant_task","allocation_scheme","allocation_id","condition_order","list_by_block","b_initial_target","software_version","control_mode");
            var events=new Table("session_id","event_kind","count","participant_id","participant_task","control_mode");
            var availability=new Table("session_id","availability_observation","reason","transition","first_owner_observation_local_seconds","last_owner_observation_local_seconds","following_state_observation_local_seconds","time_basis","first_record_ordinal","last_record_ordinal","observation_rows","first_task_cursor","last_task_cursor","interpretation","participant_id","participant_task","control_mode");
            var searchItems=new Table("session_id","trial_id","block_index","condition","segment","set_size","layout_id","layout_seed","item_id","slot","grid_column","grid_row","colour","pattern","is_target","coordinate_basis","scope","training_protocol","learning_stage","practice_attempt","tutorial_round","participant_id","participant_task","control_mode");
            var searchEvents=new Table("session_id","trial_id","block_index","condition","segment","action","item_id","event_local_seconds","cue_first_render_unity_seconds","cue_rendered_elapsed_seconds","cue_timing_basis","flags","scope","training_protocol","learning_stage","practice_attempt","tutorial_round","participant_id","participant_task","control_mode");
            var poseHolds=new Table("session_id","participant_id","participant_task","control_mode","block_index","condition","segment","trial_id","receipt_origin","participant_clock_id","original_receipt_local_seconds","first_held_observation_local_seconds","last_held_observation_local_seconds","first_receipt_age_seconds","last_receipt_age_seconds","following_observation_local_seconds","end_observation","hold_threshold_seconds","receipt_budget_seconds","held_observation_count","time_basis");
            foreach(var s in sources)
            {
                token.ThrowIfCancellationRequested();var a=s.Analysis;a.Finish();
                provenance.Add(a.SessionId,System.IO.Path.GetFileName(s.Path),s.Sha256,s.Read.Format,s.Read.RecordCount,s.Read.SourceTerminalObserved,s.Read.ChainVerified,s.Read.VerifiedChainSha256,a.RunKind,a.Source,a.Design,a.PlannedBlocks,a.EndedBlocks,a.SessionEndReason,StudyAnalysis.Version,a.TrainingProtocol,a.EyeRecordingPolicy,a.TrainingEyeExpectation,a.UnexpectedPreformalEyeRows,a.FormalEyeWindowOpenEvents,a.FormalEyeWindowOpenTime,a.ParticipantId,a.ParticipantTask,a.AllocationScheme,a.AllocationId,a.ConditionOrder,a.ListByBlock,a.BInitialTarget,a.SoftwareVersion,a.ControlMode);
                foreach(var t in a.Trials)trials.Add(t.Session,t.Id,t.Scope,t.Block,t.Condition,t.Segment,t.Rule,t.RuleProvenance,t.Word,t.Ink,t.Expected,t.Response,t.Congruence,t.Correct,t.ReactionSeconds,t.Onset,t.ResponseTime,t.ResponseEventTime,t.TaskClockId,t.OnsetBasis,t.UnityRenderSeconds,t.UnityRenderBasis,t.PlannedCount,t.PresentedCount,t.ResponseCount,t.AccuracyIncluded,t.RtIncluded,String.Join(";",t.Flags),t.List,t.RetryOf,t.TaskKind,t.SetSize,t.TargetItem,t.SelectedItem,t.Outcome,t.VisualSearch?t.ReactionSeconds:null,t.TimeoutSeconds,t.TimeoutTime,t.TimeoutEventTime,t.SearchSchema,t.LayoutSeed,t.TrainingProtocol,t.LearningStage,t.PracticeAttempt,t.TutorialRound,t.EyeRecordingPolicy,t.EyeRecordingExpectation,a.ParticipantId,a.ParticipantTask,a.ControlMode);
                foreach(var p in a.TrainingAttempts.OrderBy(x=>x.Attempt))training.Add(p.Session,p.Scope,p.TrainingProtocol,p.TaskKind,p.Rule,p.Attempt,p.TutorialRound,p.CompletionObserved,p.SummaryCount,p.Planned,p.CorrectFirst,p.Threshold,p.ThresholdProvenance,p.Passed,p.CompletionTime,p.ReconstructedTrialCount,p.ReconstructedEligible,p.ReconstructedCorrect,String.Join(";",p.Flags),a.ParticipantId,a.ParticipantTask,a.ControlMode);
                var summary=a.Summaries().ToArray();
                foreach(var b in summary)blocks.Add(a.SessionId,b.Scope,b.Block,b.Condition,b.Rule,b.Congruence,b.Trials,b.Planned,b.Presented,b.Responded,b.Interrupted,b.AccuracyN,b.Correct,b.Accuracy,b.RtN,b.MeanRt,b.MedianRt,b.SdRt,b.P95Rt,b.TaskKind,b.SetSize,b.TimedOut,b.TrainingProtocol,b.PracticeAttempt,b.TutorialRound,a.ParticipantId,a.ParticipantTask,a.ControlMode);
                foreach(var pair in summary.Where(x=>x.Scope=="Formal"&&x.TaskKind=="Stroop").GroupBy(x=>new{x.Block,x.Condition,x.Rule}))
                {
                    var c=pair.FirstOrDefault(x=>x.Congruence=="Congruent");var i=pair.FirstOrDefault(x=>x.Congruence=="Incongruent");
                    contrasts.Add(a.SessionId,pair.Key.Block,pair.Key.Condition,pair.Key.Rule,c==null?0:c.RtN,i==null?0:i.RtN,
                        c==null||i==null?null:i.MedianRt-c.MedianRt,c==null||i==null?null:i.MeanRt-c.MeanRt,a.ParticipantId,a.ParticipantTask,a.ControlMode);
                }
                foreach(var r in a.Ratings)ratings.Add(r.Session,r.Block,r.Condition,r.Rule,r.Item,r.Value,r.Language,r.Version,r.LocalTime,r.Flags,a.ParticipantId,a.ParticipantTask,a.ControlMode);
                foreach(var e in a.EyeGroups)
                {
                    string condition=e.Phase=="NativeAcquisitionUnaligned"||e.Phase=="OwnerObservationUnaligned"?"Unaligned":a.Condition(e.Block);bool absent=condition=="D"||condition=="NoAvatar";
                    eyes.Add(a.SessionId,e.Block,condition,e.Segment,e.Phase,e.AcquisitionRows,e.NativeChanges,e.AdjacentDuplicates,e.NonIncreasingNativeFrames,e.CallbackTimes,e.LastCallback-e.FirstCallback,e.ObservedHz,e.NonIncreasingCallbackTimes,e.CombinedValid,e.CombinedInvalid,e.CombinedUnknown,Counts(e.Calibration),Counts(e.Runtime),e.Observations,e.AoiEligible,e.AoiMissing,Counts(e.ObservationReasons),a.EyeRecordingPolicy,e.RecordingExpectation,a.ParticipantId,a.ParticipantTask,a.ControlMode);
                    foreach(string category in new[]{"Task","Eyes","RemainingFace","Other"})
                    {
                        long n;e.Aoi.TryGetValue(category,out n);bool na=absent&&(category=="Eyes"||category=="RemainingFace");
                        aoi.Add(a.SessionId,e.Block,condition,e.Segment,e.Phase,category,na?(object)null:n,e.AoiEligible,na||e.AoiEligible==0?(double?)null:(double)n/e.AoiEligible,absent?"NOT_APPLICABLE_NO_AVATAR":"Avatar present or unknown; see condition","DEFERRED_NOT_VALIDATED",a.EyeRecordingPolicy,e.RecordingExpectation,a.ParticipantId,a.ParticipantTask,a.ControlMode);
                    }
                }
                foreach(var hold in a.WozPoseHolds)poseHolds.Add(a.SessionId,a.ParticipantId,a.ParticipantTask,a.ControlMode,hold.Block,hold.Condition,hold.Segment,hold.Trial,hold.ReceiptOrigin,hold.ClockId,hold.OriginalReceiptTime,hold.FirstObservedTime,hold.LastObservedTime,hold.FirstReceiptAge,hold.LastReceiptAge,hold.FollowingObservedTime,hold.EndObservation,hold.Threshold,hold.Cap,hold.ObservationCount,"FORWARD_OPERATOR_POSE_SOFTWARE_OBSERVATION_BOUNDS_NOT_CONTINUOUS_DURATION");
                foreach(var e in a.EventCounts.OrderBy(x=>x.Key,StringComparer.Ordinal))events.Add(a.SessionId,e.Key,e.Value,a.ParticipantId,a.ParticipantTask,a.ControlMode);
                foreach(var e in a.EyeAvailability)availability.Add(a.SessionId,e.State,e.Reason,e.Transition,e.FirstObservedLocalSeconds,e.LastObservedLocalSeconds,e.FollowingObservedLocalSeconds,e.TimeBasis,e.FirstRecordOrdinal,e.LastRecordOrdinal,e.ObservationRows,e.FirstTaskCursor,e.LastTaskCursor,"SOFTWARE_OBSERVATIONS_NOT_EXACT_SENSOR_GAPS_OR_VALIDITY",a.ParticipantId,a.ParticipantTask,a.ControlMode);
                foreach(var item in a.SearchItems)searchItems.Add(item.Session,item.Trial,item.Block,item.Condition,item.Segment,item.SetSize,item.LayoutId,item.LayoutSeed,item.Id,item.Slot,item.Slot%6,item.Slot/6,item.Colour,item.Pattern,item.IsTarget,"six_columns_four_rows_slot_layout_not_measured_eye_AOI",item.Scope,item.TrainingProtocol,item.LearningStage,item.PracticeAttempt,item.TutorialRound,a.ParticipantId,a.ParticipantTask,a.ControlMode);
                foreach(var e in a.SearchEvents)searchEvents.Add(e.Session,e.Trial,e.Block,e.Condition,e.Segment,e.Action,e.Item,e.LocalTime,e.CueFirstRenderUnitySeconds,e.CueRenderedElapsedSeconds,e.CueBasis,e.Flags,e.Scope,e.TrainingProtocol,e.LearningStage,e.PracticeAttempt,e.TutorialRound,a.ParticipantId,a.ParticipantTask,a.ControlMode);
            }
            trials.Save(directory,"trials.csv");blocks.Save(directory,"blocks.csv");contrasts.Save(directory,"contrasts.csv");ratings.Save(directory,"ratings.csv");eyes.Save(directory,"eye_quality.csv");aoi.Save(directory,"aoi_observations.csv");provenance.Save(directory,"sources.csv");events.Save(directory,"event_counts.csv");
            searchItems.Save(directory,"visual_search_items.csv");searchEvents.Save(directory,"visual_search_events.csv");training.Save(directory,"training_attempts.csv");
            availability.Save(directory,"eye_availability.csv");poseHolds.Save(directory,"woz_pose_holds.csv");
            string methods="Avatar Stroop Analyzer "+StudyAnalysis.Version+"\r\n"+
                "Inputs are read-only. VRAW chain verification checks integrity; CSV source-chain values are declarations only. Neither establishes research eligibility. VRAW0006 records Automatic participant apparatus sessions; VRAW0007 records participant apparatus sessions with explicitly selected OperatorWoZ control. Older formats retain their recorded development scope.\r\n"+
                "One source per session. Participant sessions from the same person share participant_id across tasks; session_id identifies an individual attempt. Older recordings leave participant_id empty. sources.csv preserves the participant task, allocation scheme, condition order, zero-based list indices by block, and initial B gaze target. Every table preserves control_mode; do not pool Automatic and OperatorWoZ without an explicit analysis decision. WoZ A/B/C labels describe the assigned conditions, not verified delivery of the Automatic gaze schedule. No cross-participant inferential statistics or p-values are computed.\r\n"+
                "Block indices are zero-based and conditions follow recorded allocation. Tutorial, PracticeExam, legacy Practice and Formal scopes are separate; unknown phases are not formal. Only Formal enters task contrasts. Each trial ID, including interrupted attempts/retries, is retained.\r\n"+
                "Training protocol tutorial-exam-v1 uses unlimited tutorial questions with feedback followed by a 10-question first-response exam, passing at 8 correct. Trial and block tables preserve practice_attempt and tutorial_round. training_attempts.csv preserves declared completion/score/pass and checks it against eligible recorded exam trials; incomplete or conflicting attempts are flagged. Legacy eight-question 6/8 practice remains labelled Practice with its inferred legacy threshold; it is not converted to the new protocol. Training data never enter formal behavioural aggregates.\r\n"+
                "Eye recording policy formal-session-v1 starts at the first formal block countdown and continues across formal blocks, questionnaires and rests until the session ends. Tutorial/exam eye recording is NOT_REQUESTED_TRAINING, not missing or zero-quality data. Formal trials are EXPECTED_FORMAL; this expectation is not proof of coverage. No synthetic empty eye rows or validity zeros are created. Observed preformal eye rows are preserved and flagged as unexpected. Logs without this explicit policy remain LEGACY_OR_UNDECLARED; tutorial-exam-v1 alone does not imply formal-only eye recording. sources.csv preserves the formal_eye_recording_window_open declaration count and local time; this boundary does not prove sample arrival. Native and owner-marker rows remain unaligned to individual blocks; the declared policy is not a native sample timing assignment.\r\n"+
                "Accuracy: unambiguous planned/presented/responded, uninterrupted trials with known phase, rule and colours. No response is missing, not an incorrect response. Correctness is recomputed using ink or word meaning and checked against declarations.\r\n"+
                "RT: correct accuracy-eligible trials with finite positive declared RT and task onset, consistent onset declarations and no impossible event ordering. response_local_seconds is derived from the response-declared onset plus RT; response_event_local_seconds is the later event logging time, not the input capture time. onset_basis identifies presentation- or response-declared onset. No automatic outlier trimming. Times are seconds; software onset is not a measured photon/display timestamp.\r\n"+
                "RT SD is sample SD; quantiles use linear interpolation at (n-1)*p. Interference is incongruent minus congruent within the same session/block/rule. Missing cells remain empty. No pooling of InkColor and WordMeaning.\r\n"+
                "VisualSearch is a separate task, labelled SelectTarget in the response-rule column. Word/ink/congruence do not apply. Layouts are decoded from recorded visual_search_layout rather than regenerated from a seed; target/selection identity and metadata are checked. Summaries separate 12 and 24 items within each block. No Stroop interference contrast is produced for search.\r\n"+
                "VisualSearch accuracy includes unambiguous presented selections and explicit timed-out trials; a timeout is incorrect and reported separately. Missing/unfinished trials are not assumed to be timeouts. Correct RT summaries exclude timeouts and incorrect selections. search_selection_seconds includes both search and controller selection, not pure visual-search latency. Hover is a pointer event, not proof the participant found or fixated the target. Grid slots are layout coordinates, not validated item-level eye AOIs.\r\n"+
                "Ratings preserve five individual 1-5 responses and questionnaire versions. Duplicates/invalid values are flagged. No unvalidated perceived-evaluation composite or causal conclusion is produced.\r\n"+
                "Eye: native acquisitions and geometry observations are separate. Native acquisitions have no task/block alignment and are reported for the whole source as NativeAcquisitionUnaligned. Native identity changes are counted sequentially; they are not globally unique after counter resets. Observed Hz=(callback_time_n-1)/(last-first callback receipt time); gaps in recording reduce this wall-span rate. Nonmonotonic callback time disables Hz. This is not sensor exposure frequency. Calibration enum 0=Unknown,1=Required,2=ReportedReady; ReportedReady does not prove accuracy.\r\n"+
                "eye_availability.csv groups consecutive owner observations by state and reason. CLIENT_INITIALIZATION_FAILED and CLIENT_FAULTED mark native client failures while behavioral recording continues. First/last/following timestamps are software observation bounds, not exact physical outage endpoints or missing-sample counts. DATA_RESUMED means a recorded observation returned after missing data; it does not prove valid gaze, successful calibration or complete recovery. Inspect runtime/calibration and validity evidence separately. DUPLICATE is not treated as a disconnect. Empty tables mean no availability evidence, not zero missingness. These markers do not exclude otherwise valid behavioral trials.\r\n"+
                "AOI denominator: valid active-task geometry observations, including repeated native frames. These proportions are NOT dwell durations or fixation counts. Ineligible/missing geometry is separate; no interpolation. No-avatar D eye/face measures are structurally not applicable. Fine eye/face spatial accuracy remains deferred.\r\n"+
                "Before research: finalize eligibility/consent externally; pre-register RT outlier and missingness rules, compare tracking quality and interruptions by condition, verify questionnaire design/versions, and complete deferred spatial accuracy validation for fine AOI claims.\r\n"+
                "woz_pose_holds.csv reports forward operator-pose holds beyond150ms, permitted only up to300ms by the Photon receipt-age policy. Original receipt times are not refreshed. First/last/following observations are software bounds, not exact continuous visibility durations; OPEN_NO_FOLLOWING_OBSERVATION has no observed endpoint. A CLEARED event may be later than300ms and reports removal, never permitted display beyond the cap. No held or interpolated participant eye samples are created. Empty tables mean no recorded hold evidence, not guaranteed absence. Automatic and LAN recordings must not be interpreted as Photon holds.\r\n"+
                "CSV cells containing formula-like text receive a leading apostrophe for spreadsheet safety. Original files remain authoritative. sources.csv records SHA-256 and provenance.\r\n";
            File.WriteAllText(FileSystemPath(System.IO.Path.Combine(directory,"methods.txt")),methods,new UTF8Encoding(true));
            LegacyStudyReport.Write(sources, methods, directory, token);
        }

        internal static string Counts(Dictionary<string,long> counts){return String.Join(";",counts.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Key+":"+x.Value.ToString(Inv)));}

        internal sealed class Table
        {
            readonly string[] headers;readonly List<object[]> rows=new List<object[]>();
            internal Table(params string[] values){headers=values;}
            internal void Add(params object[] values){if(values.Length!=headers.Length)throw new InvalidOperationException("Analysis table width mismatch.");rows.Add(values);}
            internal void Save(string directory,string name)
            {
                using(var writer=new StreamWriter(FileSystemPath(System.IO.Path.Combine(directory,name)),false,new UTF8Encoding(true)))
                {writer.WriteLine(String.Join(",",headers));foreach(var row in rows)writer.WriteLine(String.Join(",",row.Select(Cell)));}
            }
            static string Cell(object value)
            {
                if(value==null)return "";string s;
                if(value is double)s=((double)value).ToString("R",Inv);
                else if(value is bool)s=(bool)value?"true":"false";
                else s=Convert.ToString(value,Inv);
                if(value is string&&s.Length>0&&(s[0]=='='||s[0]=='+'||s[0]=='-'||s[0]=='@'||s[0]=='\t'||s[0]=='\r'||s[0]=='\n'))s="'"+s;
                return "\""+s.Replace("\"","\"\"")+"\"";
            }
        }
    }
}
#endif
