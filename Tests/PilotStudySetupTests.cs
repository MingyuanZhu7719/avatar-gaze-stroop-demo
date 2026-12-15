using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AvatarStroop.Core;
using AvatarStroop.Runtime;

namespace AvatarStroop.Tests
{
    public static class PilotStudySetupTests
    {
        const string Frame = "classroom-v1";
        const string Room = "AB23CD45";

        static void WriteClip(string path, PilotTask task, bool validEyes = true, int step = 1, string frame = Frame)
        {
            var metadata = new YokedClipMetadata("recording", "P002", "source", "R01", task.ToString(), frame, 1);
            using (var writer = new StreamWriter(path))
            {
                writer.WriteLine(YokedClipMetadata.SchemaVersion);
                writer.WriteLine(YokedTrajectoryFile.Header(metadata));
                writer.WriteLine(YokedTrajectoryFile.Columns);
                for (int i = 0; i <= 4; i += step)
                    writer.WriteLine(YokedTrajectoryFile.Row(new YokedTrajectorySample(i, i / 4.0,
                        new Vec3(0, 1, 0), Rotation.Identity, new Vec3(0, 0, 1), true, validEyes)));
                writer.WriteLine("completed," + (4 / step + 1) + ",1");
            }
        }

        static void Reject(PilotStudySetup form, string reason, string frame = Frame)
        {
            PilotPreparedStudy prepared;
            string issue;
            Check.True(!form.TryPrepare(frame, out prepared, out issue));
            Check.True(prepared == null, "A failed preparation must not expose partial assignments.");
            Check.True(issue != null && issue.Contains(reason), issue ?? "Expected a specific setup error.");
        }

        static void RejectSheet(string path, string id = "P023")
        {
            Check.True(!PilotAssignmentSheet.TryFind(path, id, out var draft, out var issue));
            Check.True(draft == null && !String.IsNullOrWhiteSpace(issue));
            Check.True(!issue.Contains(id) && !issue.Contains("P023") && !issue.Contains("R99") &&
                !issue.Contains("secret") && !issue.Contains(Path.GetFileName(path)));
        }

        public static void Register(TestSuite suite)
        {
            const string header = "participant_id,slot,observer_id,mode,block_seconds," +
                "InkColour,WordMeaning,SameDirection,OppositeDirection,VisualSearch\n";
            const string source = "P023,7,R99,SourceLibrary,120,,Live,Live,,Live\n";
            suite.Run("Only complete anonymous IDs suggest a zero-based enrollment slot", () => {
                Check.Equal("0", PilotStudySetup.SuggestedSlot("P001"));
                Check.Equal("22", PilotStudySetup.SuggestedSlot(" p023 "));
                Check.Equal("998", PilotStudySetup.SuggestedSlot("P999"));
                foreach (string id in new[] { null, "", "P", "P01", "P000", "P1000", "A023", "P-01" })
                    Check.Equal("", PilotStudySetup.SuggestedSlot(id));
            });

            suite.Run("Manual slot overrides survive preview and preparation", () => {
                var form = new PilotStudySetup {
                    ParticipantId = "P023", EnrollmentSlot = "43", SourceLibraryOnly = true, RoomCode = Room
                };
                Check.Equal("22", PilotStudySetup.SuggestedSlot(form.ParticipantId));
                Check.True(form.TryPreview(out var preview, out var issue), issue);
                Check.Equal(43, preview.EnrollmentSlot);
                Check.True(form.TryPrepare(Frame, out var prepared, out issue), issue);
                Check.Equal(43, prepared.Configuration.EnrollmentSlot);
            });

            suite.Run("Assignment lookup creates a fresh draft without a room or implicit slot", () => {
                string path = Path.GetTempFileName();
                try
                {
                    File.WriteAllText(path, header + source +
                        "p987,31,R01,Study,75.5,\"素材/ink,1.yoked.csv\",,,clips\\opposite.yoked.csv,\n",
                        new System.Text.UTF8Encoding(true));
                    Check.True(PilotAssignmentSheet.TryFind(path, " P987 ", out var study, out var issue), issue);
                    Check.True(issue == null && study.RoomCode == "" && !study.SourceLibraryOnly);
                    Check.Equal("P987", study.ParticipantId);
                    Check.Equal("31", study.EnrollmentSlot);
                    Check.Equal("75.5", study.BlockSeconds);
                    Check.True(study.Tasks.SequenceEqual(new[] { true, false, false, true, false }));
                    string folder = Path.GetDirectoryName(path);
                    Check.Equal(Path.Combine(folder, "素材", "ink,1.yoked.csv"), study.ClipPaths[0]);
                    Check.Equal(Path.Combine(folder, "clips", "opposite.yoked.csv"), study.ClipPaths[3]);
                    study.RoomCode = Room;
                    Check.True(PilotAssignmentSheet.TryFind(path, "p023", out var live, out issue), issue);
                    Check.True(live.RoomCode == "" && live.SourceLibraryOnly && live.ObserverId == "R99");
                    Check.Equal("22", PilotStudySetup.SuggestedSlot(live.ParticipantId));
                    live.RoomCode = Room;
                    Check.True(live.TryPrepare(Frame, out var prepared, out issue), issue);
                    Check.Equal(7, prepared.Configuration.EnrollmentSlot);
                    Check.True(live.Tasks.SequenceEqual(new[] { false, true, true, false, true }));
                    Check.True(live.ClipPaths.All(String.IsNullOrEmpty));
                    RejectSheet(path, "P000");
                    RejectSheet(path, "P003");
                }
                finally { File.Delete(path); }
            });

            suite.Run("Assignment lookup defers clip access and validation until preparation", () => {
                string path = Path.GetTempFileName(), clip = path + ".yoked.csv";
                try
                {
                    File.WriteAllText(path, header + "P023,1,R01,Study,1,,,,,\"" + Path.GetFileName(clip) + "\"");
                    Check.True(PilotAssignmentSheet.TryFind(path, "P023", out var draft, out var issue), issue);
                    Reject(draft, "room code");
                    draft.RoomCode = Room;
                    Reject(draft, "Visual search");
                    WriteClip(clip, PilotTask.VisualSearch);
                    Check.True(draft.TryPrepare(Frame, out var study, out issue), issue);
                    Check.True(study.Clips.ContainsKey(PilotTask.VisualSearch));
                }
                finally { File.Delete(clip); File.Delete(path); }
            });

            suite.Run("Assignment lookup rejects malformed or duplicate rows beyond a valid match", () => {
                string path = Path.GetTempFileName();
                try
                {
                    foreach (string row in new[] {
                        " p023 ,2,R01,SourceLibrary,1,Live,,,,", "P999,2,R01,SourceLibrary,1,Live,,,",
                        "P999,2,R01,SourceLibrary,1,Live,,,,,", "P999,2,R01,SourceLibrary,1,,,,,",
                        "P999,2,R01,SourceLibrary,1,secret.yoked.csv,,,,", "P999,2,R01,Unknown,1,Live,,,,",
                        "P999,2,R01,Study,1,\"secret.yoked.csv,,,,", "P999,2,R01,Study,1,\"secret\".yoked.csv,,,,",
                        "P999,2,R01,Study,1,Live,,,,", "P000,2,R01,SourceLibrary,1,Live,,,,",
                        "P999,,R01,SourceLibrary,1,Live,,,,", "P999,-2,R01,SourceLibrary,1,Live,,,,",
                        "P999,2,=R01,SourceLibrary,1,Live,,,,", "P999,2,R01,SourceLibrary,NaN,Live,,,,"
                    })
                    {
                        File.WriteAllText(path, header + source + row);
                        RejectSheet(path);
                    }
                    File.WriteAllText(path, header.Replace("WordMeaning", "VisualSearch") + source);
                    RejectSheet(path);
                    File.WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(header + source)
                        .Concat(new byte[] { 0xff }).ToArray());
                    RejectSheet(path);
                }
                finally { File.Delete(path); }
                RejectSheet(path);
            });

            suite.Run("Assignment paths stay local to the sheet on Windows and Linux", () => {
                string path = Path.GetTempFileName();
                try
                {
                    foreach (string prefix in new[] { "../", @"clips\..\", "clips/../", "/", @"\\host\share\",
                        @"C:\clips\", "C:", "https://host/", "file:", "bad:", "AUX/", "LPT3.", "a./",
                        "@", "=", "+", "-", "bad\0", "bad\t", "a*/" })
                    {
                        File.WriteAllText(path, header + "P023,7,R99,Study,120," + prefix + "secret.yoked.csv,,,,");
                        RejectSheet(path);
                    }
                }
                finally { File.Delete(path); }
            });

            suite.Run("Study setup identifies the field blocking preparation", () => {
                var form = new PilotStudySetup { ParticipantId = "P000" };
                Reject(form, "participant ID");
                form.ParticipantId = "P999";
                foreach (string slot in new[] { "-1", "1.5", "1000000" })
                {
                    form.EnrollmentSlot = slot;
                    Reject(form, "enrollment slot");
                }
                form.EnrollmentSlot = "999999";
                form.ObserverId = "=R01";
                Reject(form, "observer ID");
                form.ObserverId = "R01";
                form.Tasks[0] = false;
                Reject(form, "Select at least one task");
                form.Tasks[(int)PilotTask.VisualSearch] = true;
                foreach (string duration in new[] { "NaN", "Infinity", "3600.1", "0", "1,5" })
                {
                    form.BlockSeconds = duration;
                    Reject(form, "block duration");
                }
                form.BlockSeconds = "3600";
                form.ClipPaths[(int)PilotTask.VisualSearch] = " \"\" ";
                Reject(form, "Visual search");
            });

            suite.Run("Study preview follows protocol task, block and list order before pairing or clip assignment", () => {
                var form = new PilotStudySetup { ParticipantId = " p023 ", BlockSeconds = "75.5" };
                var tasks = (PilotTask[])Enum.GetValues(typeof(PilotTask));
                Check.Equal(tasks.Length, form.Tasks.Length);
                Check.Equal(tasks.Length, form.ClipPaths.Length);
                foreach (var task in tasks) form.Tasks[(int)task] = true;
                for (int slot = 0; slot < 10; ++slot)
                {
                    form.EnrollmentSlot = slot.ToString();
                    var protocol = new PilotConfiguration("P023", slot, tasks);
                    PilotConfiguration preview;
                    string issue;
                    Check.True(form.TryPreview(out preview, out issue), issue);
                    Check.Equal("P023", preview.ParticipantId);
                    Check.Near(75.5, preview.BlockSeconds);
                    Check.True(protocol.Tasks.SequenceEqual(preview.Tasks));
                    foreach (var task in tasks)
                    {
                        Check.True(protocol.Conditions(task).SequenceEqual(preview.Conditions(task)));
                        Check.True(protocol.ListIndices(task).SequenceEqual(preview.ListIndices(task)));
                    }
                }
                Check.True(form.ClipsIssue() != null && form.RoomIssue() != null);
            });

            suite.Run("Study setup validates room before opening files and preserves Live-only settings", () => {
                var form = new PilotStudySetup {
                    ObserverId = " R01 ", ShowHints = false, ShowPadColours = false, AllowReplacement = false
                };
                form.ClipPaths[0] = "bad\0path";
                form.RoomCode = "AB23CD40";
                Reject(form, "room code");
                form.RoomCode = " ab23-cd45 ";
                Reject(form, "Ink colour");
                form.SourceLibraryOnly = true;
                PilotPreparedStudy first, next;
                string issue;
                Check.True(form.TryPrepare(Frame, out first, out issue), issue);
                Check.True(form.TryPrepare(Frame, out next, out issue), issue);
                var config = first.Configuration;
                Check.True(config.SessionId != next.Configuration.SessionId);
                Check.Equal(Room, first.RoomCode);
                Check.Equal("R01", first.ObserverId);
                Check.Equal(0, first.Clips.Count);
                Check.True(config.SourceLibraryOnly && !config.ShowHints && !config.ShowPadColours && !config.AllowReplacement);
                Check.True(config.Conditions(PilotTask.InkColour).SequenceEqual(new[] { PilotCondition.Live }));
            });

            suite.Run("Study preparation loads only assigned clips by task and freezes a complete snapshot", () => {
                var form = new PilotStudySetup { RoomCode = Room, EnrollmentSlot = "1", BlockSeconds = "1" };
                form.Tasks[(int)PilotTask.VisualSearch] = true;
                string ink = Path.GetTempFileName(), search = Path.GetTempFileName();
                try
                {
                    WriteClip(ink, PilotTask.InkColour);
                    WriteClip(search, PilotTask.VisualSearch);
                    form.ClipPaths[(int)PilotTask.WordMeaning] = "unused\0path";
                    form.ClipPaths[(int)PilotTask.InkColour] = " \"" + ink + "\" ";
                    form.ClipPaths[(int)PilotTask.VisualSearch] = search;
                    PilotPreparedStudy prepared;
                    string issue;
                    Check.True(form.TryPrepare(Frame, out prepared, out issue), issue);
                    Check.Equal(PilotTask.VisualSearch, prepared.Configuration.Tasks[0]);
                    Check.Equal(2, prepared.Clips.Count);
                    foreach (PilotTask task in prepared.Configuration.Tasks)
                    {
                        Check.Equal(task.ToString(), prepared.Clips[task].Metadata.TaskId);
                        Check.Equal(64, prepared.Clips[task].SourceSha256.Length);
                        Check.Equal(4, prepared.Configuration.Conditions(task).Length);
                    }
                    File.WriteAllText(ink, "unfinished");
                    Reject(form, "Ink colour");
                    form.ParticipantId = "P004";
                    form.Tasks[0] = false;
                    form.ClipPaths[0] = "";
                    Check.Equal("P001", prepared.Configuration.ParticipantId);
                    Check.Equal(5, prepared.Clips[PilotTask.InkColour].Samples.Count);
                    Check.Throws<NotSupportedException>(() =>
                        ((IDictionary<PilotTask, YokedTrajectory>)prepared.Clips).Clear());
                }
                finally { File.Delete(ink); File.Delete(search); }
            });

            suite.Run("Closer pilot stations reject old world poses and accept new Live sources", () => {
                var form = new PilotStudySetup { RoomCode = Room, BlockSeconds = "1", ParticipantId = "P001" };
                string path = Path.GetTempFileName();
                try
                {
                    form.ClipPaths[0] = path;
                    WriteClip(path, PilotTask.InkColour, frame: "development-classroom-centered-reference-v4");
                    Reject(form, "station layout", PilotConfiguration.TrackingFrame);
                    WriteClip(path, PilotTask.InkColour, frame: PilotConfiguration.TrackingFrame);
                    Check.True(form.TryPrepare(PilotConfiguration.TrackingFrame, out var study, out var issue), issue);
                    Check.Equal("seminar-close-pair-v1", study.Clips[PilotTask.InkColour].Metadata.CoordinateFrameId);
                }
                finally { File.Delete(path); }
            });

            suite.Run("Study preparation enforces recipient, task, observer, frame, duration and tracking rules", () => {
                var form = new PilotStudySetup { RoomCode = Room, BlockSeconds = "1", ParticipantId = "p002" };
                string path = Path.GetTempFileName();
                try
                {
                    form.ClipPaths[0] = path;
                    WriteClip(path, PilotTask.InkColour);
                    Reject(form, "another participant");
                    form.ParticipantId = "P001";
                    Reject(form, "coordinate frame", "other-classroom");
                    form.ObserverId = "R02";
                    Reject(form, "observer");
                    form.ObserverId = "R01";
                    form.BlockSeconds = "2";
                    Reject(form, "too short");
                    form.BlockSeconds = "1";
                    WriteClip(path, PilotTask.WordMeaning);
                    Reject(form, "task");
                    WriteClip(path, PilotTask.InkColour, step: 2);
                    Reject(form, "gap");
                    WriteClip(path, PilotTask.InkColour, validEyes: false);
                    Reject(form, "invalid-eye");
                }
                finally { File.Delete(path); }
            });
        }
    }
}
