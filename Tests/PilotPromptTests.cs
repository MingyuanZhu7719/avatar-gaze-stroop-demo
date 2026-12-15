using System;
using System.Collections.Generic;
using System.Linq;
using AvatarStroop.Core;
using AvatarStroop.Runtime;

namespace AvatarStroop.Tests
{
    public static class PilotPromptTests
    {
        static PilotSession Start(ManualClock clock, PilotTask task, PilotCondition condition = PilotCondition.Live)
        {
            var config = Enumerable.Range(0,4)
                .Select(i => new PilotConfiguration("P009",i,new[] {task},sessionId:"synthetic-questions"))
                .First(c => c.Conditions(task)[0] == condition);
            var session = new PilotSession(config,clock);
            session.BeginTutorial();
            Check.True(PilotPrompt.Capture(session,true,true)==null);
            session.RequestExam();
            session.BeginExam();
            clock.Advance(config.CountdownSeconds);
            session.Tick();
            for (int i=0;i<10;i++)
            {
                Check.True(PilotPrompt.Capture(session,true,true)==null);
                Answer(session, clock);
            }
            session.Continue();
            session.SetLiveEyeAvailability(true);
            Check.True(PilotPrompt.Capture(session,true,true)==null);
            session.BeginBlock();
            Check.True(PilotPrompt.Capture(session,true,true)==null);
            clock.Advance(config.CountdownSeconds);
            session.Tick();
            Check.Equal(PilotPhase.Formal,session.Phase);
            return session;
        }

        static void Answer(PilotSession session, ManualClock clock)
        {
            if(session.TargetPreviewActive){ clock.Advance(1.6);session.Tick(); }
            var t = session.CurrentTrial;
            if (!t.Onset.HasValue) session.MarkPresented(t.Id);
            clock.Advance(.33);
            if(t.IsVisualSearch) session.SubmitSearch(t.Stimulus.VisualSearch.TargetId);
            else session.SubmitPad(t.ExpectedPad.Value);
        }

        static PilotPeerFrame Request(PilotSession session, PilotPrompt prompt)
        {
            return new PilotPeerFrame { StateKey="synthetic-questions:0:0",
                Phase="Formal",Task=session.Task.ToString(),Condition="Live",SharePose=true,
                HeadValid=true,HeadRotation=Rotation.Identity,Prompt=prompt };
        }

        static PilotPrompt RoundTrip(PilotSession session, PilotPrompt prompt)
        {
            var frame = Request(session,prompt);
            byte[] bytes = PilotWozLink.Encode(frame);
            int size = PilotWozLink.Encode(Request(session,null)).Length;
            Check.Equal(size+(prompt.IsArray?25:1),bytes.Length);
            string error;
            var inbox = new PilotSnapshotInbox(true);
            Check.True(inbox.Accept(bytes,1,out error));
            var q = inbox.Take();
            Check.True(!new PilotSnapshotInbox(false).Accept(bytes,1,out error));
            Check.True(q.Prompt.SameDisplay(prompt));
            Check.True(q.HoldHead().Prompt==null);
            return q.Prompt;
        }

        public static void Register(TestSuite suite)
        {
            foreach(PilotTask task in Enum.GetValues(typeof(PilotTask)))
                suite.Run("Only a visible Live stimulus crosses the wire for "+task,() =>
                {
                    var clock=new ManualClock();
                    var session=Start(clock,task);
                    var sizes=new HashSet<int>();
                    for(int i=0;i<24;i++)
                    {
                        var t=session.CurrentTrial;
                        Check.True(PilotPrompt.Capture(session,false,true)==null,"unseen trial was sent");
                        if(t.IsVisualSearch)
                        {
                            var target=RoundTrip(session,PilotPrompt.Capture(session,true,false));
                            Check.True(target.IsTarget&&!target.IsArray);
                            Check.Equal(t.Stimulus.VisualSearch.TargetColour,target.TargetColour);
                            Check.Equal(t.Stimulus.VisualSearch.TargetPattern,target.TargetPattern);
                            for(int k=0;k<24;k++) Check.True(!target.TryItem(k,out _,out _));
                            clock.Advance(1.6);session.Tick();
                            Check.True(PilotPrompt.Capture(session,true,true)==null,"preview exposed an unpresented array");
                        }
                        session.MarkPresented(t.Id);
                        Check.True(PilotPrompt.Capture(session,false,false)==null);
                        var prompt=RoundTrip(session,PilotPrompt.Capture(session,false,true));
                        if(t.IsVisualSearch)
                        {
                            var array=t.Stimulus.VisualSearch;
                            sizes.Add(array.SetSize);
                            Check.True(prompt.IsArray);
                            for(int k=0;k<24;k++)
                            {
                                var item=array.Items.FirstOrDefault(x=>x.Slot==k);
                                Check.Equal(item!=null,prompt.TryItem(k,out var c,out var p));
                                if(item!=null){Check.Equal(item.Colour,c);Check.Equal(item.Pattern,p);}
                            }
                        }
                        else if(t.Direction.HasValue)
                        {
                            Check.True(prompt.IsArrow);
                            Check.Equal(t.Direction.Value,prompt.Arrow);
                        }
                        else
                        {
                            Check.True(prompt.IsWord);
                            Check.Equal(t.Stimulus.Word,prompt.Word);
                            Check.Equal(t.Stimulus.Ink,prompt.Ink);
                        }
                        Answer(session,clock);
                    }
                    if(task==PilotTask.VisualSearch)Check.True(sizes.SetEquals(new[]{12,24}));
                    clock.Advance(120);
                    session.Tick();
                    Check.True(PilotPrompt.Capture(session,true,true)==null);
                });
            suite.Run("Yoked, sustained gaze and no avatar never transmit a live question",() =>
            {
                foreach(var condition in new[]{PilotCondition.Yoked,PilotCondition.SustainedGaze,PilotCondition.NoAvatar})
                {
                    var session=Start(new ManualClock(),PilotTask.InkColour,condition);
                    session.MarkPresented(session.CurrentTrial.Id);
                    Check.True(PilotPrompt.Capture(session,true,true)==null);
                }
            });
            suite.Run("Live prompt rejects wrong role, phase, task and malformed backpacks",() =>
            {
                var clock=new ManualClock();
                var session=Start(clock,PilotTask.VisualSearch);
                clock.Advance(2);session.Tick();session.MarkPresented(session.CurrentTrial.Id);
                var prompt=PilotPrompt.Capture(session,false,true);
                var frame=Request(session,prompt);
                foreach(var phase in new[]{"BlockReady","Countdown","Tutorial","Questionnaire","Rest","Ended"})
                {
                    frame.Phase=phase;
                    Check.Throws<ArgumentException>(()=>PilotWozLink.Encode(frame));
                }
                frame.Phase="Formal";frame.Task="InkColour";
                Check.Throws<ArgumentException>(()=>PilotWozLink.Encode(frame));
                frame.Task="VisualSearch";frame.SharePose=false;
                Check.Throws<ArgumentException>(()=>PilotWozLink.Encode(frame));
                frame.SharePose=true;frame.EchoSequence=1;frame.EchoSentAt=2;
                Check.Throws<ArgumentException>(()=>PilotWozLink.Encode(frame));
                frame=Request(session,prompt);
                var bytes=PilotWozLink.Encode(frame);
                var offset=PilotWozLink.Encode(Request(session,null)).Length-1-81;
                // A shared pose is 10 doubles followed by the optional echo flag.
                Check.Equal((byte)4,bytes[offset]);
                foreach(int i in new[]{0,1,2,25})
                {
                    var invalid=(byte[])bytes.Clone();invalid[offset+i]=255;
                    Check.True(!PilotWozLink.TryDecode(invalid,invalid.Length,out _));
                }
                for(int k=0;k<24;k++)bytes[offset+2+k]=(byte)(bytes[offset+1]+1);
                Check.True(!PilotWozLink.TryDecode(bytes,bytes.Length,out _));
                Array.Clear(bytes,offset+2,24);
                Check.True(!PilotWozLink.TryDecode(bytes,bytes.Length,out _));
            });
        }
    }
}
