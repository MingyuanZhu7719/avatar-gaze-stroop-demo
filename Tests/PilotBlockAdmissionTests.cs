using System;
using System.Linq;
using AvatarStroop.Core;
using AvatarStroop.Runtime;

namespace AvatarStroop.Tests
{
    public static class PilotBlockAdmissionTests
    {
        static PilotSession Ready(ManualClock clock, PilotCondition condition, bool library = false)
        {
            for (int i = 0; i < 4; i++)
            {
                var config = new PilotConfiguration("P001", i, new[] { PilotTask.InkColour },
                    sessionId: "pilot-test", sourceLibraryOnly: library);
                if (config.Conditions(PilotTask.InkColour)[0] != condition) continue;
                var session = new PilotSession(config, clock);
                session.BeginTutorial();
                session.RequestExam();
                session.BeginExam();
                clock.Advance(config.CountdownSeconds);
                session.Tick();
                for (int q = 0; q < 10; q++)
                {
                    session.MarkPresented(session.CurrentTrial.Id);
                    clock.Advance(.1);
                    session.SubmitPad(session.CurrentTrial.ExpectedPad.Value);
                }
                session.Continue();
                session.SetLiveEyeAvailability(condition == PilotCondition.Live);
                return session;
            }
            throw new Exception("No allocation for the requested condition.");
        }

        static PilotPeerFrame Reply(PilotSession session, ManualClock clock, bool eye = true)
        {
            bool live = session.Condition == PilotCondition.Live;
            return new PilotPeerFrame { StateKey = PilotBlockAdmission.StateKey(session),
                Condition = session.Condition.ToString(), Phase = session.Phase.ToString(),
                OperatorReady = true, ReceivedAt = clock.Now, SharePose = live, HeadValid = live,
                EyeValid = live && eye };
        }

        public static void Register(TestSuite suite)
        {
            suite.Run("Pilot target preview tolerates a controller dropout only while response is impossible", () =>
            {
                var p=new PilotParticipantTracking();
                Check.Equal(null,p.Observe(10,true,true,true,true));Check.True(p.Changed);
                Check.Equal(null,p.Observe(10.02,true,true,false,true));Check.True(p.Changed);
                Check.Equal(null,p.Observe(10.8,true,true,false,true));Check.True(!p.Changed);
                Check.Near(.78,p.LossSeconds);
                Check.Equal(null,p.Observe(11.4,true,true,true,true));Check.True(p.Changed);
                Check.Equal(null,p.Observe(11.5,true,true,true,false));
                Check.Equal(null,p.Observe(20,true,true,false,true));
                Check.Equal(PilotParticipantTracking.Controller,p.Observe(21.5,true,true,false,false));
                p.Reset();
                Check.Equal(null,p.Observe(30,true,true,false,false));
                Check.Equal(null,p.Observe(30.299,true,true,false,false));
                Check.Equal(PilotParticipantTracking.Controller,p.Observe(30.3,true,true,false,false));
            });
            suite.Run("Headset and focus loss during a preview remain faults independent of controller time", () =>
            {
                var p=new PilotParticipantTracking();
                Check.Equal(null,p.Observe(0,true,true,false,true));
                Check.Equal(null,p.Observe(.75,false,false,false,true));
                Check.Equal(PilotParticipantTracking.Head,p.Observe(1.06,false,false,false,true));
                Check.Equal(null,p.Observe(1.1,true,true,false,false));
                Check.Equal(null,p.Observe(1.12,true,false,false,true));
                Check.Equal(PilotParticipantTracking.Focus,p.Observe(1.43,true,false,false,true));
                p.Reset();
                Check.Equal(null,p.Observe(2,true,true,true,false));
                Check.Throws<ArgumentOutOfRangeException>(()=>p.Observe(double.NaN,true,false,false,true));
            });
            suite.Run("Pilot clock belongs to the timed block and clears at interruption or normal completion", () =>
            {
                foreach(bool interrupt in new[]{false,true})
                {
                    var clock=new ManualClock();
                    var session=Ready(clock,PilotCondition.Live,true);
                    session.BeginBlock();Check.Equal((ushort)0,session.BlockSecondsRemaining);
                    clock.Advance(5);session.Tick();Check.Equal((ushort)120,session.BlockSecondsRemaining);
                    clock.Advance(26.7);session.Tick();Check.Equal((ushort)94,session.BlockSecondsRemaining);
                    if(interrupt)session.InterruptBlock(PilotParticipantTracking.Controller);
                    else{clock.Advance(93.4);session.Tick();}
                    Check.Equal(interrupt?PilotPhase.Rest:PilotPhase.Celebration,session.Phase);
                    Check.Equal(interrupt,session.InterruptedRest);
                    Check.Equal((ushort)0,session.BlockSecondsRemaining);
                    if(interrupt){clock.Advance(31);session.Continue();Check.True(session.IsRetest&&!session.InterruptedRest);}
                }
            });
            suite.Run("Pilot observer loses stale pose and status but keeps the final non-sharing message", () =>
            {
                var status = new PilotPeerStatus();
                var live = new PilotPeerFrame { StateKey = "pilot:0:0", Condition = "Live", Phase = "BlockReady",
                    ReceivedAt = 2, SharePose = true, HeadValid = true };
                status.Observe(live);
                foreach (double age in new[] { .300, .301, .457, .500 })
                    Check.True(status.Current(2 + age) == live);
                Check.True(status.Current(2.501) == null);
                Check.True(status.Current(1.9) == null);
                status.Observe(new PilotPeerFrame { Phase = "Questionnaire", ReceivedAt = 3 });
                foreach (double age in new[] { .100, .301, .457, .500 })
                    Check.True(status.Current(3 + age) != null);
                Check.True(status.Current(3.501) == null);
                status.Observe(new PilotPeerFrame { Phase = "Ended", ReceivedAt = 4, SharePose = true });
                Check.True(!status.Ended && status.Current(4) == null);
                status.Observe(new PilotPeerFrame { Phase = "Ended", ReceivedAt = 4 });
                status.Observe(null);
                status.Observe(live);
                Check.True(status.Ended && status.Current(60).Phase == "Ended" && !status.Current(60).SharePose);
            });
            suite.Run("Pilot paired headsets start once without a desktop click in every condition", () =>
            {
                foreach (PilotCondition condition in Enum.GetValues(typeof(PilotCondition)))
                {
                    var clock = new ManualClock();
                    var session = Ready(clock, condition);
                    var gate = new PilotBlockAdmission();
                    bool live = condition == PilotCondition.Live;
                    Check.Equal("pilot-test:0:0", PilotBlockAdmission.StateKey(session));
                    var first = Reply(session, clock);
                    gate.Advance(session, clock.Now, null, true, live, first);
                    Check.Equal(PilotPhase.Countdown, session.Phase);
                    Check.Near(5, session.CountdownRemaining);
                    Check.True(session.EyeRecordingRequested && session.CurrentTrial == null);
                    clock.Advance(.2);
                    gate.Advance(session, clock.Now, null, true, live, first);
                    Check.Near(4.8, session.CountdownRemaining);
                    clock.Advance(4.79);
                    gate.Advance(session, clock.Now, null, true, live, Reply(session, clock));
                    Check.True(session.IsBlockCountdown && session.CurrentTrial == null);
                    clock.Advance(.02);
                    var pose = gate.Advance(session, clock.Now, null, true, live, Reply(session, clock));
                    Check.True((pose != null) == live);
                    Check.Equal(PilotPhase.Formal, session.Phase);
                    Check.True(session.CurrentTrial != null);
                }
            });
            suite.Run("Pilot requires a current reply but does not cancel a delayed countdown in any condition", () =>
            {
                foreach (PilotCondition condition in Enum.GetValues(typeof(PilotCondition)))
                foreach (double age in new[] { .301, .457, .500, .501 })
                {
                    var clock = new ManualClock();
                    var session = Ready(clock, condition);
                    var gate = new PilotBlockAdmission();
                    bool live = condition == PilotCondition.Live;
                    bool fresh = age <= .500;
                    var ready = Reply(session, clock);
                    ready.ReceivedAt -= age;
                    var pose = gate.Advance(session, clock.Now, null, true, live, ready);
                    Check.True((pose != null) == (fresh && live));
                    Check.Equal(fresh ? PilotPhase.Countdown : PilotPhase.BlockReady, session.Phase);
                    if (!fresh)
                        gate.Advance(session, clock.Now, null, true, live, Reply(session, clock));
                    Check.Near(5, session.CountdownRemaining);
                    clock.Advance(5.01);
                    var countdown = Reply(session, clock);
                    countdown.ReceivedAt -= age;
                    pose = gate.Advance(session, clock.Now, null, true, live, countdown);
                    Check.True((pose != null) == (fresh && live));
                    Check.Equal(fresh ? PilotPhase.Formal : PilotPhase.Countdown, session.Phase);
                    Check.True((session.CurrentTrial != null) == fresh);
                    if (!fresh)
                    {
                        Check.True(gate.LinkDelayed);
                        clock.Advance(2);
                        gate.Advance(session, clock.Now, null, true, live, null);
                        Check.True(session.IsBlockCountdown && session.CurrentTrial == null);
                        gate.Advance(session, clock.Now, null, true, live, Reply(session, clock));
                        Check.True(session.Phase == PilotPhase.Formal && session.CurrentTrial != null);
                        Check.True(!gate.LinkDelayed && session.BlockAttempt == 1);
                    }
                }
            });
            suite.Run("Pilot requires matching fresh readiness even in non-Live and rejects stale or wrong replies", () =>
            {
                foreach (var condition in new[] { PilotCondition.Live, PilotCondition.NoAvatar, PilotCondition.Yoked, PilotCondition.SustainedGaze })
                {
                    var clock = new ManualClock();
                    var session = Ready(clock, condition);
                    var gate = new PilotBlockAdmission();
                    foreach (var change in new Action<PilotPeerFrame>[] {
                        f => f.OperatorReady = false, f => f.StateKey += ":old", f => f.Condition = "",
                        f => f.Phase = "Countdown", f => f.Phase = "Formal", f => f.ReceivedAt -= .501,
                        f => f.ReceivedAt += .001, f => f.ReceivedAt = double.NaN })
                    {
                        var peer = Reply(session, clock);
                        change(peer);
                        gate.Advance(session, clock.Now, null, true, true, peer);
                        Check.True(gate.WaitReason != null && session.Phase == PilotPhase.BlockReady);
                    }
                    gate.Advance(session, clock.Now, null, false, true, Reply(session, clock));
                    Check.True(gate.WaitReason.Contains("confirm"));
                    gate.Advance(session, clock.Now, "Release trigger.", true, true, Reply(session, clock));
                    Check.Equal("Release trigger.", gate.WaitReason);
                    Check.True(session.Phase == PilotPhase.BlockReady && !session.EyeRecordingRequested);
                }
            });
            suite.Run("Pilot only acknowledges the correct ready or formal countdown phases when tracked", () =>
            {
                Check.True(!PilotBlockAdmission.CanAcknowledge(null, true));
                var request = new PilotPeerFrame { Phase = "BlockReady", Condition = "NoAvatar" };
                Check.True(PilotBlockAdmission.CanAcknowledge(request, true));
                Check.True(!PilotBlockAdmission.CanAcknowledge(request, false));
                request.Phase = "Countdown";
                Check.True(!PilotBlockAdmission.CanAcknowledge(request, true));
                request.CountdownSeconds = 5;
                Check.True(PilotBlockAdmission.CanAcknowledge(request, true));
                request.Condition = "Live";
                Check.True(!PilotBlockAdmission.CanAcknowledge(request, true));
                request.SharePose = request.HeadValid = true;
                Check.True(PilotBlockAdmission.CanAcknowledge(request, true));
                request.Phase = "Formal";
                Check.True(!PilotBlockAdmission.CanAcknowledge(request, true));
            });
            suite.Run("Live needs both gaze signals at admission but blinks during countdown do not reset it", () =>
            {
                var clock = new ManualClock();
                var session = Ready(clock, PilotCondition.Live);
                var gate = new PilotBlockAdmission();
                gate.Advance(session, clock.Now, null, true, false, Reply(session, clock));
                Check.True(gate.WaitReason.Contains("participant"));
                gate.Advance(session, clock.Now, null, true, true, Reply(session, clock, false));
                Check.True(gate.WaitReason.Contains("operator"));
                var peer = Reply(session, clock); peer.HeadValid = false;
                gate.Advance(session, clock.Now, null, true, true, peer);
                Check.True(gate.WaitReason.Contains("head pose"));
                gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                clock.Advance(1.1);
                gate.Advance(session, clock.Now, null, true, false, Reply(session, clock, false));
                Check.True(session.IsBlockCountdown);
                clock.Advance(4);
                gate.Advance(session, clock.Now, null, true, false, Reply(session, clock));
                Check.True(session.Phase == PilotPhase.Formal && session.LiveEyeFallback);
            });
            suite.Run("Lost readiness at the deadline cancels before first trial and restarts with a full countdown", () =>
            {
                foreach (var fault in new[] { "pose", "input", "not_ready", "old_phase", "disconnected" })
                {
                    var clock = new ManualClock();
                    var session = Ready(clock, PilotCondition.Live);
                    var gate = new PilotBlockAdmission();
                    gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                    clock.Advance(5.1);
                    var peer = Reply(session, clock);
                    if (fault == "pose") peer.HeadValid = false;
                    if (fault == "not_ready") peer.OperatorReady = false;
                    if (fault == "old_phase") peer.Phase = "BlockReady";
                    gate.Advance(session, clock.Now, fault == "input" ? "Release trigger." : null,
                        fault != "disconnected", true, peer);
                    Check.True(gate.WaitReason != null && session.Phase == PilotPhase.BlockReady, fault);
                    Check.True(session.CurrentTrial == null && !session.FormalStartTime.HasValue);
                    gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                    Check.True(session.IsBlockCountdown && session.BlockIndex == 0 && session.BlockAttempt == 1);
                    Check.Near(5, session.CountdownRemaining);
                }
            });
            suite.Run("Live transport gaps preserve trials and deadlines, invalidate gaze, recover and reach the questionnaire", () =>
            {
                foreach (bool library in new[] { false, true })
                foreach (var missing in new[] { "quiet", "dispatcher", "waiting" })
                {
                    var clock = new ManualClock();
                    var session = Ready(clock, PilotCondition.Live, library);
                    var gate = new PilotBlockAdmission();
                    gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                    clock.Advance(5);
                    gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                    var start = session.FormalStartTime.Value;
                    var current = Reply(session, clock);
                    current.OperatorReady = false;
                    current.HeadRotation = Rotation.Identity;
                    current.Position = new Vec3(0, 1.6, 0);
                    current.EyeDirection = new Vec3(0, 0, 1);
                    current.Sequence = 112;
                    current.ApplicationRoundTripSeconds = .24;
                    var trial = session.CurrentTrial;
                    session.MarkPresented(trial.Id);
                    var pose = gate.Advance(session, clock.Now, null, true, true, current);
                    Check.True(pose == current);
                    clock.Advance(.5);
                    Check.True(gate.Advance(session, clock.Now, null, true, true, current).EyeValid);
                    clock.Advance(.001);
                    var status = missing == "quiet" ? current : missing == "dispatcher" ? null :
                        new PilotPeerFrame { Phase = "Waiting", StateKey = "waiting", ReceivedAt = clock.Now };
                    pose = gate.Advance(session, clock.Now, null, true, true, status);
                    Check.True(pose.NetworkHeld && pose.HeadValid && !pose.EyeValid && !pose.OperatorReady);
                    Check.Near(1.6, pose.Position.Y);
                    Check.True(pose.Sequence == current.Sequence && pose.ReceivedAt == current.ReceivedAt);
                    Check.True(current.EyeValid && !pose.ApplicationRoundTripSeconds.HasValue);
                    Check.True(session.LiveEyeFallback && !session.LiveDegraded && gate.LinkDelayed);
                    Check.True(session.CurrentTrial == trial && session.FormalStartTime == start);
                    Check.True(session.SubmitPad(trial.ExpectedPad.Value));
                    clock.Advance(3);
                    Check.True(gate.Advance(session, clock.Now, null, true, true, status) == pose);
                    Check.True(session.Phase == PilotPhase.Formal && session.LiveDegraded);
                    Check.Near(session.Configuration.BlockSeconds - 3.501, session.BlockRemaining);
                    session.MarkPresented(session.CurrentTrial.Id);
                    Check.True(session.SubmitPad(session.CurrentTrial.ExpectedPad.Value));
                    var recovered = Reply(session, clock);
                    recovered.OperatorReady = false;
                    recovered.Sequence = 113;
                    Check.True(gate.Advance(session, clock.Now, null, true, true, recovered) == recovered);
                    Check.True(!gate.LinkDelayed && !session.LiveEyeFallback && session.LiveDegraded);
                    Check.True(session.Events.Any(e => e.Kind == "live_eye_fallback" && e.Fields["reason"] == "operator_network_gap"));
                    clock.Advance(session.BlockRemaining + .01);
                    gate.Advance(session, clock.Now, null, true, true, null);
                    Check.True(session.Phase == PilotPhase.Celebration);
                    Check.True(!session.Events.Any(e => e.Kind == "block_interrupted" || e.Kind == "replacement_queued"));
                    clock.Advance(6.1);
                    gate.Advance(session, clock.Now, null, true, true, null);
                    Check.Equal(PilotPhase.Questionnaire, session.Phase);
                }
            });
            suite.Run("A short Live hold restores measured gaze without degrading the block", () =>
            {
                var clock = new ManualClock();
                var session = Ready(clock, PilotCondition.Live);
                var gate = new PilotBlockAdmission();
                gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                clock.Advance(5.01);
                var pose = gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                clock.Advance(.701);
                Check.True(gate.Advance(session, clock.Now, null, true, true, pose).NetworkHeld);
                clock.Advance(.2);
                Check.True(gate.Advance(session, clock.Now, null, true, true, Reply(session, clock)).EyeValid);
                Check.True(!session.LiveEyeFallback && !session.LiveDegraded && session.BlockAttempt == 1);
            });
            suite.Run("An invalid head, changed key or actual room loss never borrows the last pose", () =>
            {
                foreach (var fault in new[] { "head", "key", "room", "future", "condition", "wrong_stale", "invalid_stale" })
                {
                    var clock = new ManualClock();
                    var session = Ready(clock, PilotCondition.Live);
                    var gate = new PilotBlockAdmission();
                    gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                    clock.Advance(5.1);
                    gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                    var peer = Reply(session, clock);
                    if (fault == "key") peer.StateKey += ":wrong";
                    if (fault == "head") peer.HeadValid = false;
                    if (fault == "future") peer.ReceivedAt += 1;
                    if (fault == "condition" || fault == "wrong_stale") peer.Condition = "NoAvatar";
                    if (fault == "invalid_stale") peer.HeadValid = false;
                    if (fault.EndsWith("_stale", StringComparison.Ordinal)) peer.ReceivedAt -= 2;
                    Check.True(gate.Advance(session, clock.Now, null, fault != "room", true, peer) == null);
                    Check.True(session.Phase == PilotPhase.Rest && !gate.LinkDelayed);
                }
            });
            suite.Run("Two independent readiness labels distinguish release, local focus, gaze and head-only operation", () =>
            {
                var clock = new ManualClock();
                var session = Ready(clock, PilotCondition.Live);
                var ready = PilotReadiness.Ready;
                Check.Equal(PilotReadiness.Headset, PilotReadinessRules.Equipment(false, false, false));
                Check.Equal(PilotReadiness.Focus, PilotReadinessRules.Equipment(true, false, false));
                Check.Equal(PilotReadiness.ExitPrompt, PilotReadinessRules.Equipment(true, true, true));
                Check.Equal(PilotReadiness.Controller, PilotReadinessRules.Participant(session, ready, false, false, true));
                Check.Equal(PilotReadiness.ReleaseButtons, PilotReadinessRules.Participant(session, ready, false, true, true));
                Check.Equal(PilotReadiness.CheckGaze, PilotReadinessRules.Participant(session, ready, true, false, false));
                Check.Equal(ready, PilotReadinessRules.Participant(session, ready, true, false, true));
                Check.Equal(PilotReadiness.CheckGaze, PilotReadinessRules.Operator(Reply(session, clock), ready, false));
                session.BeginBlock();
                Check.Equal(PilotReadiness.HeadOnly, PilotReadinessRules.Operator(Reply(session, clock), ready, false));
                Check.Equal(PilotReadiness.HeadOnly, PilotReadinessRules.Participant(session, ready, true, false, false));
                session = Ready(clock, PilotCondition.NoAvatar);
                Check.Equal(ready, PilotReadinessRules.Participant(session, ready, true, false, false));
                Check.Equal(ready, PilotReadinessRules.Operator(Reply(session, clock), ready, false));
            });
            suite.Run("Pilot Live replacement still requires full stable recovery", () =>
            {
                var clock = new ManualClock();
                var session = Ready(clock, PilotCondition.Live, true);
                session.BeginBlock();
                session.InterruptBlock("synthetic");
                session.SetLiveEyeAvailability(false);
                clock.Advance(session.Configuration.MinimumRestSeconds);
                session.Continue();
                Check.Equal("pilot-test:0:1", PilotBlockAdmission.StateKey(session));
                var gate = new PilotBlockAdmission();
                gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                Check.True(gate.WaitReason.Contains("stable"));
                clock.Advance(session.Configuration.EyeRecoverySeconds);
                gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                Check.True(gate.WaitReason == null && session.IsBlockCountdown);
            });
            suite.Run("Exam countdown does not wait for formal equipment readiness", () =>
            {
                var clock = new ManualClock();
                var config = new PilotConfiguration("P001", 0, new[] { PilotTask.InkColour }, sessionId: "pilot-test");
                var session = new PilotSession(config, clock);
                session.BeginTutorial(); session.RequestExam(); session.BeginExam();
                clock.Advance(5);
                new PilotBlockAdmission().Advance(session, clock.Now, "Controller held", false, false, null);
                Check.Equal(PilotPhase.Exam, session.Phase);
                Check.True(!session.EyeRecordingRequested);
            });
        }
    }
}
