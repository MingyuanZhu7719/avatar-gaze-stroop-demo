#if STROOP_XR_PREVIEW
using System;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;
using static AvatarStroop.Unity.PilotDesktop;

namespace AvatarStroop.Unity
{
    // Immutable inputs from the last device poll are copied into this reusable
    // presentation model. Drawing or resizing cannot advance an experiment.
    internal sealed class PilotRunState
    {
        public bool Operator, Ended, RoomReady, PeerJoined, ConfirmSent, Connected, CanRetry,
            ViewRunning, HeadReady, Focused, ControllerReady, NeedsEye, Gaze, PeerPose, PeerEye, PeerFormal,
            CsvClosed, Writing, ViewAttempted, PeerEnded;
        public string Code, RoomInfo, HeadDetail, Controller, EyeInfo, Writer, Output, Notice, StartWait,
            RemotePhase;
        public int Consent;
        public PilotSession Session;
    }

    internal sealed class PilotRunPanel
    {
        enum Page { Main, Details, ConfirmExit, ConfirmWithdrawal }
        Page page;
        Vector2 scroll;
        double copiedUntil;

        internal PilotCommand Draw(PilotRunState state)
        {
            Brand(state.Operator ? "Operator" : "Participant   /   " + state.Session.Configuration.ParticipantId);
            if (page == Page.ConfirmWithdrawal || page == Page.ConfirmExit) return Confirm(state);
            if (Button(770, 15, 130, 42, page == Page.Main ? "Details" : "Overview"))
            {
                page = page == Page.Main ? Page.Details : Page.Main;
                scroll = Vector2.zero;
            }
            if (Button(914, 15, 84, 42, "Exit"))
            {
                if (state.Ended && !state.Writing) return PilotCommand.Exit;
                page = Page.ConfirmExit;
                return PilotCommand.None;
            }
            if (page == Page.Details) return Details(state);

            Room(state);
            Panel(42, 241, 605, 318);
            Panel(666, 241, 332, 318);
            Equipment(state);
            var command = Actions(state);
            bool canWithdraw = !state.Operator && !state.Ended;
            if (canWithdraw && Button(850, 598, 148, 48, "Withdraw", null, true, Red))
            {
                page = Page.ConfirmWithdrawal;
                return PilotCommand.None;
            }
            string foot = state.Notice;
            if (string.IsNullOrEmpty(foot))
            {
                foot = state.Operator ? "Only Live blocks share the participant's pose. Questions and answers stay private." :
                    state.Consent < 2 ? "Recording starts only after both choices in the headset." :
                    state.CsvClosed ? "CSV closed. Check recording quality before analysis." :
                    state.Ended ? "Check Details for the final recording status." :
                    state.Session.EyeRecordingRequested ? "Formal eye recording window. Missing gaze is logged." :
                    "Task responses are saved locally. Eye recording is off.";
            }
            if (foot.Length > 150) foot = foot.Substring(0, 124) + "...  See Details.";
            Text(44, 574, canWithdraw ? 780 : 949, 91, foot, 17, string.IsNullOrEmpty(state.Notice) ? Muted : Red);
            return command;
        }

        void Room(PilotRunState s)
        {
            Box(42, 98, 956, 122, Ink, 16);
            Text(71, 112, 360, 28, "ROOM CODE", 15, Rgb(0xB7CCEC), true);
            Text(69, 137, 290, 66, s.Ended ? "Closed" : s.RoomReady ? s.Code : "Connecting", 38, White, true);
            if (!s.Ended && s.RoomReady && Button(345, 139, 112, 46, Time.realtimeSinceStartupAsDouble < copiedUntil ? "Copied" : "Copy",
                Rgb(0x345074)))
            {
                GUIUtility.systemCopyBuffer = s.Code;
                copiedUntil = Time.realtimeSinceStartupAsDouble + 2;
            }
            Box(481, 118, 1, 82, Rgb(0x3B5270), 0);
            bool good = s.Connected && !s.Ended;
            string status = s.Ended ? "Session ended" : good ? "Paired" : s.PeerJoined ?
                (s.Operator && !s.ConfirmSent ? "Participant joined" : "Awaiting confirmation") :
                s.RoomReady ? "Waiting for the other computer" : "Connecting to Photon";
            Box(510, 130, 12, 12, good ? Rgb(0x6FE1BD) : Rgb(0xFFD080), 6);
            Text(534, 114, 445, 42, status, 20, White, true);
            Text(510, 151, 465, 59, s.Ended ? "Check Details for the final status." : good ?
                "Both computers are connected to this room." :
                s.Operator && s.RoomReady && !s.PeerJoined ? "Enter this code on the participant computer." : s.RoomInfo,
                16, Rgb(0xD7E3F6));
        }

        static void Equipment(PilotRunState s)
        {
            Text(690, 257, 280, 42, "Readiness", 21, Ink, true);
            Status(309, "Headset", !s.ViewRunning ? "Off" : !s.HeadReady ? "Tracking..." :
                s.Focused ? "Tracked" : "No focus", s.HeadReady && s.Focused, !s.ViewRunning);
            if (s.Operator) Status(368, "Participant", s.PeerPose ? (s.PeerEye ? "Live pose" : "Head only") :
                s.Connected ? "Status only" : "Waiting", s.PeerPose ? s.PeerEye : s.Connected, !s.PeerJoined);
            else Status(368, "Controller", s.ControllerReady ? "Ready" : s.ViewRunning ? "Check input" : "Off",
                s.ControllerReady, !s.ViewRunning);
            Status(427, "Local gaze", !s.NeedsEye || !s.ViewRunning ? "Off" : s.Gaze ? "Valid" : "Unavailable",
                s.Gaze, !s.NeedsEye || !s.ViewRunning);
            if (s.Operator) Status(486, "Room", s.Connected ? "Paired" : s.RoomReady ? "Open" : s.Ended ? "Offline" : "Connecting",
                s.RoomReady, !s.RoomReady);
            else Status(486, "CSV", s.Writer, s.CsvClosed || s.Writer == "Open", s.Writer == "Not started");
        }

        static void Status(int y, string label, string value, bool good, bool idle)
        {
            Box(690, y - 4, 282, 1, Line, 0);
            Text(691, y, 143, 50, label, 17, Ink);
            Box(829, y + 7, 144, 36, idle ? Paper : good ? Mint : Cream, 18);
            Center(829, y + 7, 144, 36, value, 16, idle ? Muted : good ? Green : Warn);
        }

        // Desktop only. Use the participant's block-wide decision for clip
        // quality. The operator can report current signals, not clip status.
        static string GazeNote(PilotRunState s)
        {
            if (s.Operator)
            {
                if (!s.PeerFormal || (s.PeerEye && s.Gaze)) return null;
                string signal = !s.Gaze && !s.PeerEye ? "Both eye signals missing." :
                    !s.Gaze ? "Operator gaze missing." : "Participant gaze missing.";
                return signal + " Head direction substitutes for missing gaze. The task continues.";
            }
            var session = s.Session;
            if (session == null || session.Condition != PilotCondition.Live) return null;
            if (session.Phase == PilotPhase.Formal && session.LiveEyeFallback)
                return "Head direction substitutes for missing gaze. Responses continue." +
                    (session.LiveDegraded ? " Block flagged. Clip excluded." : "");
            if (!session.LiveDegraded) return null;
            return (session.Phase == PilotPhase.Formal ? "Gaze restored. " : "") +
                "Block flagged for eye signal loss. Responses retained. Clip excluded.";
        }

        static PilotCommand Actions(PilotRunState s)
        {
            string key = s.Operator ? "OPERATOR" : "PARTICIPANT";
            if (s.Ended)
            {
                bool complete = s.Session?.EndReason == "Completed";
                if (s.ViewAttempted && !s.ViewRunning && s.Consent < 2 && !s.PeerEnded)
                    return Prompt(key, "Headset view stopped", "Check SteamVR and the headset connection. See Details for the startup message, then reopen the application.");
                if (s.CanRetry)
                    return Prompt(key, "Could not connect", "Check the room code and make sure the operator has an open room. Your setup is still here.",
                        PilotCommand.RetryRoom, "Return to setup");
                return Prompt(key, s.Operator && s.PeerEnded ? "Session ended" : complete ? "Session complete" : s.Session?.EndReason == "Withdrawn" ?
                    "Session withdrawn" : "Session stopped", s.Writing ? "Finishing local files. Wait for the writer to close." :
                    s.CsvClosed ? "The CSV is closed. Existing data is retained, including any incomplete blocks." :
                    "See Details for the last connection and recording status.",
                    s.CsvClosed ? PilotCommand.OpenCsv : PilotCommand.None, "Open CSV");
            }
            if (s.Operator && s.PeerJoined && !s.Connected && !s.ConfirmSent)
                return Prompt(key, "Confirm participant", "Check the room code with the researcher at the other computer. Confirm only the intended participant.",
                    PilotCommand.ConfirmPeer, "Confirm participant");
            if (!s.RoomReady)
                return Prompt(key, "Connecting to Photon", "The headset can start when this computer is in the room.",
                    PilotCommand.StartHeadset, "Start headset", false);
            if (!s.ViewRunning)
                return Prompt(key, "Start the headset", s.ViewAttempted ? s.HeadDetail :
                    s.Operator ? "Put on the Vive and enter the classroom. You can confirm the participant here when they join." :
                    "Have the participant put on the Vive and hold one controller. The two recording choices appear in the headset.",
                    PilotCommand.StartHeadset, "Start headset", s.RoomReady);
            if (s.Operator)
            {
                if (!s.HeadReady || !s.Focused)
                    return Prompt(key, s.HeadReady ? "Return to the classroom" : "Waiting for tracking", s.HeadReady ?
                        "Close the SteamVR dashboard and resume the classroom." : "Put on the Vive and keep it in view of the base stations. See Details for startup messages.");
                if (!s.Connected)
                    return Prompt(key, "Waiting for participant", s.PeerJoined ? "Waiting for the other computer to acknowledge pairing." :
                        "Keep this room open. Ask the other computer to join using the code above.");
                return Prompt("PARTICIPANT STATUS", s.RemotePhase ?? "Waiting for activity",
                    GazeNote(s) ?? (s.PeerPose ? "Live pose sharing is active. Keep the headset on and check the eye signal." :
                    "The classroom shows the participant's avatar only during active Live sharing."));
            }
            if (s.Consent < 2)
                return Prompt("HEADSET CHOICE   " + (s.Consent + 1) + " / 2", s.Consent == 0 ? "Task recording" : "Eye tracking and sharing",
                    !s.ControllerReady ? s.Controller : "The participant makes this choice in the headset. Tutorial starts after both choices.");
            return Participant(s);
        }

        static PilotCommand Participant(PilotRunState s)
        {
            var session = s.Session;
            string key = "TASK  " + (session.TaskIndex + 1) + " / " + session.Configuration.Tasks.Count +
                "     " + PilotStudySetup.TaskLabel(session.Task);
            if (session.Condition.HasValue)
            {
                int count = session.Configuration.SourceLibraryOnly ? 1 : 4;
                key += "     " + (session.IsRetest ? "RETEST " : "BLOCK ") + (session.OriginalBlockIndex % count + 1) + " / " + count;
            }
            switch (session.Phase)
            {
                case PilotPhase.BlockReady:
                    // Keep unrevealed condition names off the participant's run screen.
                    return Prompt(key, "Ready check", s.StartWait ??
                        "Checks passed. Confirm the participant is ready for the five-second countdown.",
                        PilotCommand.BeginBlock, "Begin block", s.StartWait == null);
                case PilotPhase.Tutorial:
                case PilotPhase.TutorialFeedback:
                    bool feedback = session.Phase == PilotPhase.TutorialFeedback;
                    return Prompt(key, feedback ? "Tutorial feedback" : "Tutorial",
                        !s.ControllerReady ? s.Controller : "Practice is unlimited. The participant can choose the exam after an answer. Use the controls below only on request.",
                        PilotCommand.RequestExam, "Request exam", true, feedback ? "Continue tutorial" : null);
                case PilotPhase.ExamReady:
                    return Prompt(key, "Practice exam", "10 questions. At least 8 correct answers are required. The participant can start in the headset.",
                        PilotCommand.BeginExam, "Start exam");
                case PilotPhase.Exam:
                    return Prompt(key, "Exam in progress", s.ControllerReady ?
                        "The participant answers in the headset. Results appear after all 10 questions." : s.Controller);
                case PilotPhase.ExamResult:
                    return Prompt(key, "Score   " + session.ExamCorrect + " / 10", session.ExamPassed ?
                        "Passed. Continue to check the first block." : "Return to the tutorial before trying again. Retakes are unlimited.",
                        PilotCommand.Continue, session.ExamPassed ? "Continue" : "Back to tutorial");
                case PilotPhase.Countdown:
                    return Prompt(key, "Starting in " + Math.Ceiling(session.CountdownRemaining) + " s", "The countdown is running in the headset.");
                case PilotPhase.Formal:
                    return Prompt(key, "Block in progress", s.ControllerReady ? GazeNote(s) ?? "Time remaining" : s.Controller,
                        timer: session.BlockRemaining, total: session.Configuration.BlockSeconds);
                case PilotPhase.Celebration:
                    return Prompt(key, "Block finished", GazeNote(s) ?? "The questionnaire will appear in the headset.");
                case PilotPhase.Questionnaire:
                    return Prompt(key, "Question " + session.VisibleQuestionNumber,
                        "The participant rates each statement in the headset and confirms with the trigger.");
                case PilotPhase.Rest:
                    if (session.RestRemaining > 0)
                        return Prompt(key, "Rest break", "Minimum rest remaining", timer: session.RestRemaining, total: session.Configuration.MinimumRestSeconds);
                    return Prompt(key, "Rest complete", "Continue when the participant is ready.", PilotCommand.Continue, "Continue");
                case PilotPhase.TaskComplete:
                    return Prompt(key, "Task complete", "The next task begins with its own tutorial.", PilotCommand.Continue, "Next tutorial");
                default: return Prompt(key, "Please wait", "Checking the next step.");
            }
        }

        static PilotCommand Prompt(string key, string title, string message, PilotCommand command = PilotCommand.None,
            string label = null, bool enabled = true, string secondary = null, double timer = -1, double total = 1)
        {
            Text(72, 262, 543, 36, key, 16, Blue, true);
            Text(71, 309, 548, 50, title, 30, Ink, true);
            if (message != null && message.Length > 155) message = message.Substring(0, 132) + "...  See Details.";
            Text(72, 361, 541, 91, message, 18, enabled ? Muted : Warn);
            if (command != PilotCommand.None && Button(72, 473, 266, 56, label, Blue, enabled, size: 18)) return command;
            if (secondary != null && Button(352, 473, 264, 56, secondary)) return PilotCommand.Continue;
            if (timer >= 0)
            {
                var t = TimeSpan.FromSeconds(Math.Ceiling(timer));
                Text(72, 457, 141, 65, t.ToString(@"mm\:ss"), 34, Ink, true);
                Box(211, 485, 402, 10, Paper);
                float width = 402 * Mathf.Clamp01((float)(timer / total));
                if (width > 0) Box(211, 485, width, 10, Green);
            }
            return PilotCommand.None;
        }

        PilotCommand Confirm(PilotRunState s)
        {
            bool withdraw = page == Page.ConfirmWithdrawal;
            if (withdraw && s.Ended) { page = Page.Main; return PilotCommand.None; }
            Panel(172, 174, 696, 342);
            Text(211, 214, 610, 58, withdraw ? "Withdraw from this session?" : "Close Vive-Study?", 31, Ink, true);
            Text(211, 275, 607, 110, s.Operator ? "Closing the room ends this connection and can interrupt the other computer." :
                s.Ended && s.Writing ? "The writer is still finishing. Closing now may leave incomplete files." :
                "This stops the current session. Data already recorded stays on this computer. You cannot resume this session.", 20, Muted);
            if (Button(212, 416, 245, 55, "Cancel")) page = Page.Main;
            if (Button(478, 416, 349, 55, withdraw ? "Confirm withdrawal" : "Close application", Red))
            {
                page = Page.Main;
                return withdraw ? PilotCommand.Withdraw : PilotCommand.Exit;
            }
            return PilotCommand.None;
        }

        PilotCommand Details(PilotRunState s)
        {
            Text(42, 97, 860, 53, "Session details", 30, Ink, true);
            Panel(42, 167, 956, 393);
            string info = "Room     " + s.RoomInfo + "\n\nHeadset     " + s.HeadDetail;
            if (!s.Operator) info += "\n\nController     " + s.Controller;
            info += "\n\nEye tracking     " + s.EyeInfo;
            if (s.PeerPose) info += "\n\nRemote gaze     " + (s.PeerEye ? "Valid" : "Head direction only");
            string note = GazeNote(s);
            if (note != null) info += "\n\n" + note;
            if (s.Session != null)
            {
                var q = s.Session;
                info += "\n\nLive requires both eye signals before starting. Missing gaze during a block uses head direction. " +
                    "A continuous gap of " + q.Configuration.LiveEyeLossSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                    " s flags the block and excludes the clip. The task continues.";
                info += "\n\nAssignment     Slot " + q.Configuration.EnrollmentSlot +
                    "   /   " + PilotStudySetup.TaskLabel(q.Task) + "   /   " + q.Phase +
                    (q.Condition.HasValue ? "   /   " + PilotSetupPanel.ConditionLabel(q.Condition.Value) + "   /   Attempt " + q.BlockAttempt : "") +
                    "\n\nCSV     " + s.Writer + (s.Output == null ? "" : "\n" + s.Output);
                if (s.Ended) info += "\n\nEnd reason     " + q.EndReason;
            }
            if (!string.IsNullOrEmpty(s.Notice)) info += "\n\nLast notice     " + s.Notice;
            float h = Mathf.Max(337, Height(info, 858, 18) + 12);
            scroll = GUI.BeginScrollView(new Rect(69, 192, 903, 341), scroll, new Rect(0, 0, 864, h));
            Text(0, 0, 858, h, info, 18, Ink, false, TextAnchor.UpperLeft);
            GUI.EndScrollView();
            if (Button(42, 592, 156, 52, "Overview")) page = Page.Main;
            if (s.Output != null && Button(222, 592, 208, 52, "Copy CSV path"))
                GUIUtility.systemCopyBuffer = s.Output;
            if (s.CsvClosed && Button(800, 592, 198, 52, "Open CSV", Blue)) return PilotCommand.OpenCsv;
            return PilotCommand.None;
        }
    }
}
#endif
