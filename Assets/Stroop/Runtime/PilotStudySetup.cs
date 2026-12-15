using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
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

        // Optional UI default only. Preview and preparation always use the
        // explicit enrollment slot, including manual and sheet assignments.
        public static string SuggestedSlot(string participantId)
        {
            if (!ParticipantAssignment.TryCreate(participantId, TaskKind.Stroop, ResponseRule.InkColor,
                out var assignment)) return "";
            int number = Int32.Parse(assignment.ParticipantId.Substring(1), CultureInfo.InvariantCulture);
            return (number - 1).ToString(CultureInfo.InvariantCulture);
        }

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
                if (geometryVersion == PilotConfiguration.TrackingFrame && clip.Metadata.CoordinateFrameId != geometryVersion)
                    return "The clip uses a different coordinate frame. Choose a Live clip recorded with the current station layout.";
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

    // An explicit local lookup populates a new draft only. Validate the entire
    // sheet before exposing a match, including duplicates after the target row.
    public static class PilotAssignmentSheet
    {
        public const string Header = "participant_id,slot,observer_id,mode,block_seconds," +
            "InkColour,WordMeaning,SameDirection,OppositeDirection,VisualSearch";
        static readonly string[] Columns = Header.Split(',');

        public static bool TryFind(string filePath, string participantId, out PilotStudySetup draft, out string issue)
        {
            draft = null;
            issue = "Enter an anonymous participant ID from P001 to P999.";
            if (!ParticipantAssignment.TryCreate(participantId, TaskKind.Stroop, ResponseRule.InkColor,
                out var wanted)) return false;

            const string readIssue = "Cannot read the assignment sheet. Check the local CSV file and UTF-8 encoding.";
            issue = readIssue;
            if (String.IsNullOrWhiteSpace(filePath)) return false;
            try
            {
                string fullPath = Path.GetFullPath(filePath);
                if (fullPath.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal)) return false;
                string directory = Path.GetDirectoryName(fullPath);
                PilotStudySetup match = null;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                using (var reader = new StreamReader(fullPath, new UTF8Encoding(false, true), false))
                {
                    if (reader.Peek() == '\uFEFF') reader.Read();
                    issue = "Check the assignment sheet header and column order.";
                    var fields = new string[Columns.Length];
                    if (!TrySplit(reader.ReadLine(), fields)) return false;
                    for (int i = 0; i < fields.Length; ++i)
                        if (fields[i] != Columns[i]) return false;
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (String.IsNullOrWhiteSpace(line)) continue;
                        issue = "Check the assignment sheet for malformed rows or missing fields.";
                        if (!TrySplit(line, fields)) return false;
                        if (!TryRow(fields, directory, out var row, out issue)) return false;
                        if (!seen.Add(row.ParticipantId))
                        {
                            issue = "Each participant ID must appear only once in the assignment sheet.";
                            return false;
                        }
                        if (row.ParticipantId == wanted.ParticipantId) match = row;
                    }
                }
                issue = "No assignment found. Check the participant ID and assignment sheet.";
                if (match == null) return false;
                draft = match;
                issue = null;
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                e is ArgumentException || e is NotSupportedException || e is System.Security.SecurityException)
            {
                issue = readIssue;
                return false;
            }
        }

        static bool TryRow(string[] cells, string directory, out PilotStudySetup row, out string issue)
        {
            row = new PilotStudySetup {
                ParticipantId = cells[0], EnrollmentSlot = cells[1], ObserverId = cells[2],
                SourceLibraryOnly = cells[3] == "SourceLibrary", BlockSeconds = cells[4]
            };
            issue = "Use Study or SourceLibrary in the assignment sheet mode column.";
            if (!row.SourceLibraryOnly && cells[3] != "Study") return false;
            for (int i = 0; i < row.Tasks.Length; ++i)
            {
                string value = cells[i + 5];
                row.Tasks[i] = value.Length != 0;
                if (!row.Tasks[i]) continue;
                if (row.SourceLibraryOnly)
                {
                    issue = "Use Live or an empty task cell for SourceLibrary assignments.";
                    if (value != "Live") return false;
                }
                else
                {
                    issue = "Use a relative .yoked.csv file under the assignment folder for each Study task.";
                    if (!TryLocalClip(directory, value, out row.ClipPaths[i])) return false;
                }
            }
            if (!row.TryPreview(out var preview, out issue)) return false;
            row.ParticipantId = preview.ParticipantId;
            issue = row.ClipsIssue();
            return issue == null;
        }

        // Windows path rules apply even when validating a sheet on another OS.
        // Do not open or probe replay files until the usual TryPrepare checks.
        static bool TryLocalClip(string directory, string value, out string path)
        {
            path = null;
            if (!value.EndsWith(".yoked.csv", StringComparison.OrdinalIgnoreCase) ||
                "=+-@".IndexOf(value[0]) >= 0 || value.IndexOfAny(new[] { ':', '<', '>', '"', '|', '?', '*' }) >= 0)
                return false;
            string[] parts = value.Replace('\\', '/').Split('/');
            foreach (string part in parts)
            {
                if (part.Length == 0 || part != part.Trim() || part.EndsWith(".", StringComparison.Ordinal))
                    return false;
                string device = part.Split('.')[0].TrimEnd().ToUpperInvariant();
                if (device == "CON" || device == "PRN" || device == "AUX" || device == "NUL" ||
                    (device.Length == 4 && (device.StartsWith("COM", StringComparison.Ordinal) ||
                        device.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".IndexOf(device[3]) >= 0))
                    return false;
            }
            path = Path.Combine(directory, String.Join(Path.DirectorySeparatorChar.ToString(), parts));
            return true;
        }

        // The analyzer CSV reader is not compiled into the Unity player.
        // Quoted cells may contain commas. No field accepts literal quotes or newlines.
        static bool TrySplit(string line, string[] fields)
        {
            if (line == null) return false;
            foreach (char c in line) if (Char.IsControl(c)) return false;
            int start = 0;
            for (int i = 0; i < fields.Length; ++i)
            {
                bool quoted = start < line.Length && line[start] == '"';
                if (quoted) ++start;
                int end = line.IndexOf(quoted ? '"' : ',', start);
                if (end < 0)
                {
                    if (quoted) return false;
                    end = line.Length;
                }
                string cell = line.Substring(start, end - start);
                if (cell.IndexOf('"') >= 0) return false;
                fields[i] = cell.Trim();
                if (quoted) ++end;
                if (i == fields.Length - 1) return end == line.Length;
                if (end == line.Length || line[end] != ',') return false;
                start = end + 1;
            }
            return false;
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
