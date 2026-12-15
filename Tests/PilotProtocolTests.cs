using System;
using System.Collections.Generic;
using System.Linq;
using AvatarStroop.Core;

namespace AvatarStroop.Tests
{
    public static class PilotProtocolTests
    {
        static PilotSession New(ManualClock clock,PilotTask task=PilotTask.InkColour,double duration=10,int slot=0,bool library=false,bool replacement=true)
        {return new PilotSession(new PilotConfiguration("P001",slot,new[]{task},blockSeconds:duration,sessionId:"pilot-test",sourceLibraryOnly:library,allowReplacement:replacement),clock);}
        static void Present(PilotSession session,ManualClock clock)
        {if(session.TargetPreviewActive)clock.Advance(VisualSearchTrial.TargetPreviewSeconds);session.MarkPresented(session.CurrentTrial.Id);}
        static void Answer(PilotSession session,ManualClock clock,bool correct=true)
        {
            Present(session,clock);clock.Advance(.1);var trial=session.CurrentTrial;
            if(trial.IsVisualSearch)
            {var layout=trial.Stimulus.VisualSearch;session.SubmitSearch(correct?layout.TargetId:layout.Items.First(x=>x.Id!=layout.TargetId).Id);}
            else session.SubmitPad(correct?trial.ExpectedPad.Value:(Colour)(((int)trial.ExpectedPad.Value+1)%4));
        }
        static void Exam(PilotSession session,ManualClock clock,int correct=10)
        {
            if(session.Phase==PilotPhase.Setup)session.BeginTutorial();
            session.RequestExam();session.BeginExam();clock.Advance(5);session.Tick();
            for(int i=0;i<10;i++)Answer(session,clock,i<correct);
        }
        static void Ready(PilotSession session,ManualClock clock)
        {Exam(session,clock);session.Continue();session.SetLiveEyeAvailability(true);}
        static void Formal(PilotSession session,ManualClock clock)
        {
            if(session.Condition==PilotCondition.Live)
            {
                session.SetLiveEyeAvailability(true);
                clock.Advance(session.LiveRecoveryRemaining);
            }
            session.BeginBlock();clock.Advance(5);session.Tick();
        }
        static void Ratings(PilotSession session,ManualClock clock)
        {clock.Advance(6);session.Tick();while(session.Phase==PilotPhase.Questionnaire)session.SubmitRating(3);}
        static void Finish(PilotSession session,ManualClock clock)
        {clock.Advance(session.Configuration.BlockSeconds);session.Tick();Ratings(session,clock);}
        static int SlotFor(PilotCondition condition)
        {for(int i=0;i<4;i++)if(new PilotConfiguration("P001",i,new[]{PilotTask.InkColour}).Conditions(PilotTask.InkColour)[0]==condition)return i;throw new Exception();}
        static string TrialOrder(IEnumerable<PilotTrial> trials)
        {
            // Compare actual stimuli, not their labels or seeds. The old search
            // collision reused every target position while flipping set sizes.
            return String.Join(",",trials.Select(t=>t.Direction.HasValue?t.Direction.Value.ToString():
                t.IsVisualSearch?t.Stimulus.VisualSearch.TargetId:t.Stimulus.Key));
        }
        public static void Register(TestSuite suite)
        {
            suite.Run("Pilot validates selected task set and minimum rest",()=>{
                Check.Throws<ArgumentException>(()=>new PilotConfiguration("name",0,new[]{PilotTask.InkColour}));
                Check.Throws<ArgumentException>(()=>new PilotConfiguration("P001",0,new[]{PilotTask.InkColour,PilotTask.InkColour}));
                Check.Throws<ArgumentException>(()=>new PilotConfiguration("P001",0,new PilotTask[0]));
                Check.Throws<ArgumentOutOfRangeException>(()=>new PilotConfiguration("P001",0,new[]{PilotTask.InkColour},minimumRestSeconds:29));
                Check.Throws<ArgumentOutOfRangeException>(()=>new PilotConfiguration("P001",0,new[]{PilotTask.InkColour},blockSeconds:Double.NaN));
            });
            suite.Run("Pilot condition and list allocation reuses frozen Williams enrollment",()=>{
                var position=new int[4,4];var conditionList=new int[4,4];
                for(int slot=0;slot<16;slot++)
                {
                    var c=new PilotConfiguration("P001",slot,new[]{PilotTask.InkColour});var order=c.Conditions(PilotTask.InkColour);var lists=c.ListIndices(PilotTask.InkColour);
                    Check.Equal(4,order.Distinct().Count());Check.Equal(4,lists.Distinct().Count());
                    for(int p=0;p<4;p++){position[(int)order[p],p]++;conditionList[(int)order[p],lists[p]]++;}
                }
                for(int a=0;a<4;a++)for(int b=0;b<4;b++){Check.Equal(4,position[a,b]);Check.Equal(4,conditionList[a,b]);}
            });
            suite.Run("Pilot selected five-task order balances positions and does not depend on selection click order",()=>{
                var tasks=(PilotTask[])Enum.GetValues(typeof(PilotTask));var positions=new int[5,5];
                for(int slot=0;slot<10;slot++)
                {
                    var first=new PilotConfiguration("P001",slot,tasks);var second=new PilotConfiguration("P001",slot,tasks.Reverse());
                    Check.Equal(String.Join(",",first.Tasks),String.Join(",",second.Tasks));
                    for(int p=0;p<5;p++)positions[(int)first.Tasks[p],p]++;
                }
                for(int a=0;a<5;a++)for(int b=0;b<5;b++)Check.Equal(2,positions[a,b]);
            });
            suite.Run("Pilot streams separate tasks, lists and chunks and travel with the allocated list",()=>{
                var orders=new Dictionary<string,string>();
                foreach(PilotTask task in Enum.GetValues(typeof(PilotTask)))
                foreach(int slot in new[]{0,1})
                {
                    var clock=new ManualClock();var s=New(clock,task,120,slot);Ready(s,clock);
                    Check.Equal("contingency-stimuli-v2",s.Events.First().Fields["stimulus_version"]);
                    for(int b=0;b<4;b++)
                    {
                        int list=s.Configuration.ListIndices(task)[b];
                        s.SetLiveEyeAvailability(true);Formal(s,clock);
                        for(int i=0;i<47;i++)Answer(s,clock);
                        var block=s.Trials.Skip(s.Trials.Count-48).ToArray();
                        var chunks=s.Events.Where(e=>e.Kind=="stimulus_chunk"&&e.Fields["block_index"]==b.ToString()).ToArray();
                        Check.Equal(2,chunks.Length);
                        for(int chunk=0;chunk<2;chunk++)
                        {
                            Check.Equal(list.ToString(),chunks[chunk].Fields["list_index"]);
                            var plan=block.Skip(chunk*24).Take(24).ToArray();
                            string key=task+"/"+list+"/"+chunk,order=TrialOrder(plan);
                            if(slot==0)
                            {
                                Check.True(!orders.ContainsValue(order),"Repeated plan "+key);orders.Add(key,order);
                            }
                            else Check.Equal(orders[key],order,"List changed with slot "+key);
                            if(plan[0].Direction.HasValue)
                                for(int g=0;g<6;g++)Check.Equal(4,plan.Skip(g*4).Take(4).Select(t=>t.Direction).Distinct().Count());
                            else if(plan[0].IsVisualSearch)Check.Equal(12,plan.Count(t=>t.Stimulus.VisualSearch.SetSize==12));
                            else Check.Equal(12,plan.Count(t=>t.Stimulus.Congruent));
                        }
                        Finish(s,clock);
                        if(b<3){clock.Advance(30);s.Continue();}
                    }
                }
            });
            suite.Run("Pilot direction training, exam retries, formal lists and replacement use different streams",()=>{
                foreach(var task in new[]{PilotTask.SameDirection,PilotTask.OppositeDirection})
                {
                    var clock=new ManualClock();var s=New(clock,task,120);s.BeginTutorial();
                    var orders=new HashSet<string>();
                    for(int round=1;round<=2;round++)
                    {
                        for(int i=0;i<10;i++){Answer(s,clock);if(i<9)s.Continue();}
                        Check.True(orders.Add(TrialOrder(s.Trials.Skip(s.Trials.Count-10))));
                        Exam(s,clock,round==1?7:10);
                        Check.True(orders.Add(TrialOrder(s.Trials.Skip(s.Trials.Count-10))));s.Continue();
                    }
                    Check.Equal(4,s.Events.Where(e=>e.Kind=="exam_countdown"||e.Kind=="tutorial_started")
                        .Select(e=>e.Fields["stimulus_seed"]).Distinct().Count());
                    for(int b=0;b<5;b++)
                    {
                        if(b>0){clock.Advance(30);s.Continue();}
                        s.SetLiveEyeAvailability(true);clock.Advance(s.LiveRecoveryRemaining);
                        Check.Equal(b==4,s.IsRetest);Formal(s,clock);
                        for(int i=0;i<9;i++)Answer(s,clock);
                        Check.True(orders.Add(TrialOrder(s.Trials.Skip(s.Trials.Count-10))),"Repeated direction prefix "+task+" block "+b);
                        if(b==0)s.InterruptBlock("test_fault");else Finish(s,clock);
                    }
                    var chunks=s.Events.Where(e=>e.Kind=="stimulus_chunk").ToArray();
                    Check.Equal(chunks[0].Fields["list_index"],chunks[4].Fields["list_index"]);
                    Check.True(chunks[0].Fields["chunk_seed"]!=chunks[4].Fields["chunk_seed"]);
                }
            });
            suite.Run("Pilot tutorial feedback retains correct answer and never opens eye recording",()=>{
                var clock=new ManualClock();var s=New(clock);s.BeginTutorial();Answer(s,clock,false);
                Check.Equal(PilotPhase.TutorialFeedback,s.Phase);Check.Equal(false,s.CurrentTrial.Correct);Check.True(s.CurrentTrial.ExpectedAnswer.Length>0);
                Check.True(!s.EyeRecordingRequested);string previous=s.CurrentTrial.Id;s.Continue();Check.True(s.CurrentTrial.Id!=previous);Check.Equal(PilotPhase.Tutorial,s.Phase);
                s.RequestExam();Check.Equal(PilotPhase.ExamReady,s.Phase);Check.True(!s.EyeRecordingRequested);
            });
            suite.Run("Pilot examination counts exactly ten and supports unlimited retries",()=>{
                var clock=new ManualClock();var s=New(clock);
                for(int attempt=1;attempt<=3;attempt++)
                {
                    Exam(s,clock,attempt==3?8:7);Check.Equal(PilotPhase.ExamResult,s.Phase);Check.Equal(attempt,s.ExamAttempt);
                    Check.Equal(attempt==3,s.ExamPassed);Check.True(!s.EyeRecordingRequested);s.Continue();
                    Check.Equal(attempt==3?PilotPhase.BlockReady:PilotPhase.Tutorial,s.Phase);
                }
                Check.Equal(30,s.Trials.Count(x=>x.LearningStage=="practice_exam"));
            });
            suite.Run("Pilot exam countdown and software onset gate reaction time",()=>{
                var clock=new ManualClock();var s=New(clock);s.BeginTutorial();s.RequestExam();s.BeginExam();
                clock.Advance(4.99);s.Tick();Check.Equal(PilotPhase.Countdown,s.Phase);Check.True(!s.SubmitPad(Colour.Red));
                clock.Advance(.01);s.Tick();Check.Equal(PilotPhase.Exam,s.Phase);Check.True(!s.SubmitPad(Colour.Red));
                clock.Advance(2);s.MarkPresented(s.CurrentTrial.Id);var trial=s.CurrentTrial;clock.Advance(.42);s.SubmitPad(trial.ExpectedPad.Value);
                Check.Near(.42,trial.ReactionSeconds.Value);
            });
            suite.Run("Pilot formal countdown cancellation cannot affect the exam or an active trial",()=>{
                var clock=new ManualClock();var s=New(clock);s.BeginTutorial();s.RequestExam();s.BeginExam();
                Check.True(!s.IsBlockCountdown&&!s.EyeRecordingRequested);
                Check.Throws<InvalidOperationException>(()=>s.CancelBlockCountdown("headset_lost"));
                clock.Advance(5);s.Tick();
                for(int i=0;i<10;i++)Answer(s,clock);
                s.Continue();s.SetLiveEyeAvailability(true);s.BeginBlock();
                Check.True(s.IsBlockCountdown);
                Check.Throws<ArgumentException>(()=>s.CancelBlockCountdown(" "));
                clock.Advance(5);s.Tick();var trial=s.CurrentTrial;
                Check.True(!s.IsBlockCountdown);
                Check.Throws<InvalidOperationException>(()=>s.CancelBlockCountdown("headset_lost"));
                Check.Equal(PilotPhase.Formal,s.Phase);Check.True(trial==s.CurrentTrial);
                Check.True(!s.Events.Any(e=>e.Kind=="formal_countdown_cancelled"));
            });
            suite.Run("Pilot readiness loss before a late tick retries the same block with a fresh five seconds",()=>{
                foreach(PilotCondition condition in Enum.GetValues(typeof(PilotCondition)))
                {
                    var clock=new ManualClock();var s=New(clock,slot:SlotFor(condition));Ready(s,clock);
                    s.BeginBlock();clock.Advance(5.5);s.CancelBlockCountdown("headset_lost");
                    clock.Advance(20);s.Tick();
                    Check.Equal(PilotPhase.BlockReady,s.Phase);Check.True(!s.IsBlockCountdown&&s.EyeRecordingRequested);
                    Check.True(!s.FormalStartTime.HasValue&&s.CurrentTrial==null);
                    Check.Equal(0,s.BlockIndex);Check.Equal(1,s.BlockAttempt);Check.Equal(condition,s.Condition.Value);
                    if(condition==PilotCondition.Live)Check.True(!s.CanBeginBlock);
                    var cancel=s.Events.Single(e=>e.Kind=="formal_countdown_cancelled");
                    Check.Equal("headset_lost",cancel.Fields["reason"]);Check.Equal("Countdown",cancel.Fields["phase"]);
                    Check.Equal("0",cancel.Fields["remaining_seconds"]);
                    Check.True(!s.Events.Any(e=>e.Kind=="formal_begin"||e.Kind=="block_interrupted"||e.Kind=="replacement_queued"));
                    s.SetLiveEyeAvailability(true);s.BeginBlock();Check.Near(5,s.CountdownRemaining);
                    clock.Advance(4.5);s.Tick();Check.True(s.IsBlockCountdown);
                    clock.Advance(.5);s.Tick();Check.Equal(PilotPhase.Formal,s.Phase);
                    Check.Near(clock.Now,s.FormalStartTime.Value);Check.Near(s.Configuration.BlockSeconds,s.BlockRemaining);
                    Check.Equal(1,s.Trials.Count(t=>t.LearningStage=="formal"));
                    Check.Equal(1,s.Events.Count(e=>e.Kind=="block_prepared"));
                    Check.Equal(1,s.Events.Count(e=>e.Kind=="formal_begin"));
                    Check.Equal(1,s.Events.Count(e=>e.Kind=="eye_recording_window"));
                    var starts=s.Events.Where(e=>e.Kind=="formal_countdown").ToArray();
                    Check.Equal(2,starts.Length);Check.Equal(starts[0].Fields["list_index"],starts[1].Fields["list_index"]);
                }
            });
            suite.Run("Pilot cancelled replacement countdown requires new Live recovery and retains one replacement",()=>{
                var clock=new ManualClock();var s=New(clock,library:true);Ready(s,clock);Formal(s,clock);
                s.InterruptBlock("original_fault");clock.Advance(30);s.Continue();
                s.SetLiveEyeAvailability(true);clock.Advance(s.LiveRecoveryRemaining);s.BeginBlock();
                clock.Advance(1);s.CancelBlockCountdown("operator_pose_unavailable");
                Check.True(s.IsRetest&&!s.CanBeginBlock);Check.Equal(1,s.BlockIndex);Check.Equal(2,s.BlockAttempt);
                s.SetLiveEyeAvailability(true);Check.Near(3,s.LiveRecoveryRemaining);
                Check.Throws<InvalidOperationException>(()=>s.BeginBlock());
                Formal(s,clock);Finish(s,clock);Check.Equal(PilotPhase.Ended,s.Phase);Check.True(!s.EyeRecordingRequested);
                Check.Equal(1,s.Events.Count(e=>e.Kind=="replacement_queued"));
                Check.Equal(1,s.Events.Count(e=>e.Kind=="block_interrupted"));
                Check.Equal("1",s.Events.Last().Fields["complete_replacement_blocks"]);
            });
            suite.Run("Pilot formal deadline censors last trial before coincident response",()=>{
                var clock=new ManualClock();var s=New(clock);Ready(s,clock);Formal(s,clock);Present(s,clock);var trial=s.CurrentTrial;
                clock.Advance(10);Check.True(!s.SubmitPad(trial.ExpectedPad.Value));Check.Equal(PilotPhase.Celebration,s.Phase);
                Check.Equal("Censored",trial.Outcome);Check.True(!trial.Correct.HasValue);Check.True(!trial.ReactionSeconds.HasValue);
                Check.Equal(1,s.Trials.Count(x=>x.LearningStage=="formal"));
            });
            suite.Run("Pilot deadline uses fixed block wall time across trials",()=>{
                var clock=new ManualClock();var s=New(clock,duration:12);Ready(s,clock);Formal(s,clock);double started=s.FormalStartTime.Value;
                Answer(s,clock);clock.Advance(11.9);s.Tick();Check.Equal(PilotPhase.Celebration,s.Phase);
                Check.Near(12,s.FormalElapsedSeconds);Check.Near(started+12,Double.Parse(s.Events.Last(x=>x.Kind=="block_completed").Fields["deadline_seconds"],System.Globalization.CultureInfo.InvariantCulture));
            });
            suite.Run("Pilot colour main streams preserve 50:50 composition for each planned chunk",()=>{
                foreach(var task in new[]{PilotTask.InkColour,PilotTask.WordMeaning})
                {
                    var clock=new ManualClock();var s=New(clock,task,120);Ready(s,clock);Formal(s,clock);
                    for(int i=0;i<48;i++)Answer(s,clock);
                    var trials=s.Trials.Where(x=>x.LearningStage=="formal").Take(48).ToArray();
                    Check.Equal(24,trials.Count(x=>x.Stimulus.Congruent));
                    foreach(var trial in trials)Check.Equal(task==PilotTask.WordMeaning?trial.Stimulus.Word:trial.Stimulus.Ink,trial.ExpectedPad.Value);
                }
            });
            suite.Run("Pilot direction tasks balance four quadrants and preserve opposite rule",()=>{
                foreach(var task in new[]{PilotTask.SameDirection,PilotTask.OppositeDirection})
                {
                    var clock=new ManualClock();var s=New(clock,task,120);Ready(s,clock);Formal(s,clock);
                    for(int i=0;i<24;i++)Answer(s,clock);
                    var trials=s.Trials.Where(x=>x.LearningStage=="formal").Take(24).ToArray();
                    for(int d=0;d<4;d++)Check.Equal(6,trials.Count(x=>(int)x.Direction.Value==d));
                    foreach(var trial in trials){Check.True(trial.Stimulus==null);Check.Equal(((int)trial.Direction.Value+(task==PilotTask.OppositeDirection?2:0))%4,(int)trial.ExpectedPad.Value);}
                }
            });
            suite.Run("Pilot search reuses 12 and 24 layouts and array onset follows preview",()=>{
                var clock=new ManualClock();var s=New(clock,PilotTask.VisualSearch,120);Ready(s,clock);Formal(s,clock);
                Check.True(s.TargetPreviewActive);Check.Throws<InvalidOperationException>(()=>s.MarkPresented(s.CurrentTrial.Id));
                for(int i=0;i<24;i++)Answer(s,clock);
                var trials=s.Trials.Where(x=>x.LearningStage=="formal").Take(24).ToArray();Check.Equal(12,trials.Count(x=>x.Stimulus.VisualSearch.SetSize==12));
                Check.Equal(12,trials.Count(x=>x.Stimulus.VisualSearch.SetSize==24));Check.True(trials.All(x=>x.Correct==true));
            });
            suite.Run("Pilot search empty ray is not a response and thirty-second timeout is incorrect",()=>{
                var clock=new ManualClock();var s=New(clock,PilotTask.VisualSearch,120);Ready(s,clock);Formal(s,clock);Present(s,clock);var trial=s.CurrentTrial;
                Check.True(!s.SubmitSearch("not-an-item"));Check.Equal("Pending",trial.Outcome);clock.Advance(30);s.Tick();
                Check.Equal("TimedOut",trial.Outcome);Check.Equal(false,trial.Correct);Check.True(!trial.ReactionSeconds.HasValue);
            });
            suite.Run("Pilot rating screens count only the questions actually presented",()=>{
                foreach(var condition in new[]{PilotCondition.NoAvatar, PilotCondition.Live})
                {
                    var clock=new ManualClock();
                    var s=New(clock,slot:SlotFor(condition));
                    Ready(s,clock);Formal(s,clock);
                    clock.Advance(s.Configuration.BlockSeconds);s.Tick();clock.Advance(6);s.Tick();
                    int seen=0;
                    while(s.Phase==PilotPhase.Questionnaire)
                    {
                        Check.Equal(++seen,s.VisibleQuestionNumber);
                        s.SubmitRating(3);
                    }
                    Check.Equal(condition==PilotCondition.NoAvatar?5:6,seen);
                }
            });
            suite.Run("Pilot no-avatar responsiveness is structural N/A and cannot become zero",()=>{
                var clock=new ManualClock();var s=New(clock,slot:SlotFor(PilotCondition.NoAvatar));Ready(s,clock);Formal(s,clock);Finish(s,clock);
                var rating=s.Events.Single(x=>x.Kind=="rating"&&x.Fields["item"]=="contingency");
                Check.Equal("",rating.Fields["value"]);Check.Equal("NotApplicableNoAvatar",rating.Fields["missing_reason"]);
                Check.Equal(6,s.Events.Count(x=>x.Kind=="rating"));
            });
            suite.Run("Pilot minimum rest requires explicit continue after thirty seconds",()=>{
                var clock=new ManualClock();var s=New(clock);Ready(s,clock);Formal(s,clock);Finish(s,clock);
                Check.Equal(PilotPhase.Rest,s.Phase);Check.Throws<InvalidOperationException>(()=>s.Continue());clock.Advance(30);s.Tick();
                Check.Equal(PilotPhase.Rest,s.Phase);s.Continue();Check.Equal(PilotPhase.BlockReady,s.Phase);Check.Equal(1,s.BlockIndex);
            });
            suite.Run("Pilot four original blocks end with all questionnaire records",()=>{
                var clock=new ManualClock();var s=New(clock);Ready(s,clock);
                for(int i=0;i<4;i++){Formal(s,clock);Finish(s,clock);if(i<3){clock.Advance(30);s.Continue();}}
                Check.Equal(PilotPhase.Ended,s.Phase);Check.Equal("Completed",s.EndReason);Check.True(!s.EyeRecordingRequested);
                Check.Equal(4,s.Events.Count(x=>x.Kind=="block_completed"));Check.Equal(24,s.Events.Count(x=>x.Kind=="rating"));
            });
            suite.Run("Pilot interrupted original is preserved and replacement waits until task end",()=>{
                var clock=new ManualClock();var s=New(clock);Ready(s,clock);Formal(s,clock);Present(s,clock);s.InterruptBlock("test_fault");
                Check.Equal("Interrupted",s.CurrentTrial==null?s.Trials.Last().Outcome:s.CurrentTrial.Outcome);
                for(int i=1;i<4;i++){clock.Advance(30);s.Continue();Check.True(!s.IsRetest);Formal(s,clock);Finish(s,clock);}
                clock.Advance(30);s.Continue();Check.True(s.IsRetest);Check.Equal(0,s.OriginalBlockIndex);Check.Equal(2,s.BlockAttempt);
                Formal(s,clock);s.InterruptBlock("second_fault");clock.Advance(30);s.Continue();
                Check.Equal(PilotPhase.Ended,s.Phase);Check.Equal(2,s.Events.Count(x=>x.Kind=="block_interrupted"));Check.Equal(1,s.Events.Count(x=>x.Kind=="replacement_queued"));
            });
            suite.Run("Pilot replacement can be explicitly disabled without erasing original failure",()=>{
                var clock=new ManualClock();var s=New(clock,library:true,replacement:false);Ready(s,clock);Formal(s,clock);s.InterruptBlock("test_fault");
                clock.Advance(30);s.Continue();Check.Equal(PilotPhase.Ended,s.Phase);Check.Equal(0,s.Events.Count(x=>x.Kind=="replacement_queued"));
                Check.Equal(1,s.Events.Count(x=>x.Kind=="block_interrupted"));
            });
            suite.Run("Pilot source library sessions are Live-only and labeled independently",()=>{
                var clock=new ManualClock();var s=New(clock,library:true);Ready(s,clock);Check.Equal(PilotCondition.Live,s.Condition.Value);
                Formal(s,clock);Finish(s,clock);Check.Equal(PilotPhase.Ended,s.Phase);Check.Equal(1,s.Events.Count(x=>x.Kind=="block_completed"));
                Check.True(s.Events.All(x=>x.Fields["purpose"]=="independent_library"));
            });
            suite.Run("Live blink and longer dropout keep answers, flag separately and never trigger a retest",()=>{
                var clock=new ManualClock();var s=New(clock,slot:SlotFor(PilotCondition.Live));Ready(s,clock);Formal(s,clock);
                s.SetLiveEyeAvailability(false,"blink");clock.Advance(.5);s.SetLiveEyeAvailability(true);Check.Equal(PilotPhase.Formal,s.Phase);
                Check.True(!s.LiveDegraded&&!s.LiveEyeFallback);
                s.SetLiveEyeAvailability(false,"participant_eye_unavailable");clock.Advance(.5);
                s.SetLiveEyeAvailability(false,"both_eyes_unavailable");clock.Advance(.5);s.Tick();
                Check.True(s.LiveDegraded&&s.LiveEyeFallback);Check.Equal(PilotPhase.Formal,s.Phase);
                var trial=s.CurrentTrial;Answer(s,clock);Check.Equal(true,trial.Correct);
                s.SetLiveEyeAvailability(true);Check.True(s.LiveDegraded&&!s.LiveEyeFallback);
                Finish(s,clock);var b=s.Events.Single(x=>x.Kind=="block_completed");
                Check.Equal("true",b.Fields["live_degraded"]);Check.Equal("2",b.Fields["live_fallback_episodes"]);
                Check.Equal("1",b.Fields["live_degraded_episodes"]);
                Check.Equal(0,s.Events.Count(x=>x.Kind=="block_interrupted"||x.Kind=="replacement_queued"));
                clock.Advance(30);s.Continue();Check.True(!s.LiveDegraded&&!s.LiveEyeFallback);
            });
            suite.Run("Missing eyes at countdown boundary continue and delayed recovery cannot erase a sustained drop",()=>{
                var clock=new ManualClock();var s=New(clock,library:true);Ready(s,clock);s.BeginBlock();
                clock.Advance(4);s.SetLiveEyeAvailability(false);clock.Advance(1);s.Tick();
                Check.Equal(PilotPhase.Formal,s.Phase);Check.True(s.LiveEyeFallback&&!s.LiveDegraded);
                clock.Advance(1.25);s.SetLiveEyeAvailability(true);Check.True(!s.LiveEyeFallback&&s.LiveDegraded);
                s.InterruptBlock("headset_lost");Check.Equal(PilotPhase.Rest,s.Phase);
                Check.Equal("1.25",s.Events.Single(x=>x.Kind=="block_interrupted").Fields["live_degraded_seconds"]);
            });
            suite.Run("Pilot uses sampled input time, rejects stale and future samples",()=>{
                var clock=new ManualClock();var s=New(clock,library:true);Ready(s,clock);Formal(s,clock);Present(s,clock);
                var trial=s.CurrentTrial;double sampled=clock.Now+.25;clock.Advance(.3);
                Check.True(!s.SubmitPad(Colour.Red,sampled-1)&&!s.SubmitPad(Colour.Red,sampled+1));
                Check.True(s.SubmitPad(Colour.Red,sampled));Check.Near(.25,trial.ReactionSeconds.Value);
            });
            suite.Run("Pilot missing eyes do not terminate No-avatar behavioural block",()=>{
                var clock=new ManualClock();var s=New(clock,slot:SlotFor(PilotCondition.NoAvatar));Ready(s,clock);s.SetLiveEyeAvailability(false);Formal(s,clock);
                clock.Advance(2);s.Tick();Check.Equal(PilotPhase.Formal,s.Phase);Check.True(s.SubmitPad(Colour.Red)==false);
            });
            suite.Run("Pilot delayed poll preserves eye failure that expired before block cutoff",()=>{
                var clock=new ManualClock();var s=New(clock,library:true);Ready(s,clock);Formal(s,clock);
                s.SetLiveEyeAvailability(false,"disconnect");clock.Advance(11);s.Tick();Check.Equal(PilotPhase.Celebration,s.Phase);
                Check.Equal("10",s.Events.Single(x=>x.Kind=="block_completed").Fields["live_degraded_seconds"]);
                Check.True(s.LiveDegraded&&!s.LiveEyeFallback);Check.Equal(0,s.Events.Count(x=>x.Kind=="block_interrupted"));
            });
            suite.Run("Pilot delayed poll preserves an earlier search timeout without inventing another trial",()=>{
                var clock=new ManualClock();var s=New(clock,PilotTask.VisualSearch,60);Ready(s,clock);Formal(s,clock);Present(s,clock);var trial=s.CurrentTrial;
                clock.Advance(61);s.Tick();Check.Equal(PilotPhase.Celebration,s.Phase);Check.Equal("TimedOut",trial.Outcome);Check.Equal(false,trial.Correct);
                Check.Equal(1,s.Trials.Count(x=>x.LearningStage=="formal"));
            });
            suite.Run("Pilot Live start rejects unobserved readiness and replacement needs stable recovery",()=>{
                var clock=new ManualClock();var s=New(clock,library:true);Exam(s,clock);s.Continue();Check.Throws<InvalidOperationException>(()=>s.BeginBlock());
                Check.True(!s.CanBeginBlock);s.SetLiveEyeAvailability(true);Check.True(s.CanBeginBlock);
                Formal(s,clock);s.InterruptBlock("test_fault");clock.Advance(30);s.Continue();
                s.SetLiveEyeAvailability(false);s.SetLiveEyeAvailability(true);Check.Throws<InvalidOperationException>(()=>s.BeginBlock());
                Check.True(!s.CanBeginBlock);Check.Near(3,s.LiveRecoveryRemaining);clock.Advance(2);Check.Near(1,s.LiveRecoveryRemaining);Check.True(!s.CanBeginBlock);
                clock.Advance(1);Check.True(s.CanBeginBlock);Check.Near(0,s.LiveRecoveryRemaining);s.BeginBlock();Check.True(!s.CanBeginBlock);
                Check.Equal(PilotPhase.Countdown,s.Phase);
            });
            suite.Run("Pilot transition to next task closes recording and retrains selected task",()=>{
                var clock=new ManualClock();var s=new PilotSession(new PilotConfiguration("P001",0,new[]{PilotTask.InkColour,PilotTask.WordMeaning},blockSeconds:1,sourceLibraryOnly:true),clock);
                Ready(s,clock);Formal(s,clock);Finish(s,clock);clock.Advance(30);s.Continue();Check.Equal(PilotPhase.TaskComplete,s.Phase);
                Check.True(!s.EyeRecordingRequested);s.Continue();Check.Equal(PilotPhase.Tutorial,s.Phase);Check.Equal(1,s.TaskIndex);Check.Equal(0,s.ExamAttempt);
                Check.True(!s.EyeRecordingRequested);Check.True(!s.Condition.HasValue);
            });
            suite.Run("Pilot stale presentation and backwards clock are rejected",()=>{
                var clock=new ManualClock();var s=New(clock);s.BeginTutorial();Check.Throws<InvalidOperationException>(()=>s.MarkPresented("old-id"));
                clock.Advance(1);s.Tick();clock.Now=0;Check.Throws<InvalidOperationException>(()=>s.Tick());
            });
            suite.Run("Pilot withdrawal preserves pending-trial interruption and closes eyes",()=>{
                var clock=new ManualClock();var s=New(clock);Ready(s,clock);Formal(s,clock);s.Withdraw();
                Check.Equal(PilotPhase.Ended,s.Phase);Check.Equal("Withdrawn",s.EndReason);Check.True(!s.EyeRecordingRequested);
                Check.Equal("Interrupted",s.Trials.Last().Outcome);Check.True(!s.Trials.Last().Correct.HasValue);
            });
        }
    }
}
