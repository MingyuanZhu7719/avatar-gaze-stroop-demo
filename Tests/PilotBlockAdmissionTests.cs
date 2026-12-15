using System;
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
            suite.Run("Pilot admits ready and countdown replies through 500 ms in every condition", () =>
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
                    Check.Equal(fresh ? PilotPhase.Formal : PilotPhase.BlockReady, session.Phase);
                    Check.True((session.CurrentTrial != null) == fresh);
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
                foreach (var fault in new[] { "pose", "input", "no_reply", "stale", "not_ready", "old_phase", "disconnected" })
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
                    if (fault == "stale") peer.ReceivedAt -= .501;
                    if (fault == "no_reply") peer = null;
                    gate.Advance(session, clock.Now, fault == "input" ? "Release trigger." : null,
                        fault != "disconnected", true, peer);
                    Check.True(gate.WaitReason != null && session.Phase == PilotPhase.BlockReady, fault);
                    Check.True(session.CurrentTrial == null && !session.FormalStartTime.HasValue);
                    gate.Advance(session, clock.Now, null, true, true, Reply(session, clock));
                    Check.True(session.IsBlockCountdown && session.BlockIndex == 0 && session.BlockAttempt == 1);
                    Check.Near(5, session.CountdownRemaining);
                }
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
