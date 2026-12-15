using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace AvatarStroop.Core
{
    // A separate protocol coordinator reuses the established stimulus generators
    // and physical response codes. It never relabels legacy A/B/C/D recordings.
    // All deadlines and responses use one caller-supplied monotonic clock.
    public sealed partial class PilotSession
    {
        readonly IClock clock;
        readonly List<PilotEvent> events=new List<PilotEvent>();
        readonly List<PilotTrial> trials=new List<PilotTrial>();
        readonly List<int> pendingRetests=new List<int>();
        readonly HashSet<int> retestOffered=new HashSet<int>();
        double lastTime,countdownEnd,blockEnd,celebrationEnd,restEnd;
        double? liveValidSince;
        bool? liveEyeAvailable;
        string liveEyeReason;
        bool formalCountdown,formalRecordingWindow,retesting;
        int plannedBlockPosition,trialIndex,tutorialRound,tutorialIndex,examIndex,completedOriginals;
        long nextEvent;
        Stimulus[] cachedChunk,exam;
        uint trainingSeed,directionListSeed;
        int cachedChunkIndex=-1;
        bool DirectionTask => Task==PilotTask.SameDirection||Task==PilotTask.OppositeDirection;
        public PilotConfiguration Configuration {get;private set;}
        public PilotPhase Phase {get;private set;}
        public PilotTask Task {get{return Configuration.Tasks[TaskIndex];}}
        public PilotCondition? Condition {get;private set;}
        public int TaskIndex {get;private set;}
        public int BlockIndex {get;private set;}=-1;
        public int OriginalBlockIndex {get;private set;}=-1;
        public int BlockAttempt {get;private set;}
        public int ExamCorrect {get;private set;}
        public int ExamAttempt {get;private set;}
        public int QuestionIndex {get;private set;}
        // Preserve the original item index in recordings. Both displays count
        // only the prompts actually shown, including after a structural skip.
        public int VisibleQuestionNumber => QuestionIndex + 1 -
            (QuestionIndex > 3 && Condition == PilotCondition.NoAvatar ? 1 : 0);
        public PilotTrial CurrentTrial {get;private set;}
        public double? FormalStartTime {get;private set;}
        public double FormalElapsedSeconds {get{return FormalStartTime.HasValue?Math.Max(0,Math.Min(Configuration.BlockSeconds,Now()-FormalStartTime.Value)):0;}}
        public double CountdownRemaining {get{return Phase==PilotPhase.Countdown?Math.Max(0,countdownEnd-Now()):0;}}
        public bool IsBlockCountdown => Phase==PilotPhase.Countdown&&formalCountdown;
        public double BlockRemaining {get{return Phase==PilotPhase.Formal?Math.Max(0,blockEnd-Now()):0;}}
        public double RestRemaining {get{return Phase==PilotPhase.Rest?Math.Max(0,restEnd-Now()):0;}}
        public double CelebrationRemaining {get{return Phase==PilotPhase.Celebration?Math.Max(0,celebrationEnd-Now()):0;}}
        public bool TargetPreviewActive {get{return CurrentTrial!=null&&CurrentTrial.IsVisualSearch&&!CurrentTrial.Onset.HasValue&&Now()<CurrentTrial.PreviewEnds;}}
        public bool EyeRecordingRequested {get{return formalRecordingWindow&&Phase!=PilotPhase.Ended;}}
        public bool IsRetest {get{return retesting;}}
        public bool InterruptedRest {get;private set;}
        public ushort BlockSecondsRemaining {get{return (ushort)Math.Ceiling(BlockRemaining);}}
        public double LiveRecoveryRemaining
        {
            get
            {
                if(Condition!=PilotCondition.Live||!retesting)return 0;
                if(liveEyeAvailable!=true||!liveValidSince.HasValue)return Configuration.EyeRecoverySeconds;
                return Math.Max(0,liveValidSince.Value+Configuration.EyeRecoverySeconds-Now());
            }
        }
        public bool CanBeginBlock
        {get{return Phase==PilotPhase.BlockReady&&(Condition!=PilotCondition.Live||liveEyeAvailable==true&&LiveRecoveryRemaining<=0);}}
        int ConditionCount {get{return Configuration.SourceLibraryOnly?1:4;}}
        public bool ExamPassed {get{return Phase==PilotPhase.ExamResult&&ExamCorrect>=8;}}
        public string QuestionText {get{return Phase==PilotPhase.Questionnaire?PilotQuestionnaire.Item(QuestionIndex):null;}}
        public string EndReason {get;private set;}
        public IReadOnlyList<PilotEvent> Events {get{return new ReadOnlyCollection<PilotEvent>(events);}}
        public IReadOnlyList<PilotTrial> Trials {get{return new ReadOnlyCollection<PilotTrial>(trials);}}
        public event Action<PilotEvent> EventRecorded;

        public PilotSession(PilotConfiguration configuration,IClock clock)
        {
            if(configuration==null||clock==null||String.IsNullOrWhiteSpace(clock.ClockId))throw new ArgumentNullException("configuration/clock");
            Configuration=configuration;this.clock=clock;lastTime=clock.Now;Now();Phase=PilotPhase.Setup;
            var orders=new List<string>();var lists=new List<string>();
            foreach(var task in configuration.Tasks)
            {orders.Add(task+":"+String.Join("/",Array.ConvertAll(configuration.Conditions(task),x=>x.ToString())));
                lists.Add(task+":"+String.Join("/",configuration.ListIndices(task)));}
            Emit("session_created","task_order",String.Join("/",configuration.Tasks),"condition_orders",String.Join(";",orders),
                "list_orders",String.Join(";",lists),"seed",configuration.Seed.ToString(CultureInfo.InvariantCulture),
                "allocation_version",PilotConfiguration.AllocationVersion,"stimulus_version",PilotConfiguration.StimulusVersion,
                "presentation_version",PilotConfiguration.PresentationVersion,"tracking_frame",PilotConfiguration.TrackingFrame,
                "operator_prompt_policy",PilotConfiguration.OperatorPromptPolicy,
                "block_seconds",N(configuration.BlockSeconds),
                "countdown_seconds",N(configuration.CountdownSeconds),"minimum_rest_seconds",N(configuration.MinimumRestSeconds),
                "show_hints",B(configuration.ShowHints),"show_pad_colours",B(configuration.ShowPadColours),
                "live_eye_loss_seconds",N(configuration.LiveEyeLossSeconds),"eye_recovery_seconds",N(configuration.EyeRecoverySeconds),
                "live_eye_policy","head_forward_on_loss_v1",
                "purpose",configuration.SourceLibraryOnly?"independent_library":"within_participant_pilot",
                "allow_replacement",B(configuration.AllowReplacement),
                "retake_policy",configuration.AllowReplacement?"one_replacement_per_interrupted_block_at_task_end_original_preserved":"disabled_original_preserved",
                "questionnaire_version",PilotQuestionnaire.Version,"analysis_status","pilot_protocol_not_frozen",
                "clock_id",clock.ClockId,"rt_basis","software_presented_to_device_read_return_v2",
                "planned_ratio","colour_congruency_50_50_search_12_24_50_50_full_chunks_actual_prefix_may_differ");
        }

        public void BeginTutorial()
        {
            Require(PilotPhase.Setup,PilotPhase.TaskComplete);
            if(Phase==PilotPhase.TaskComplete)
            {
                if(TaskIndex+1>=Configuration.Tasks.Count)throw new InvalidOperationException("No remaining task.");
                TaskIndex++;plannedBlockPosition=0;completedOriginals=0;retesting=false;
                pendingRetests.Clear();retestOffered.Clear();ExamAttempt=0;tutorialRound=0;
            }
            BeginTutorialCore("initial_training");
        }
        void BeginTutorialCore(string reason)
        {
            SetRecordingWindow(false);Condition=null;OriginalBlockIndex=-1;BlockAttempt=0;CurrentTrial=null;retesting=false;
            FormalStartTime=null;tutorialRound=checked(tutorialRound+1);tutorialIndex=0;
            trainingSeed=Configuration.StimulusSeed(Task,PilotStimulusStream.Tutorial,tutorialRound);
            Move(PilotPhase.Tutorial);Emit("tutorial_started","reason",reason,"tutorial_round",I(tutorialRound),
                "stimulus_seed",trainingSeed.ToString(CultureInfo.InvariantCulture));CreateTrial("tutorial");
        }
        public void RequestExam()
        {
            Require(PilotPhase.Tutorial,PilotPhase.TutorialFeedback);
            if(CurrentTrial!=null&&CurrentTrial.Outcome=="Pending")FinishTrial("Censored",null,null,"tutorial_exit");
            Emit("tutorial_completed","tutorial_round",I(tutorialRound),"questions_answered",I(tutorialIndex+(Phase==PilotPhase.TutorialFeedback?1:0)));
            CurrentTrial=null;Move(PilotPhase.ExamReady);
        }
        public void BeginExam()
        {
            Require(PilotPhase.ExamReady);ExamAttempt=checked(ExamAttempt+1);ExamCorrect=0;examIndex=0;
            trainingSeed=Configuration.StimulusSeed(Task,PilotStimulusStream.Exam,ExamAttempt);
            if(!DirectionTask)exam=Task==PilotTask.VisualSearch?VisualSearchPlans.PracticeExam(trainingSeed,ExamAttempt):TrialPlans.PracticeExam(trainingSeed,ExamAttempt);
            formalCountdown=false;countdownEnd=Now()+Configuration.CountdownSeconds;Move(PilotPhase.Countdown);
            Emit("exam_countdown","attempt",I(ExamAttempt),"stimulus_seed",trainingSeed.ToString(CultureInfo.InvariantCulture));
        }
        public void BeginBlock()
        {
            Require(PilotPhase.BlockReady);
            if(Condition==PilotCondition.Live&&liveEyeAvailable!=true)
                throw new InvalidOperationException("Live requires current operator/participant eye readiness.");
            if(Condition==PilotCondition.Live&&retesting&&(!liveValidSince.HasValue||Now()<liveValidSince.Value+Configuration.EyeRecoverySeconds))
                throw new InvalidOperationException("Live recovery must remain stable before a replacement block.");
            formalCountdown=true;CurrentTrial=null;FormalStartTime=null;trialIndex=0;cachedChunk=null;cachedChunkIndex=-1;
            SetRecordingWindow(true);countdownEnd=Now()+Configuration.CountdownSeconds;Move(PilotPhase.Countdown);
            Emit("formal_countdown","block_seconds",N(Configuration.BlockSeconds),"list_index",I(Configuration.ListIndices(Task)[plannedBlockPosition]));
        }
        public void CancelBlockCountdown(string reason)
        {
            // The current readiness observation wins even if a delayed poll has
            // crossed the countdown deadline. Never Tick before cancelling.
            if(!IsBlockCountdown)throw new InvalidOperationException("No formal countdown is active.");
            if(String.IsNullOrWhiteSpace(reason))throw new ArgumentException("Explicit cancellation reason required.",nameof(reason));
            Emit("formal_countdown_cancelled","reason",reason,"remaining_seconds",N(CountdownRemaining));
            formalCountdown=false;countdownEnd=0;
            ResetLiveEyeState();
            // Keep this prepared attempt and its task-wide recording window.
            // Stopping native capture would revoke it for the rest of this run.
            Move(PilotPhase.BlockReady);
        }
        public void Continue()
        {
            Tick();
            switch(Phase)
            {
                case PilotPhase.TutorialFeedback:
                    tutorialIndex=checked(tutorialIndex+1);Move(PilotPhase.Tutorial);CreateTrial("tutorial");break;
                case PilotPhase.ExamResult:
                    if(ExamCorrect>=8){plannedBlockPosition=0;PrepareBlock(false);}else BeginTutorialCore("exam_below_8_of_10");break;
                case PilotPhase.Rest:
                    if(Now()<restEnd)throw new InvalidOperationException("Minimum rest is not complete.");
                    AdvanceBlock();break;
                case PilotPhase.TaskComplete:BeginTutorial();break;
                default:throw new InvalidOperationException("Continue is unavailable in "+Phase);
            }
        }
        void PrepareBlock(bool isRetest)
        {
            ResetLiveEyeState();
            retesting=isRetest;OriginalBlockIndex=TaskIndex*ConditionCount+plannedBlockPosition;BlockIndex=checked(BlockIndex+1);
            BlockAttempt=isRetest?2:1;Condition=Configuration.Conditions(Task)[plannedBlockPosition];CurrentTrial=null;
            FormalStartTime=null;Move(PilotPhase.BlockReady);
            Emit("block_prepared","list_index",I(Configuration.ListIndices(Task)[plannedBlockPosition]));
        }
        void AdvanceBlock()
        {
            if(!retesting&&completedOriginals<ConditionCount){plannedBlockPosition=completedOriginals;PrepareBlock(false);return;}
            if(pendingRetests.Count>0)
            {plannedBlockPosition=pendingRetests[0];pendingRetests.RemoveAt(0);PrepareBlock(true);return;}
            SetRecordingWindow(false);CurrentTrial=null;Condition=null;FormalStartTime=null;
            if(TaskIndex+1<Configuration.Tasks.Count){Move(PilotPhase.TaskComplete);Emit("task_completed");}
            else End("Completed");
        }
        public void Tick()
        {
            double now=Now();
            if(Phase==PilotPhase.Ended)return;
            if(Phase==PilotPhase.Countdown&&now>=countdownEnd)
            {
                if(formalCountdown)
                {
                    FormalStartTime=now;blockEnd=now+Configuration.BlockSeconds;Move(PilotPhase.Formal);
                    if(Condition==PilotCondition.Live&&liveEyeAvailable!=true)StartFallback(now);
                    Emit("formal_begin","formal_start_seconds",N(now),"deadline_seconds",N(blockEnd));CreateTrial("formal");
                }
                else{Move(PilotPhase.Exam);Emit("exam_started");CreateTrial("practice_exam");}
            }
            if(Phase==PilotPhase.Formal)
            {
                CheckSustainedLoss(Math.Min(now,blockEnd));
                // Administrative block cutoff wins over a simultaneous input or
                // per-trial timeout. Unfinished final trials are never incorrect.
                if(now>=blockEnd)
                {
                    if(CurrentTrial!=null&&CurrentTrial.IsVisualSearch&&CurrentTrial.Onset.HasValue&&
                        CurrentTrial.Onset.Value+VisualSearchTrial.TimeoutSeconds<blockEnd)
                        FinishTrial("TimedOut",false,null,"trial_timeout_before_block_deadline");
                    CompleteBlock();return;
                }
            }
            if((Phase==PilotPhase.Formal||Phase==PilotPhase.Exam)&&CurrentTrial!=null&&CurrentTrial.IsVisualSearch&&
                CurrentTrial.Onset.HasValue&&now>=CurrentTrial.Onset.Value+VisualSearchTrial.TimeoutSeconds)
            {FinishTrial("TimedOut",false,null,"trial_timeout");AfterResponse();}
            if(Phase==PilotPhase.Celebration&&now>=celebrationEnd)
            {CurrentTrial=null;QuestionIndex=0;Move(PilotPhase.Questionnaire);Emit("questionnaire_started");SkipStructuralQuestion();}
        }
        public void MarkPresented(string trialId)
        {
            Tick();Require(PilotPhase.Tutorial,PilotPhase.Exam,PilotPhase.Formal);
            if(CurrentTrial==null||CurrentTrial.Id!=trialId||CurrentTrial.Outcome!="Pending")throw new InvalidOperationException("No matching active trial.");
            if(CurrentTrial.Onset.HasValue)return;
            if(TargetPreviewActive)throw new InvalidOperationException("Search target preview is not search-array onset.");
            CurrentTrial.Onset=Now();EmitTrial("trial_presented",CurrentTrial);
        }
        public bool SubmitPad(Colour response,double? sampledAt=null)
        {
            Tick();
            if(!AcceptsResponse||CurrentTrial.IsVisualSearch||!Enum.IsDefined(typeof(Colour),response)||!ValidSample(sampledAt))return false;
            string label=CurrentTrial.Direction.HasValue?((PilotDirection)(int)response).ToString():response.ToString();
            FinishTrial("Responded",response==CurrentTrial.ExpectedPad,label,null,sampledAt);AfterResponse();return true;
        }
        bool ValidSample(double? time)
        {return !time.HasValue||time.Value>=CurrentTrial.Onset.Value&&time.Value<=Now();}
        public bool SubmitSearch(string itemId,double? sampledAt=null)
        {
            Tick();
            if(!AcceptsResponse||!CurrentTrial.IsVisualSearch||!ValidSample(sampledAt))return false;
            var layout=CurrentTrial.Stimulus.VisualSearch;
            if(layout.FindItem(itemId)==null){Emit("search_empty_selection","trial_id",CurrentTrial.Id);return false;}
            FinishTrial("Responded",itemId==layout.TargetId,itemId,null,sampledAt);AfterResponse();return true;
        }
        bool AcceptsResponse {get{return (Phase==PilotPhase.Tutorial||Phase==PilotPhase.Exam||Phase==PilotPhase.Formal)&&CurrentTrial!=null&&CurrentTrial.Onset.HasValue&&CurrentTrial.Outcome=="Pending";}}
        void AfterResponse()
        {
            if(Phase==PilotPhase.Tutorial){Move(PilotPhase.TutorialFeedback);return;}
            if(Phase==PilotPhase.Exam)
            {
                if(CurrentTrial.Correct==true)ExamCorrect++;
                examIndex++;
                if(examIndex==10){Move(PilotPhase.ExamResult);Emit("exam_result","correct_count",I(ExamCorrect),"total","10","passed",B(ExamCorrect>=8));}
                else CreateTrial("practice_exam");
                return;
            }
            trialIndex=checked(trialIndex+1);CreateTrial("formal");
        }
        void CompleteBlock()
        {
            CloseFallback(blockEnd,"block_end");
            if(CurrentTrial!=null&&CurrentTrial.Outcome=="Pending")FinishTrial("Censored",null,null,"fixed_duration_cutoff");
            Emit("block_completed","formal_start_seconds",N(FormalStartTime.Value),"deadline_seconds",N(blockEnd),
                "actual_completion_poll_seconds",N(Now()),"duration_seconds",N(Configuration.BlockSeconds));
            if(!retesting)completedOriginals++;
            celebrationEnd=Now()+6;Move(PilotPhase.Celebration);
        }
        public void InterruptBlock(string reason)
        {
            if(Phase!=PilotPhase.Formal&&!IsBlockCountdown)throw new InvalidOperationException("No active formal block.");
            if(String.IsNullOrWhiteSpace(reason))throw new ArgumentException("Explicit interruption reason required.");
            CloseFallback(Math.Min(Now(),blockEnd),"block_interrupted");
            if(CurrentTrial!=null&&CurrentTrial.Outcome=="Pending")FinishTrial("Interrupted",null,null,reason);
            Emit("block_interrupted","reason",reason,"original_retained","true");
            if(!retesting)
            {
                completedOriginals++;
                if(Configuration.AllowReplacement&&retestOffered.Add(plannedBlockPosition)){pendingRetests.Add(plannedBlockPosition);Emit("replacement_queued","replacement_at","task_end");}
            }
            CurrentTrial=null;restEnd=Now()+Configuration.MinimumRestSeconds;Move(PilotPhase.Rest);
        }
        public void SubmitRating(int? value,string missingReason=null)
        {
            Require(PilotPhase.Questionnaire);
            if(value.HasValue)
            {if(value<1||value>5||missingReason!=null)throw new ArgumentException("Ratings are 1 through 5.");}
            else if(QuestionIndex!=3||Condition==PilotCondition.NoAvatar||missingReason!="CannotJudge")
                throw new ArgumentException("Only the responsiveness item permits an explicit CannotJudge response.");
            Emit("rating","questionnaire_version",PilotQuestionnaire.Version,"item",PilotQuestionnaire.Id(QuestionIndex),
                "item_index",I(QuestionIndex),"value",value.HasValue?I(value.Value):"","missing_reason",missingReason??"");
            QuestionIndex++;SkipStructuralQuestion();
        }
        void SkipStructuralQuestion()
        {
            if(QuestionIndex==3&&Condition==PilotCondition.NoAvatar)
            {Emit("rating","questionnaire_version",PilotQuestionnaire.Version,"item","contingency","item_index","3","value","","missing_reason","NotApplicableNoAvatar");QuestionIndex++;}
            if(QuestionIndex>=PilotQuestionnaire.Count)
            {
                Emit("questionnaire_completed");
                if(completedOriginals==ConditionCount&&pendingRetests.Count==0&&TaskIndex+1==Configuration.Tasks.Count)
                {SetRecordingWindow(false);End("Completed");}
                else{restEnd=Now()+Configuration.MinimumRestSeconds;Move(PilotPhase.Rest);}
            }
        }
        public void Withdraw()
        {
            if(Phase==PilotPhase.Ended)return;
            if(CurrentTrial!=null&&CurrentTrial.Outcome=="Pending")FinishTrial("Interrupted",null,null,"participant_withdrawal");
            End("Withdrawn");
        }
        public void TechnicalEnd(string reason)
        {
            if(String.IsNullOrWhiteSpace(reason))throw new ArgumentException("Explicit reason required.");
            if(Phase==PilotPhase.Ended)return;
            if(CurrentTrial!=null&&CurrentTrial.Outcome=="Pending")FinishTrial("Interrupted",null,null,reason);
            Emit("technical_fault","reason",reason);End("TechnicalEnd");
        }
        void End(string reason)
        {
            CloseFallback(Math.Min(Now(),blockEnd),"session_end");
            SetRecordingWindow(false);EndReason=reason;Move(PilotPhase.Ended);
            int completeOriginals=0,interruptedOriginals=0,completeReplacements=0;
            foreach(var e in events)
            {
                if(e.Kind=="block_completed")
                {if(e.Fields["is_retest"]=="true")completeReplacements++;else completeOriginals++;}
                if(e.Kind=="block_interrupted"&&e.Fields["is_retest"]=="false")interruptedOriginals++;
            }
            Emit("session_end","reason",reason,"complete_original_blocks",I(completeOriginals),
                "interrupted_original_blocks",I(interruptedOriginals),"complete_replacement_blocks",I(completeReplacements),
                "all_original_blocks_completed",B(completeOriginals==Configuration.Tasks.Count*ConditionCount),
                "completion_scope","flow_completion_is_not_data_quality_acceptance");
        }
        void SetRecordingWindow(bool value)
        {if(formalRecordingWindow==value)return;formalRecordingWindow=value;Emit("eye_recording_window","open",B(value));}

        void PrepareChunk(int chunk)
        {
            if(cachedChunkIndex==chunk)return;
            int list=Configuration.ListIndices(Task)[plannedBlockPosition];
            var stream=retesting?PilotStimulusStream.Replacement:PilotStimulusStream.Original;
            uint seed=Configuration.StimulusSeed(Task,stream,chunk);
            if(DirectionTask)directionListSeed=TrialPlans.MainListSeed(seed,list);
            else cachedChunk=Task==PilotTask.VisualSearch?VisualSearchPlans.MainList(seed,list):TrialPlans.MainList(seed,list);
            cachedChunkIndex=chunk;
            Emit("stimulus_chunk","chunk_index",I(chunk),"chunk_seed",seed.ToString(CultureInfo.InvariantCulture),
                "list_index",I(list),"planned_items","24");
        }
        static PilotDirection DirectionAt(uint seed,int index)
        {
            // Every group uses a separate permutation of the four quadrants.
            var bank=TrialPlans.Practice(PilotConfiguration.Substream(seed,(uint)(index/4)),1);
            var unique=new List<Colour>(4);
            foreach(var item in bank)if(!unique.Contains(item.Ink))unique.Add(item.Ink);
            return (PilotDirection)(int)unique[index%4];
        }
        void CreateTrial(string stage)
        {
            int index=stage=="formal"?trialIndex:stage=="tutorial"?tutorialIndex:examIndex;
            Stimulus stimulus=null;PilotDirection? direction=null;
            if(stage=="formal")PrepareChunk(index/24);
            if(DirectionTask)direction=stage=="formal"?DirectionAt(directionListSeed,index%24):DirectionAt(trainingSeed,index);
            else if(stage=="tutorial")stimulus=Task==PilotTask.VisualSearch?VisualSearchPlans.Tutorial(trainingSeed,tutorialRound,index):TrialPlans.Tutorial(trainingSeed,tutorialRound,index);
            else if(stage=="practice_exam")stimulus=exam[index];
            else stimulus=cachedChunk[index%24];
            Colour? expected=direction.HasValue?(Colour?)(Colour)(((int)direction.Value+(Task==PilotTask.OppositeDirection?2:0))%4):
                stimulus.IsVisualSearch?null:(Colour?)(Task==PilotTask.WordMeaning?stimulus.Word:stimulus.Ink);
            string expectedText=direction.HasValue?((PilotDirection)(int)expected.Value).ToString():stimulus.IsVisualSearch?stimulus.VisualSearch.TargetLabel:expected.Value.ToString();
            string scope=stage=="formal"?"b"+BlockIndex:stage=="tutorial"?"tutorial"+tutorialRound:"exam"+ExamAttempt;
            CurrentTrial=new PilotTrial {Id=Configuration.SessionId+"/t"+TaskIndex+"/"+scope+"/"+index,Index=index,LearningStage=stage,
                Stimulus=stimulus,Direction=direction,ExpectedPad=expected,ExpectedAnswer=expectedText,Outcome="Pending",
                PreviewEnds=Now()+(stimulus!=null&&stimulus.IsVisualSearch?VisualSearchTrial.TargetPreviewSeconds:0)};
            trials.Add(CurrentTrial);EmitTrial("trial_planned",CurrentTrial);
        }
        void FinishTrial(string outcome,bool? correct,string response,string reason,double? sampledAt=null)
        {
            var trial=CurrentTrial;trial.Outcome=outcome;trial.Correct=correct;trial.Response=response;
            trial.ResponseTime=outcome=="Responded"?sampledAt??Now():(double?)null;
            EmitTrial("trial_ended",trial,"reason",reason??"","censored",B(outcome=="Censored"));
        }
        void EmitTrial(string kind,PilotTrial trial,params string[] extra)
        {
            var f=new List<string>{"trial_id",trial.Id,"trial_index",I(trial.Index),"learning_stage",trial.LearningStage,
                "outcome",trial.Outcome,"correct",trial.Correct.HasValue?B(trial.Correct.Value):"","response",trial.Response??"",
                "onset_seconds",trial.Onset.HasValue?N(trial.Onset.Value):"","response_seconds",trial.ResponseTime.HasValue?N(trial.ResponseTime.Value):"",
                "rt_seconds",trial.ReactionSeconds.HasValue?N(trial.ReactionSeconds.Value):"","expected_answer",trial.ExpectedAnswer};
            if(trial.Direction.HasValue)f.AddRange(new[]{"direction",trial.Direction.Value.ToString(),"expected_pad",((PilotDirection)(int)trial.ExpectedPad.Value).ToString(),"stimulus_key",trial.Direction.Value.ToString()});
            else if(trial.IsVisualSearch)f.AddRange(new[]{"visual_search_layout",trial.Stimulus.VisualSearch.Serialize(),"set_size",I(trial.Stimulus.VisualSearch.SetSize),
                "target_id",trial.Stimulus.VisualSearch.TargetId,"stimulus_key",trial.Stimulus.Key});
            else f.AddRange(new[]{"word",trial.Stimulus.Word.ToString(),"ink",trial.Stimulus.Ink.ToString(),"congruent",B(trial.Stimulus.Congruent),"stimulus_key",trial.Stimulus.Key});
            f.AddRange(extra);Emit(kind,f.ToArray());
        }
        void Move(PilotPhase phase)
        {
            var previous=Phase;
            InterruptedRest=phase==PilotPhase.Rest&&(previous==PilotPhase.Formal||previous==PilotPhase.Countdown);
            Phase=phase;
            Emit("phase_changed","previous_phase",previous.ToString());
        }
        void Emit(string kind,params string[] pairs)
        {
            var f=new Dictionary<string,string>{
                {"schema",PilotConfiguration.Version},{"participant_id",Configuration.ParticipantId},{"session_id",Configuration.SessionId},
                {"enrollment_slot",I(Configuration.EnrollmentSlot)},{"task",Task.ToString()},{"task_index",I(TaskIndex)},
                {"purpose",Configuration.SourceLibraryOnly?"independent_library":"within_participant_pilot"},
                {"phase",Phase.ToString()},{"condition",Condition.HasValue?Condition.Value.ToString():""},
                {"block_index",I(Condition.HasValue?BlockIndex:-1)},{"original_block_index",I(OriginalBlockIndex)},{"block_attempt",I(BlockAttempt)},
                {"is_retest",B(retesting)},{"exam_attempt",I(ExamAttempt)}};
            for(int i=0;i<pairs.Length;i+=2)f[pairs[i]]=pairs[i+1];
            if(Condition==PilotCondition.Live&&(kind=="block_completed"||kind=="block_interrupted"||kind=="session_end"))
                WriteLiveEyeSummary(f);
            var e=new PilotEvent(++nextEvent,Now(),kind,f);events.Add(e);if(EventRecorded!=null)EventRecorded(e);
        }
        double Now()
        {
            double value=clock.Now;
            if(!PilotConfiguration.Finite(value)||value<0||value<lastTime)throw new InvalidOperationException("Monotonic clock moved backwards or became invalid.");
            lastTime=value;return value;
        }
        void Require(params PilotPhase[] phases){foreach(var phase in phases)if(Phase==phase)return;throw new InvalidOperationException("Operation unavailable in "+Phase);}
        static string N(double value){return value.ToString("R",CultureInfo.InvariantCulture);}
        static string I(int value){return value.ToString(CultureInfo.InvariantCulture);}
        static string B(bool value){return value?"true":"false";}
    }
}
