#if STROOP_XR_PREVIEW
using System;
using System.Globalization;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;
using static AvatarStroop.Unity.PilotDesktop;

namespace AvatarStroop.Unity
{
    internal enum PilotCommand
    {
        None, Create, Join, Diagnostics, Validation, Exit, StartHeadset, ConfirmPeer, BeginBlock,
        Continue, RequestExam, BeginExam, Withdraw, OpenCsv, RetryRoom
    }

    // No XR, Photon or recorder access here. Navigating the wizard can only
    // edit the draft. A single explicit command crosses into the bootstrap.
    internal sealed class PilotSetupPanel
    {
        internal enum Page { Role, Tools, Session, Tasks, Clips, Review }
        internal Page Current { get; private set; }
        // Never silently assign P001 or reuse the first counterbalancing slot.
        internal readonly PilotStudySetup Draft = new PilotStudySetup { ParticipantId = "", EnrollmentSlot = "" };
        readonly string[] descriptions = {
            "Match the ink, ignore the word", "Read the word, ignore the ink",
            "Press in the arrow direction", "Press opposite to the arrow", "Point at the matching backpack"
        };
        static readonly string[] steps = { "Session", "Tasks", "Clips", "Review" };
        static readonly string[] librarySteps = { "Session", "Tasks", "Review" };
        PilotConfiguration preview;
        string error;
        Page beforeTools;

        internal void ReportError(string reason) { error = reason; }

        internal void Navigate(Page page)
        {
            if ((page == Page.Review || page == Page.Clips) && !Draft.TryPreview(out preview, out error)) return;
            if (page == Page.Tools) beforeTools = Current;
            Current = page;
            error = null;
            GUI.FocusControl(null);
            GUIUtility.keyboardControl = 0;
        }

        internal PilotCommand Draw(bool toolsAvailable)
        {
            Brand(Current == Page.Tools ? "Eye tools" : Current == Page.Role ? "Contingency pilot" : "Participant setup");
            if (toolsAvailable && Current == Page.Role && Button(770, 15, 130, 42, "Eye tools")) Navigate(Page.Tools);
            if (Button(914, 15, 84, 42, "Exit")) return PilotCommand.Exit;
            if (Current == Page.Role) return Roles();
            if (Current == Page.Tools) return Tools();

            Steps();
            Panel(42, 164, 956, 402);
            switch (Current)
            {
                case Page.Session:
                    Identity();
                    return Footer(Page.Role, "Choose tasks", Draft.IdentityIssue(), Page.Tasks);
                case Page.Tasks:
                    Tasks();
                    return Footer(Page.Session, Draft.SourceLibraryOnly ? "Review session" : "Assign clips",
                        Draft.TasksIssue(), Draft.SourceLibraryOnly ? Page.Review : Page.Clips);
                case Page.Clips:
                    Clips();
                    return Footer(Page.Tasks, "Review session", Draft.ClipsIssue(), Page.Review);
                default:
                    Review();
                    return Footer(Draft.SourceLibraryOnly ? Page.Tasks : Page.Clips, "Join room", Draft.RoomIssue(), null);
            }
        }

        PilotCommand Roles()
        {
            Text(42, 103, 900, 52, "Set up this computer", 37, Ink, true);
            Text(43, 159, 930, 34, "Choose a role for this session. Use a different role on the second computer.", 19, Muted);
            bool create = RoleCard(42, true);
            bool join = RoleCard(532, false);
            if (error == null)
                Text(43, 606, 950, 42, "Headset and recording stay off until you start them.", 16, Muted);
            else Text(43, 592, 950, 74, error, 16, Red, true);
            if (join) Navigate(Page.Session);
            return create ? PilotCommand.Create : PilotCommand.None;
        }

        static bool RoleCard(float x, bool op)
        {
            var accent = op ? Blue : Green;
            var region = new Rect(x, 222, 466, 358);
            bool hover = Hover(region);
            Panel(x, 222, 466, 358);
            if (hover)
            {
                Box(x, 222, 466, 358, accent, 16);
                Box(x + 2, 224, 462, 354, White, 14);
            }
            Box(x + 22, 244, 422, 116, op ? Sky : Mint, 11);
            if (op) Monitor(x + 233, 302); else Headset(x + 233, 302);
            Text(x + 27, 373, 400, 44, op ? "Operator" : "Participant", 29, Ink, true);
            Text(x + 28, 418, 406, 57, op ? "Host the room and observe the participant during Live blocks." :
                "Choose tasks, check the assigned order and join the operator's room.", 18, Muted);
            string label = op ? "Create room" : "Set up session";
            Box(x + 26, 498, 414, 56, hover ? Color.Lerp(accent, Ink, .16f) : accent, 10);
            Center(x + 26, 498, 414, 56, label, 19, White);
            Stroke(x + 400, 526, 17, 0, 2, White);
            Stroke(x + 410, 519, 7, 7, 2, White);
            Stroke(x + 410, 533, 7, -7, 2, White);
            return Click(region, label);
        }

        static void Monitor(float x, float y)
        {
            Box(x - 49, y - 39, 98, 68, Ink, 9);
            Box(x - 44, y - 34, 88, 56, White, 5);
            Box(x - 8, y + 27, 16, 11, Ink, 0);
            Box(x - 27, y + 37, 54, 5, Ink);
            Box(x - 10, y - 24, 20, 20, Blue, 10);
            Box(x - 20, y, 40, 15, Blue, 7);
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < 3; ++i)
                    Stroke(x + side * 62, y - 6 + (i - 1) * 12, side * 12, (i - 1) * 5, 4, Blue);
        }

        static void Headset(float x, float y)
        {
            Box(x - 47, y - 38, 94, 58, Ink, 23);
            Box(x - 39, y - 31, 78, 49, Mint, 17);
            Box(x - 8, y - 37, 16, 26, Ink, 3);
            Box(x - 70, y - 13, 140, 33, Green, 9);
            Box(x - 58, y - 22, 116, 59, Ink, 18);
            Box(x - 52, y - 16, 104, 47, White, 13);
            Box(x - 38, y - 5, 76, 26, Green, 13);
            Box(x - 26, y + 4, 8, 8, Mint, 4);
            Box(x + 18, y + 4, 8, 8, Mint, 4);
            Box(x - 11, y + 26, 22, 15, Ink, 7);
        }

        PilotCommand Tools()
        {
            Text(42, 108, 900, 54, "Check eye tracking", 36, Ink, true);
            Text(42, 164, 950, 36, "Run these checks before setting up a room. Return to setup when you finish.", 19, Muted);
            Panel(42, 232, 956, 142);
            Text(72, 252, 600, 43, "Nine-point grid", 25, Ink, true);
            Text(72, 298, 610, 54, "Inspect left and right eye signals and live gaze. No data file is created.", 18, Muted);
            if (Button(710, 275, 256, 54, "Open diagnostics", Blue)) return PilotCommand.Diagnostics;
            Panel(42, 397, 956, 142);
            Text(72, 417, 610, 43, "Fixed-target validation", 25, Ink, true);
            Text(72, 463, 610, 54, "Measure fixation accuracy against known targets. Results are saved to a separate local CSV.", 18, Muted);
            if (Button(710, 440, 256, 54, "Open validation", Blue)) return PilotCommand.Validation;
            if (Button(42, 599, 117, 49, "Back")) Navigate(beforeTools);
            return PilotCommand.None;
        }

        void Steps()
        {
            string[] names = Draft.SourceLibraryOnly ? librarySteps : steps;
            int current = Current == Page.Review ? names.Length - 1 : (int)Current - (int)Page.Session;
            float spacing = 815f / (names.Length - 1);
            for (int i = 0; i < names.Length; i++)
            {
                float x = 49 + spacing * i;
                if (i > 0) Box(x - spacing + 143, 117, spacing - 156, 2, i <= current ? Blue : Line);
                Box(x, 100, 36, 36, i < current ? Mint : i == current ? Blue : Rgb(0xDFE6EF), 18);
                if (i < current) Check(x + 12, 118, Green);
                else Center(x, 100, 36, 36, (i + 1).ToString(), 17, i == current ? White : Muted);
                Text(x + 47, 98, 103, 40, names[i], 18, i == current ? Blue : Muted, true);
                if (i < current && Click(new Rect(x, 98, 140, 40), names[i])) Navigate((Page)((int)Page.Session + i));
            }
        }

        PilotCommand Footer(Page back, string label, string issue, Page? next)
        {
            if (Button(42, 597, 118, 52, "Back")) Navigate(back);
            if (error != null || issue != null)
                Text(182, 574, 590, 99, error ?? issue, 16, error != null ? Red : Muted, true);
            if (Button(791, 597, 207, 52, label, Blue, issue == null))
            {
                if (!next.HasValue) return PilotCommand.Join;
                Navigate(next.Value);
            }
            return PilotCommand.None;
        }

        void Identity()
        {
            Text(70, 184, 860, 44, "Session details", 27, Ink, true);
            Text(70, 242, 263, 26, "Participant ID", 17, Ink, true);
            Text(380, 242, 260, 26, "Enrollment slot", 17, Ink, true);
            Text(686, 242, 276, 26, "Observer ID", 17, Ink, true);
            Draft.ParticipantId = Field(70, 277, 276, "Participant ID", Draft.ParticipantId).ToUpperInvariant();
            Draft.EnrollmentSlot = Field(380, 277, 272, "Enrollment slot", Draft.EnrollmentSlot);
            Draft.ObserverId = Field(686, 277, 282, "Observer ID", Draft.ObserverId);
            Text(70, 329, 285, 31, "Anonymous code, P001 to P999", 16, Muted);
            Text(380, 329, 296, 31, "First slot is 0. Keep it on retests.", 16, Muted);
            Text(686, 329, 288, 31, "Trained observer for Live clips", 16, Muted);
            Text(70, 378, 860, 32, "Session type", 17, Ink, true);
            if (Mode(70, !Draft.SourceLibraryOnly, "Study", "Four conditions per task. Requires one assigned Yoked clip for each task."))
                Draft.SourceLibraryOnly = false;
            if (Mode(530, Draft.SourceLibraryOnly, "Source library", "Live only. Record new observer motion for future Yoked sessions."))
                Draft.SourceLibraryOnly = true;
        }

        static bool Mode(float x, bool on, string title, string detail)
        {
            var r = new Rect(x, 417, 438, 120);
            Box(x, 417, 438, 120, on || Hover(r) ? Blue : Line, 12);
            Box(x + 2, 419, 434, 116, on ? Sky : White, 10);
            Box(x + 18, 436, 22, 22, on ? Blue : Muted, 11);
            Box(x + 20, 438, 18, 18, White, 9);
            if (on) Box(x + 24, 442, 10, 10, Blue, 5);
            Text(x + 53, 428, 355, 36, title, 20, on ? Blue : Ink, true);
            Text(x + 53, 468, 364, 57, detail, 17, Muted);
            return Click(r, title);
        }

        void Tasks()
        {
            Text(70, 182, 460, 42, "Choose tasks", 26, Ink, true);
            int count = 0;
            for (int i = 0; i < Draft.Tasks.Length; i++)
            {
                int y = 232 + 63 * i;
                string name = PilotStudySetup.TaskLabel((PilotTask)i);
                var r = new Rect(68, y, 430, 58);
                bool on = Draft.Tasks[i];
                Box(68, y, 430, 58, on ? Sky : Hover(r) ? Paper : White);
                Square(81, y + 18, on);
                Text(118, y + 4, 360, 25, name, 18, on ? Blue : Ink, true);
                Text(118, y + 29, 372, 24, descriptions[i], 16, Muted);
                if (Click(r, name)) Draft.Tasks[i] = !on;
                if (Draft.Tasks[i]) count++;
            }
            Box(519, 194, 1, 340, Line, 0);
            Text(545, 182, 419, 42, "Block settings", 23, Ink, true);
            Text(545, 234, 276, 46, "Seconds per formal block", 17, Ink, true);
            Draft.BlockSeconds = Field(827, 234, 135, "Seconds", Draft.BlockSeconds);
            Draft.ShowHints = Option(540, 304, 427, Draft.ShowHints, "Show instructions in exam and formal tasks");
            if (Draft.Tasks[(int)PilotTask.InkColour] || Draft.Tasks[(int)PilotTask.WordMeaning])
                Draft.ShowPadColours = Option(540, 349, 427, Draft.ShowPadColours, "Show trackpad colours in colour tasks");
            else
                Text(547, 349, 416, 40, "Trackpad colours apply only to colour tasks.", 16, Muted);
            Draft.AllowReplacement = Option(540, 394, 427, Draft.AllowReplacement, "Allow one retest per interrupted block");
            Box(544, 451, 420, 86, Mint);
            int blocks = count * (Draft.SourceLibraryOnly ? 1 : 4);
            string duration = Draft.TasksIssue() == null ? Duration(blocks, double.Parse(Draft.BlockSeconds,
                NumberStyles.Float, CultureInfo.InvariantCulture)) : "Check task settings";
            Text(562, 457, 390, 36, duration, 18, Green, true);
            Text(562, 492, 390, 37, "Excludes training, surveys, rest and retests.", 16, Ink);
        }

        static string Duration(int blocks, double seconds)
        {
            double total = blocks * seconds;
            return blocks + (blocks == 1 ? " block" : " blocks") + "   /   " +
                (total % 60 == 0 ? (total / 60).ToString("0") + " min" : total.ToString("0.###") + " s") + " of formal tasks";
        }

        void Clips()
        {
            Text(70, 179, 820, 42, "Assign Yoked clips", 26, Ink, true);
            Text(70, 221, 906, 32, "Choose completed Live recordings from another participant. You can also paste file paths.", 17, Muted);
            int y = 265;
            foreach (var task in preview.Tasks)
            {
                int index = (int)task;
                string title = PilotStudySetup.TaskLabel(task);
                Text(70, y, 188, 46, title, 17, Ink, true);
                string field = "Clip " + task;
                string value = Field(265, y, 568, field, Draft.ClipPaths[index], 16);
                if (value.Length > 0 && GUI.GetNameOfFocusedControl() != field)
                {
                    // A path can be much wider than the field. Keep the filename
                    // legible when unfocused, and the complete editable path on focus.
                    int start = Math.Max(value.LastIndexOf('/'), value.LastIndexOf('\\')) + 1;
                    string leaf = value.Substring(start).Trim('"');
                    Box(269, y + 4, 560, 38, White, 6);
                    Text(278, y + 4, 542, 38, leaf.Length <= 51 ? leaf : "..." + leaf.Substring(leaf.Length - 48), 16, Ink);
                }
                if (value != Draft.ClipPaths[index]) { error = null; Draft.ClipPaths[index] = value; }
                if (Button(847, y, 122, 46, "Browse"))
                {
                    GUI.FocusControl(null);
                    try
                    {
                        var path = PilotDesktopFiles.BrowseClip();
                        if (path != null) { Draft.ClipPaths[index] = path; error = null; }
                    }
                    catch (Exception ex) { error = ex.Message; }
                }
                y += 58;
            }
        }

        void Review()
        {
            Text(70, 182, 880, 44, "Review the assignment", 26, Ink, true);
            Text(70, 231, 891, 34, preview.ParticipantId + "    /    Slot " + preview.EnrollmentSlot +
                "    /    " + (preview.SourceLibraryOnly ? "Source library" : "Study") + "    /    " +
                Duration(preview.Tasks.Count * (preview.SourceLibraryOnly ? 1 : 4), preview.BlockSeconds), 18, Muted, true);
            int y = 276, n = 1;
            foreach (var task in preview.Tasks)
            {
                if (n % 2 == 1) Box(69, y, 900, 35, Paper, 6);
                Text(85, y, 245, 35, n++ + ".   " + PilotStudySetup.TaskLabel(task), 17, Ink, true);
                Text(336, y, 623, 35, string.Join("    /    ", Array.ConvertAll(preview.Conditions(task), ConditionLabel)), 17, Muted);
                y += 37;
            }
            Box(70, 470, 898, 1, Line, 0);
            Text(72, 484, 490, 27, "Operator room code", 18, Ink, true);
            Text(72, 512, 540, 30, preview.SourceLibraryOnly ?
                "A " + preview.LiveEyeLossSeconds.ToString("0.###", CultureInfo.InvariantCulture) +
                " s gaze gap excludes the clip. The task continues." :
                "Joining checks the clips and locks this assignment.", 16, Muted);
            string code = Field(628, 489, 338, "Room code", Draft.RoomCode, 22).ToUpperInvariant();
            if (code != Draft.RoomCode) { error = null; Draft.RoomCode = code; }
        }

        internal static string ConditionLabel(PilotCondition value)
        {
            switch (value)
            {
                case PilotCondition.Live: return "Live";
                case PilotCondition.Yoked: return "Yoked";
                case PilotCondition.SustainedGaze: return "Sustained gaze";
                case PilotCondition.NoAvatar: return "No avatar";
                default: throw new ArgumentOutOfRangeException(nameof(value));
            }
        }
    }
}
#endif
