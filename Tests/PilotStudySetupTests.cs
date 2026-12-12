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

        static void WriteClip(string path, PilotTask task, bool validEyes = true, int step = 1)
        {
            var metadata = new YokedClipMetadata("recording", "P002", "source", "R01", task.ToString(), Frame, 1);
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

        public static void Register(TestSuite suite)
        {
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
