#if STROOP_XR_PREVIEW
using System;
using System.Globalization;
using System.IO;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;
using static AvatarStroop.Unity.PilotDesktop;

namespace AvatarStroop.Unity
{
    internal enum PilotCommand
    {
        None, Create, Join, Diagnostics, Validation, Exit, RetryHeadset, ConfirmPeer,
        Withdraw, OpenCsv, RetryRoom
    }

    // No XR, Photon or recorder access here. Navigating the wizard can only
    // edit the draft. A single explicit command crosses into the bootstrap.
    internal sealed class PilotSetupPanel
    {
        internal enum Page { Role, Tools, Session, Tasks, Clips }
        internal Page Current { get; private set; }
        // Never silently assign P001 or reuse the first counterbalancing slot.
        internal readonly PilotStudySetup Draft = new PilotStudySetup { ParticipantId = "", EnrollmentSlot = "" };
        readonly string[] descriptions = {
            "Match the ink, ignore the word", "Read the word, ignore the ink",
            "Press in the arrow direction", "Press opposite to the arrow", "Point at the matching backpack"
        };
        PilotConfiguration preview;
        string error;
        Page beforeTools;

        internal void ReportError(string reason) { error = reason; }

        internal void Navigate(Page page)
        {
            if (page == Page.Session)
            {
                LoadStation();
                focusId = Current == Page.Role && String.IsNullOrEmpty(Draft.ParticipantId);
            }
            if (page == Page.Clips && !Draft.TryPreview(out preview, out error)) return;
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

            if (Current == Page.Session) return Session();
            Configure();
            if (Current == Page.Session) return PilotCommand.None;
            if (Current == Page.Tasks)
            {
                Tasks();
                Text(44, 580, 690, 78, Draft.TasksIssue() ??
                    "This PC remembers the observer and task settings after pairing. IDs, slots, rooms and clips stay out of saved settings.", 16, Muted);
                if (Button(789, 595, 209, 52, "Done", Blue, Draft.TasksIssue() == null)) Navigate(Page.Session);
            }
            else
            {
                Clips();
                Text(44, 580, 690, 78, error ?? Draft.ClipsIssue() ?? "The assigned files are validated when you join.", 16, error == null ? Muted : Red);
                if (Button(789, 595, 209, 52, "Done", Blue)) Navigate(Page.Session);
            }
            return PilotCommand.None;
        }

        PilotCommand Roles()
        {
            Text(42, 103, 900, 52, "Set up this computer", 37, Ink, true);
            Text(43, 159, 930, 34, "Choose a role for this session. Use a different role on the second computer.", 19, Muted);
            bool create = RoleCard(42, true);
            bool join = RoleCard(532, false);
            if (error == null)
                Text(43, 606, 950, 42, "Headsets start after pairing. Recording choices stay in the participant headset.", 16, Muted);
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
                "Enter the room code and check the assigned tasks.", 18, Muted);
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

        // Only researcher preferences cross sessions. The room, participant,
        // slot, replay files and both choices must always come from this session.
        [Serializable]
        sealed class Preferences
        {
            public string observer, seconds;
            public bool[] tasks;
            public bool library, hints, pad, retest;

            internal static Preferences From(PilotStudySetup d) => new Preferences {
                observer=d.ObserverId.Trim(), seconds=d.BlockSeconds, tasks=(bool[])d.Tasks.Clone(),
                library=d.SourceLibraryOnly, hints=d.ShowHints, pad=d.ShowPadColours, retest=d.AllowReplacement
            };

            internal void Apply(PilotStudySetup d)
            {
                if (tasks == null || tasks.Length != d.Tasks.Length) return;
                var check = new PilotStudySetup { ObserverId=observer, BlockSeconds=seconds };
                Array.Copy(tasks, check.Tasks, tasks.Length);
                if (check.IdentityIssue() != null || check.TasksIssue() != null) return;
                d.ObserverId=observer; d.BlockSeconds=seconds; d.SourceLibraryOnly=library;
                d.ShowHints=hints; d.ShowPadColours=pad; d.AllowReplacement=retest;
                Array.Copy(tasks,d.Tasks,tasks.Length);
            }
        }

        const string PreferenceKey = "ViveStudy.StationSettings.v1";
        Preferences defaults;
        string sheet, planIssue, appliedId;
        bool useSheet, hasSheet, focusId;
        internal void RememberSettings()
        {
            if (useSheet || Application.isEditor) return;
            try
            {
                PlayerPrefs.SetString(PreferenceKey, JsonUtility.ToJson(Preferences.From(Draft)));
                PlayerPrefs.Save();
            }
            catch (Exception) { Debug.LogWarning("Vive-Study could not save this computer's session settings."); }
        }

        void LoadStation()
        {
            if (defaults != null) return;
            if (!Application.isEditor)
            {
                try
                {
                    if (PlayerPrefs.HasKey(PreferenceKey))
                        JsonUtility.FromJson<Preferences>(PlayerPrefs.GetString(PreferenceKey))?.Apply(Draft);
                }
                catch (Exception) { Debug.LogWarning("Vive-Study could not read saved settings."); }
                sheet = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "session-plan.csv"));
                hasSheet = useSheet = File.Exists(sheet);
            }
            defaults = Preferences.From(Draft);
        }

        internal void UpdateIdentity(string value)
        {
            value = (value ?? "").Trim().ToUpperInvariant();
            if (value.Length == 3 && value[0] >= '0' && value[0] <= '9') value = "P" + value;
            if (Draft.ParticipantId == value) return;
            Draft.ParticipantId = value;
            // A new ID can never silently inherit the previous assignment.
            Draft.EnrollmentSlot = useSheet ? "" : PilotStudySetup.SuggestedSlot(value);
            Array.Clear(Draft.ClipPaths, 0, Draft.ClipPaths.Length);
            appliedId = error = planIssue = null;
            if (useSheet) LoadAssignment();
        }

        void LoadAssignment()
        {
            defaults.Apply(Draft);
            if (!useSheet || Draft.ParticipantId.Length != 4) return;
            if (!PilotAssignmentSheet.TryFind(sheet, Draft.ParticipantId, out var row, out planIssue)) return;
            appliedId = row.ParticipantId;
            Preferences.From(row).Apply(Draft);
            Draft.EnrollmentSlot = row.EnrollmentSlot;
            Array.Copy(row.ClipPaths, Draft.ClipPaths, row.ClipPaths.Length);
        }

        void Configure()
        {
            string title = useSheet ? "Session plan" : "Session settings";
            Text(42, 96, 650, 43, title, 29, Ink, true);
            if (Button(790, 97, 208, 44, "Back to session")) Navigate(Page.Session);
            Panel(42, 164, 956, 402);
        }

        PilotCommand Session()
        {
            string source = useSheet ? "From session-plan.csv" :
                (Draft.EnrollmentSlot == PilotStudySetup.SuggestedSlot(Draft.ParticipantId) ?
                    "Suggested from ID. Edit if needed." : "Manual slot. Check before joining.");
            Text(42, 94, 340, 42, "Participant session", 28, Ink, true);
            if (hasSheet && Button(365, 94, 200, 42, useSheet ? "Enter manually" : "Use session plan"))
            {
                if (!useSheet && Draft.IdentityIssue() == null && Draft.TasksIssue() == null) defaults = Preferences.From(Draft);
                bool keepAssignment = useSheet && appliedId != null && appliedId == Draft.ParticipantId;
                useSheet = !useSheet;
                appliedId = planIssue = error = null;
                if (!keepAssignment)
                {
                    Draft.EnrollmentSlot = useSheet ? "" : PilotStudySetup.SuggestedSlot(Draft.ParticipantId);
                    Array.Clear(Draft.ClipPaths, 0, Draft.ClipPaths.Length);
                    LoadAssignment();
                }
                GUI.FocusControl(null);
                return PilotCommand.None;
            }
            bool locked = useSheet;
            if (Mode(576, !Draft.SourceLibraryOnly, "Study", !locked)) { Draft.SourceLibraryOnly = false; error = null; }
            if (Mode(762, Draft.SourceLibraryOnly, "Source library", !locked)) { Draft.SourceLibraryOnly = true; error = null; }

            Panel(42, 147, 956, 124);
            Text(64, 154, 210, 29, "Participant ID", 17, Ink, true);
            Text(580, 154, 140, 29, "Slot", 17, Ink, true);
            Text(750, 154, 184, 29, "Observer", 17, Ink, true);
            Text(280, 154, 300, 29, "Room code", 17, Ink, true);
            UpdateIdentity(Field(64, 185, 195, "Participant ID", Draft.ParticipantId));
            string code = Field(280, 185, 278, "Room code", Draft.RoomCode, 22).ToUpperInvariant()
                .Trim().Replace("-", "").Replace(" ", "");
            if (code != Draft.RoomCode) { Draft.RoomCode = code; error = null; }
            if (locked)
            {
                Text(580, 186, 142, 44, Draft.EnrollmentSlot, 20, Blue, true);
                Text(750, 186, 196, 44, appliedId == null ? "" : Draft.ObserverId, 18, Blue, true);
            }
            else
            {
                Draft.EnrollmentSlot = Field(580, 185, 146, "Enrollment slot", Draft.EnrollmentSlot);
                Draft.ObserverId = Field(750, 185, 223, "Observer ID", Draft.ObserverId);
            }
            if (focusId && Event.current.type == EventType.Repaint)
            {
                focusId = false;
                GUI.FocusControl("Participant ID");
            }
            Text(64, 232, 205, 33, "P001 or 001", 16, Muted);
            Text(580, 232, 400, 33, source, 16, Muted);
            Text(280, 232, 273, 33, "8 characters from Operator", 16, Muted);

            Panel(42, 283, 956, 280);
            Text(64, 292, 300, 43, "Task order", 23, Ink, true);
            if (Button(775, 294, 198, 40, "Tasks and settings", null, !locked)) Navigate(Page.Tasks);
            bool valid = Draft.TryPreview(out preview, out var issue);
            if (valid && !Draft.SourceLibraryOnly &&
                Button(577, 294, 185, 40, locked ? "View clips" : "Assign clips")) Navigate(Page.Clips);
            if (valid)
            {
                string summary = preview.Tasks.Count + (preview.Tasks.Count == 1 ? " task" : " tasks") +
                    "   /   " + Draft.BlockSeconds + " s per block";
                Text(239, 294, 333, 40, summary, 17, Muted, true);
                int row = 0;
                foreach (var task in preview.Tasks)
                {
                    int y = 342 + 36 * row;
                    if ((row & 1) == 0) Box(63, y, 910, 35, Paper, 6);
                    Text(75, y, 201, 35, (++row) + ".  " + PilotStudySetup.TaskLabel(task), 16, Ink, true);
                    Text(284, y, 550, 35, string.Join("   /   ", Array.ConvertAll(preview.Conditions(task), ConditionLabel)), 16, Ink);
                    if (!Draft.SourceLibraryOnly)
                    {
                        bool set = !String.IsNullOrWhiteSpace(Draft.ClipPaths[(int)task]);
                        Text(833, y, 137, 35, set ? "Clip selected" : "Clip needed", 15, set ? Green : Warn, true);
                    }
                }
            }
            else
            {
                int row = 0;
                for (int i = 0; i < Draft.Tasks.Length; i++)
                    if (Draft.Tasks[i] && !locked)
                        Text(75, 342 + 36 * row++, 820, 35, PilotStudySetup.TaskLabel((PilotTask)i), 18, Ink, true);
                Text(locked ? 74 : 392, 343, 558, 116, locked ? "Enter a participant ID to load the assigned tasks and clips." :
                    "Enter your participant ID to preview the assigned order.", 18, Muted);
            }
            Text(66, 524, 905, 34, Draft.SourceLibraryOnly ?
                "Live only. Record source clips for later replay." :
                "Four conditions per task. Joining checks each assigned replay clip.", 16, Muted);

            if (GUI.changed) error = null;
            if (Button(42, 589, 112, 56, "Back")) Navigate(Page.Role);
            string blocker = planIssue ?? (locked && appliedId != Draft.ParticipantId ? "Enter the assigned participant ID." :
                issue ?? Draft.ClipsIssue() ?? Draft.RoomIssue());
            string note = error ?? blocker ?? "Both headsets start after the operator confirms. Recording choices stay in the headset.";
            Text(177, 568, 575, 102, note, 16, error != null || planIssue != null ? Red : Muted, true);
            if (Button(771, 589, 227, 56, "Join room", Green, blocker == null)) return PilotCommand.Join;
            return PilotCommand.None;
        }

        static bool Mode(float x, bool selected, string label, bool editable)
        {
            float w = x < 700 ? 176 : 236;
            var rect = new Rect(x, 94, w, 42);
            Box(x, 94, w, 42, selected ? Blue : Line, 10);
            if (!selected) Box(x+2, 96, w-4, 38, White, 9);
            Center(x, 94, w, 42, label, 17, selected ? White : Muted);
            return editable && Click(rect, label);
        }


        void Tasks()
        {
            Text(70, 182, 460, 42, "Choose tasks", 26, Ink, true);
            if (Button(310, 184, 86, 38, "All")) for (int i = 0; i < Draft.Tasks.Length; i++) Draft.Tasks[i] = true;
            if (Button(406, 184, 86, 38, "Clear")) Array.Clear(Draft.Tasks, 0, Draft.Tasks.Length);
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
            Text(70, 179, 820, 42, useSheet ? "Assigned Yoked clips" : "Assign Yoked clips", 26, Ink, true);
            Text(70, 221, 906, 32, useSheet ? "These files come from the session plan. Switch to manual entry to change them." : "Choose completed Live recordings from another participant. You can also paste file paths.", 17, Muted);
            int y = 265;
            foreach (var task in preview.Tasks)
            {
                int index = (int)task;
                string title = PilotStudySetup.TaskLabel(task);
                Text(70, y, 188, 46, title, 17, Ink, true);
                if (useSheet)
                {
                    string file = Path.GetFileName(Draft.ClipPaths[index]);
                    Text(265, y, 700, 46, file.Length > 68 ? "..." + file.Substring(file.Length - 65) : file, 16, Muted);
                    y += 58;
                    continue;
                }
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
