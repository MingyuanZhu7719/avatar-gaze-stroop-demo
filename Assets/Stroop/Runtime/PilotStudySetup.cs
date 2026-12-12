using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // Editable participant-station form. Indices always refer to PilotTask, even
    // when the enrollment slot puts the selected tasks in a different order.
    public sealed class PilotStudySetup
    {
        public string ParticipantId = "P001";
        public string EnrollmentSlot = "0";
        public string ObserverId = "R01";
        public string BlockSeconds = "120";
        public string RoomCode = "";
        public bool SourceLibraryOnly;
        public bool ShowHints = true;
        public bool ShowPadColours = true;
        public bool AllowReplacement = true;
        public readonly bool[] Tasks = { true, false, false, false, false };
        public readonly string[] ClipPaths = { "", "", "", "", "" };

        public static string TaskLabel(PilotTask task)
        {
            switch (task)
            {
                case PilotTask.InkColour: return "Ink colour";
                case PilotTask.WordMeaning: return "Word meaning";
                case PilotTask.SameDirection: return "Same direction";
                case PilotTask.OppositeDirection: return "Opposite direction";
                case PilotTask.VisualSearch: return "Visual search";
                default: throw new ArgumentOutOfRangeException("task");
            }
        }

        public string IdentityIssue() { return ParseIdentity(out _); }
        public string TasksIssue() { return ParseTasks(out _); }
        public string RoomIssue() { return ParseRoom(out _); }

        string ParseIdentity(out int slot)
        {
            slot = 0;
            if (!ParticipantAssignment.TryCreate(ParticipantId, TaskKind.Stroop, ResponseRule.InkColor, out _))
                return "Enter an anonymous participant ID from P001 to P999.";
            if (!Int32.TryParse(EnrollmentSlot, NumberStyles.Integer, CultureInfo.InvariantCulture, out slot) ||
                slot < 0 || slot > 999999)
                return "Enter a whole enrollment slot from 0 to 999999. Use 0 for the first assignment.";
            try { YokedClipMetadata.Token(ObserverId?.Trim(), "observerId"); }
            catch (ArgumentException)
            {
                return "Enter an observer ID such as R01. Start with a letter or digit and use up to 160 characters without spaces.";
            }
            return null;
        }

        string ParseTasks(out double seconds)
        {
            seconds = 0;
            if (Array.IndexOf(Tasks, true) < 0) return "Select at least one task.";
            if (!Double.TryParse(BlockSeconds, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) ||
                !PilotConfiguration.Finite(seconds) || seconds < 1 || seconds > 3600)
                return "Enter a block duration from 1 to 3600 seconds. The standard duration is 120 seconds.";
            return null;
        }

        string ParseRoom(out string code)
        {
            try { code = ViveWozPhotonSession.NormalizeRoomCode(RoomCode); }
            catch (ArgumentException)
            {
                code = null;
                return "Enter the 8-character room code from the Operator. Codes exclude I, O, 0 and 1.";
            }
            return null;
        }

        string ClipPath(int index) { return (ClipPaths[index] ?? "").Trim().Trim('"'); }

        public string ClipsIssue()
        {
            if (SourceLibraryOnly) return null;
            for (int i = 0; i < Tasks.Length; ++i)
                if (Tasks[i] && String.IsNullOrWhiteSpace(ClipPath(i)))
                    return "Assign a Yoked clip for " + TaskLabel((PilotTask)i) + ".";
            return null;
        }

        // Preview uses the real counterbalancing algorithm without allocating a
        // new session ID on every redraw. No room or replay files are required.
        public bool TryPreview(out PilotConfiguration configuration, out string issue)
        {
            return TryConfigure("pilot-setup-preview", out configuration, out issue);
        }

        bool TryConfigure(string sessionId, out PilotConfiguration configuration, out string issue)
        {
            configuration = null;
            int slot;
            issue = ParseIdentity(out slot);
            if (issue != null) return false;
            double seconds;
            issue = ParseTasks(out seconds);
            if (issue != null) return false;
            var selected = new List<PilotTask>();
            for (int i = 0; i < Tasks.Length; ++i)
                if (Tasks[i]) selected.Add((PilotTask)i);
            configuration = new PilotConfiguration(ParticipantId, slot, selected, blockSeconds: seconds,
                showHints: ShowHints, showPadColours: ShowPadColours, sessionId: sessionId,
                sourceLibraryOnly: SourceLibraryOnly, allowReplacement: AllowReplacement);
            return true;
        }

        // Read explicitly assigned files only after every form step is valid.
        // The caller owns network setup, device startup and output creation.
        public bool TryPrepare(string geometryVersion, out PilotPreparedStudy prepared, out string issue)
        {
            prepared = null;
            PilotConfiguration config;
            if (!TryConfigure(null, out config, out issue)) return false;
            issue = ClipsIssue();
            if (issue != null) return false;
            string code;
            issue = ParseRoom(out code);
            if (issue != null) return false;

            string observer = ObserverId.Trim();
            var clips = new Dictionary<PilotTask, YokedTrajectory>();
            if (!config.SourceLibraryOnly)
            {
                foreach (PilotTask task in config.Tasks)
                {
                    YokedTrajectory clip;
                    issue = LoadClip(ClipPath((int)task), task, geometryVersion, observer, config, out clip);
                    if (issue != null)
                    {
                        issue = TaskLabel(task) + " clip. " + issue;
                        return false;
                    }
                    clips.Add(task, clip);
                }
            }
            prepared = new PilotPreparedStudy(config, observer, code, clips);
            return true;
        }

        static string LoadClip(string path, PilotTask task, string geometryVersion, string observer,
            PilotConfiguration config, out YokedTrajectory clip)
        {
            clip = null;
            try
            {
                clip = YokedTrajectoryFile.Load(path);
                clip.Metadata.ValidateRecipient(config.ParticipantId, task.ToString(), geometryVersion, config.BlockSeconds);
                if (!String.Equals(clip.Metadata.ObserverId, observer, StringComparison.Ordinal))
                    return "Choose a recording made by the assigned observer.";
                clip.ValidatePilotSource(.3, config.LiveEyeLossSeconds);
                return null;
            }
            catch (InvalidOperationException error) { return error.Message; }
            catch (InvalidDataException error) { return error.Message; }
            catch (Exception error) when (error is UnauthorizedAccessException || error is System.Security.SecurityException)
            { return "Access denied. Choose a readable recording file."; }
            catch (IOException) { return "Cannot open the file. Check the path and close any active writer."; }
            catch (Exception error) when (error is FormatException || error is OverflowException ||
                error is ArgumentException || error is NotSupportedException)
            { return "Check the file path and choose a completed Live recording in Yoked format."; }
        }
    }

    // A successful preparation freezes the assignments. Editing the draft
    // cannot change the observer, room, schedule or loaded clips mid-session.
    public sealed class PilotPreparedStudy
    {
        public PilotConfiguration Configuration { get; private set; }
        public string ObserverId { get; private set; }
        public string RoomCode { get; private set; }
        public IReadOnlyDictionary<PilotTask, YokedTrajectory> Clips { get; private set; }

        internal PilotPreparedStudy(PilotConfiguration configuration, string observerId, string roomCode,
            Dictionary<PilotTask, YokedTrajectory> clips)
        {
            Configuration = configuration;
            ObserverId = observerId;
            RoomCode = roomCode;
            Clips = new ReadOnlyDictionary<PilotTask, YokedTrajectory>(clips);
        }
    }
}
