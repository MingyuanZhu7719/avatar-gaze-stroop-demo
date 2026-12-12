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

        public static void Register(TestSuite suite)
        {
            suite.Run("Pilot observer loses stale pose and status but keeps the final non-sharing message", () =>
            {
                var status = new PilotPeerStatus();
                var live = new PilotPeerFrame { StateKey = "pilot:0:0", Condition = "Live", Phase = "BlockReady",
                    ReceivedAt = 2, SharePose = true, HeadValid = true };
                status.Observe(live);
                Check.True(status.Current(2.3) == live);
                Check.True(status.Current(2.301) == null);
                Check.True(status.Current(1.9) == null);
                status.Observe(new PilotPeerFrame { Phase = "Questionnaire", ReceivedAt = 3 });
                Check.True(status.Current(3.1) != null);
                Check.True(status.Current(3.31) == null);
                status.Observe(new PilotPeerFrame { Phase = "Ended", ReceivedAt = 4, SharePose = true });
                Check.True(!status.Ended && status.Current(4) == null);
                status.Observe(new PilotPeerFrame { Phase = "Ended", ReceivedAt = 4 });
                status.Observe(null);
                status.Observe(live);
                Check.True(status.Ended && status.Current(60).Phase == "Ended" && !status.Current(60).SharePose);
            });
            suite.Run("Pilot block click requires a fresh sample and starts once on the next poll", () =>
            {
                var clock = new ManualClock();
                var session = Ready(clock, PilotCondition.Live);
                var gate = new PilotBlockAdmission();
                var peer = new PilotPeerFrame { EyeValid = true };
                Check.Equal("pilot-test:0:0", PilotBlockAdmission.StateKey(session));
                Check.Throws<InvalidOperationException>(() => gate.Request(session, 10, clock.Now));
                gate.Observe(session, 10, clock.Now, null, true, true, peer);
                Check.True(gate.WaitReason(session, 10, clock.Now) == null);
                Check.True(gate.WaitReason(session, 11, clock.Now) != null);
                gate.Request(session, 10, clock.Now);
                Check.Equal(PilotPhase.BlockReady, session.Phase);
                Check.Throws<InvalidOperationException>(() => gate.Request(session, 10, clock.Now));
                Check.True(gate.Observe(session, 11, clock.Now, null, true, true, peer) == null);
                Check.Equal(PilotPhase.Countdown, session.Phase);
                Check.True(session.EyeRecordingRequested);
                gate.Observe(session, 12, clock.Now, null, true, true, peer);
                Check.Throws<InvalidOperationException>(() => gate.Request(session, 12, clock.Now));
            });
            suite.Run("Pilot start diagnoses each missing Live requirement", () =>
            {
                var clock = new ManualClock();
                var session = Ready(clock, PilotCondition.Live);
                var gate = new PilotBlockAdmission();
                var peer = new PilotPeerFrame { EyeValid = false };
                gate.Observe(session, 1, clock.Now, null, false, true, null);
                Check.True(gate.WaitReason(session, 1, clock.Now).Contains("confirm"));
                gate.Observe(session, 2, clock.Now, null, true, false, null);
                Check.True(gate.WaitReason(session, 2, clock.Now).Contains("participant"));
                gate.Observe(session, 3, clock.Now, null, true, true, null);
                Check.True(gate.WaitReason(session, 3, clock.Now).Contains("head pose"));
                gate.Observe(session, 4, clock.Now, null, true, true, peer);
                Check.True(gate.WaitReason(session, 4, clock.Now).Contains("eye tracking"));
                session.SetLiveEyeAvailability(false);
                peer.EyeValid = true;
                gate.Observe(session, 5, clock.Now, null, true, true, peer);
                Check.Throws<InvalidOperationException>(() => gate.Request(session, 5, clock.Now));
            });
            suite.Run("Pilot cancelled start never retries after lost pose, input, skipped frame, switch or stall", () =>
            {
                foreach (var fault in new[] { "pose", "input", "skipped", "switched", "stalled", "withdrawn" })
                {
                    var clock = new ManualClock();
                    var session = Ready(clock, PilotCondition.Live);
                    var other = Ready(new ManualClock(), PilotCondition.Live);
                    var gate = new PilotBlockAdmission();
                    var peer = new PilotPeerFrame { EyeValid = true };
                    gate.Observe(session, 10, clock.Now, null, true, true, peer);
                    gate.Request(session, 10, clock.Now);
                    if (fault == "switched") session = other;
                    if (fault == "withdrawn") session.Withdraw();
                    if (fault == "stalled") clock.Advance(.31);
                    var issue = gate.Observe(session, fault == "skipped" ? 12 : 11, clock.Now,
                        fault == "input" ? "Release trigger." : null, true, true, fault == "pose" ? null : peer);
                    Check.True(issue != null, fault);
                    Check.True(gate.Observe(session, 13, clock.Now, null, true, true, peer) == null);
                    Check.Equal(fault == "withdrawn" ? PilotPhase.Ended : PilotPhase.BlockReady, session.Phase);
                    Check.True(!session.EyeRecordingRequested);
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
                session.SetLiveEyeAvailability(true);
                Check.Equal("pilot-test:0:1", PilotBlockAdmission.StateKey(session));
                var gate = new PilotBlockAdmission();
                var peer = new PilotPeerFrame { EyeValid = true };
                gate.Observe(session, 1, clock.Now, null, true, true, peer);
                Check.True(gate.WaitReason(session, 1, clock.Now).Contains("stable"));
                clock.Advance(session.Configuration.EyeRecoverySeconds);
                gate.Observe(session, 2, clock.Now, null, true, true, peer);
                Check.True(gate.WaitReason(session, 2, clock.Now) == null);
            });
            suite.Run("Pilot non-Live blocks require released controls but do not gate on gaze", () =>
            {
                foreach (var condition in new[] { PilotCondition.NoAvatar, PilotCondition.Yoked, PilotCondition.SustainedGaze })
                {
                    var clock = new ManualClock();
                    var session = Ready(clock, condition);
                    var gate = new PilotBlockAdmission();
                    gate.Observe(session, 1, clock.Now, "Release trigger.", false, false, null);
                    Check.Equal("Release trigger.", gate.WaitReason(session, 1, clock.Now));
                    gate.Observe(session, 2, clock.Now, null, false, false, null);
                    gate.Request(session, 2, clock.Now);
                    gate.Observe(session, 3, clock.Now, null, false, false, null);
                    Check.Equal(PilotPhase.Countdown, session.Phase);
                }
            });
        }
    }
}
