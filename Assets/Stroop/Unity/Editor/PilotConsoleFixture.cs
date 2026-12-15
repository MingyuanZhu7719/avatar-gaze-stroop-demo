#if UNITY_EDITOR && STROOP_XR_PREVIEW
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.IO;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEditor;
using UnityEngine;

namespace AvatarStroop.Unity.Editor
{
    // Batch Edit Mode, with graphics and without -quit. This exercises the
    // real IMGUI panels. Commands are observed, never dispatched to the rig.
    public static class PilotConsoleFixture
    {
        sealed class Clock : IClock
        {
            public double Now { get; set; }
            public string ClockId => "pilot-console-fixture";
        }

        static PilotConsoleWindow window;
        static IEnumerator script;
        static int lastPaint, checks;
        static double deadline;

        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("Pilot console: " + message);
            checks++;
        }

        public static void ValidateGui()
        {
            checks = 0;
            Require(Application.isBatchMode && !Application.isPlaying, "batch Edit Mode required");
            Require(SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null, "graphics required");
            window = ScriptableObject.CreateInstance<PilotConsoleWindow>();
            window.titleContent = new GUIContent("Pilot console fixture");
            window.minSize = new Vector2(500, 400);
            window.maxSize = new Vector2(1400, 1000);
            window.position = new Rect(30, 30, 1040, 680);
            script = Scenarios();
            lastPaint = -1;
            deadline = EditorApplication.timeSinceStartup + 90;
            window.ShowUtility();
            EditorApplication.update += Step;
        }

        static void Step()
        {
            try
            {
                if (window.Failure != null) throw window.Failure;
                if (EditorApplication.timeSinceStartup >= deadline) throw new TimeoutException("Pilot console repaint timeout");
                window.Repaint();
                if (window.Paint == lastPaint) return;
                if (script.MoveNext())
                {
                    // A SendEvent may have caused a synchronous repaint. Wait
                    // for another one after the synthetic state has changed.
                    lastPaint = window.Paint;
                    window.Repaint();
                    return;
                }
                Debug.Log("PILOT_CONSOLE_FIXTURE_PASSED checks=" + checks +
                    " sizes=800x525,1040x680 synthetic panels only, no commands dispatched");
                Finish(0);
            }
            catch (Exception ex) { Debug.LogException(ex); Finish(1); }
        }

        static void Finish(int result)
        {
            EditorApplication.update -= Step;
            if (window != null) window.Close();
            window = null;
            script = null;
            EditorApplication.Exit(result);
        }

        static void Page(string name)
        {
            Require(window.Page == name, "expected " + name + ", got " + window.Page);
        }

        static void Visible(string label, bool visible = true)
        {
            Require(window.Controls.ContainsKey(label) == visible, "unexpected action availability for " + label);
        }

        static void Mouse(EventType type, Vector2 point)
        {
            window.SendEvent(new Event { type = type, button = 0, mousePosition = point });
            if (window.Failure != null) throw window.Failure;
        }

        static Vector2 Down(string label)
        {
            Visible(label);
            var rect = window.Controls[label];
            Require(rect.xMin >= -1 && rect.yMin >= -1 && rect.xMax <= window.position.width + 1 &&
                rect.yMax <= window.position.height + 1, label + " outside the canvas: " + rect);
            Require(window.Commands.Count == 0, "unexpected command before " + label);
            Mouse(EventType.MouseDown, rect.center);
            Require(window.Hot != 0 && window.Commands.Count == 0, label + " did not capture a clean press");
            return rect.center;
        }

        static void Up(Vector2 point, string expected = null)
        {
            Mouse(EventType.MouseUp, point);
            Require(window.Hot == 0, "stuck mouse capture");
            Require(expected == null ? window.Commands.Count == 0 :
                window.Commands.Count == 1 && window.Commands[0] == expected,
                "expected " + (expected ?? "no command") + ", got [" + string.Join(", ", window.Commands) + "]");
            window.Commands.Clear();
        }

        static void Click(string label, string expected = null) => Up(Down(label), expected);

        static IEnumerator Scenarios()
        {
            foreach (var size in new[] { new Vector2(800, 525), new Vector2(1040, 680) })
            {
                window.position = new Rect(30, 30, size.x, size.y);
                window.Setup();
                yield return null;
                Require(Vector2.Distance(window.position.size, size) < 2, "window size changed to " + window.position.size);
                Page("Role");
                Click("Create room", "Create");
                yield return null;
                Click("Eye tools");
                yield return null;
                Page("Tools");
                Visible("Open diagnostics"); Visible("Open validation");
                Click("Back");
                yield return null;
                Page("Role");
                Click("Set up session");
                yield return null;
                Page("Session");
                var draft = window.Draft;
                Require(String.IsNullOrEmpty(draft.ParticipantId) && String.IsNullOrEmpty(draft.EnrollmentSlot),
                    "identity or assignment prefilled for a new participant");
                Visible("Join room", false);
                Visible("Room code");
                Click("Tasks and settings");
                yield return null;
                Page("Tasks");
                Click("Back to session");
                yield return null;
                Page("Session");
                window.Identity("P000");
                yield return null;
                Visible("Join room", false);
                Require(draft.EnrollmentSlot == "", "invalid ID suggested a slot");
                window.Identity("001");
                yield return null;
                Require(draft.ParticipantId == "P001" && draft.EnrollmentSlot == "0", "first slot suggestion");
                window.Identity("p002");
                yield return null;
                Require(draft.ParticipantId == "P002" && draft.EnrollmentSlot == "1", "second slot suggestion");
                draft.EnrollmentSlot = "5";
                draft.ObserverId = "R01";
                draft.RoomCode = "AB23CD45";
                Click("Source library");
                yield return null;
                Require(draft.SourceLibraryOnly, "source mode was not selected");
                Visible("Assign clips", false);
                Click("Join room", "Join");
                yield return null;
                Click("Tasks and settings");
                yield return null;
                Page("Tasks");
                Click("Clear");
                yield return null;
                Visible("Done", false);
                Click("All");
                yield return null;
                Require(Array.TrueForAll(draft.Tasks, t => t), "All skipped a task");
                Click("Clear");
                yield return null;
                Click("Visual search");
                yield return null;
                Click("Done");
                yield return null;
                Page("Session");
                Click("Study");
                yield return null;
                Require(!draft.SourceLibraryOnly, "study mode was not selected");
                Require(draft.Tasks[(int)PilotTask.VisualSearch] && !draft.Tasks[(int)PilotTask.InkColour],
                    "task selection changed on return");
                Visible("Join room", false);
                Click("Assign clips");
                yield return null;
                Page("Clips");
                Visible("Clip VisualSearch");
                // No file is opened. Metadata validation belongs to the command handler.
                draft.ClipPaths[(int)PilotTask.VisualSearch] = "synthetic.yoked.csv";
                yield return null;
                Click("Done");
                yield return null;
                Page("Session");
                Require(draft.ParticipantId == "P002" && draft.EnrollmentSlot == "5", "lost manual slot override");
                Click("Join room", "Join");
                yield return null;
                var saved = window.RestorePreferences();
                Require(saved.Tasks[(int)PilotTask.VisualSearch] && saved.ObserverId == draft.ObserverId &&
                    !saved.SourceLibraryOnly && saved.ParticipantId == "" && saved.EnrollmentSlot == "" &&
                    saved.RoomCode == "" && Array.TrueForAll(saved.ClipPaths, String.IsNullOrEmpty),
                    "station preferences lost the selected task or retained private session fields");
                window.Identity("007");
                yield return null;
                Require(draft.ParticipantId == "P007" && draft.EnrollmentSlot == "6" &&
                    Array.TrueForAll(draft.ClipPaths, String.IsNullOrEmpty), "another ID inherited an assignment");
                Visible("Join room", false);
                var file = Path.GetTempFileName();
                try
                {
                    File.WriteAllText(file, PilotAssignmentSheet.Header +
                        "\nP002,57,R12,Study,120,Clips/source.yoked.csv,,,,\nP003,3,R08,SourceLibrary,90,,,,,Live\n");
                    window.OfferPlan(file);
                    yield return null;
                    Click("Use session plan");
                    yield return null;
                    Visible("Join room", false);
                    Visible("Enrollment slot", false);
                    window.Identity("002");
                    yield return null;
                    Require(draft.EnrollmentSlot == "57" && draft.ObserverId == "R12" && draft.Tasks[0] &&
                        !draft.SourceLibraryOnly && draft.ClipPaths[0].EndsWith("source.yoked.csv"), "session plan not applied");
                    Click("View clips");
                    yield return null;
                    Visible("Browse", false);
                    Visible("Clip InkColour", false);
                    Click("Done");
                    yield return null;
                    Click("Join room", "Join");
                    yield return null;
                    Click("Enter manually");
                    yield return null;
                    Visible("Enrollment slot");
                    Require(draft.EnrollmentSlot == "57" && draft.ClipPaths[0].EndsWith("source.yoked.csv"),
                        "manual edit discarded the current plan");
                    draft.EnrollmentSlot = "11";
                    yield return null;
                    Click("Use session plan");
                    yield return null;
                    Require(draft.EnrollmentSlot == "57", "plan did not restore assignment");
                    window.Identity("P003");
                    yield return null;
                    Require(draft.SourceLibraryOnly && draft.BlockSeconds == "90" && draft.Tasks[4] &&
                        !draft.Tasks[0] && Array.TrueForAll(draft.ClipPaths, String.IsNullOrEmpty), "plan change inherited a clip");
                    Visible("View clips", false);
                    Click("Join room", "Join");
                    yield return null;
                }
                finally { File.Delete(file); }
                Click("Back");
                yield return null;
                Page("Role");

                window.Run(true);
                yield return null;
                Visible("Start headset", false);
                window.Set("RoomReady", true);
                yield return null;
                Visible("Start headset", false);
                Visible("Confirm participant", false);
                window.Set("PeerJoined", true);
                yield return null;
                // The room fails between press and release. Both actions
                // occupy the same pixels but need distinct physical clicks.
                Vector2 point = Down("Confirm participant");
                window.Set("Ended", true);
                window.Set("CanRetry", true);
                yield return null;
                Visible("Return to setup");
                Require(window.Controls["Return to setup"].Contains(point), "room race no longer tests overlapping targets");
                Up(point);
                yield return null;
                Click("Return to setup", "RetryRoom");
                window.Set("Ended", false);
                window.Set("CanRetry", false);
                yield return null;
                Click("Confirm participant", "ConfirmPeer");
                window.Set("ConfirmSent", true);
                yield return null;
                Visible("Confirm participant", false);
                Visible("Start headset", false);
                window.Set("Connected", true);
                window.Set("RoomInfo", "Paired\nSynthetic network timing\nSynthetic service diagnostics");
                yield return null;
                Visible("Start headset", false);
                Visible("Retry headset", false);
                Require(window.Commands.Count == 0, "repaint requested an automatic headset start");
                window.Set("ViewAttempted", true);
                window.Set("CanRetryHeadset", true);
                yield return null;
                Click("Retry headset", "RetryHeadset");
                window.Set("CanRetryHeadset", false);
                window.Set("ViewRunning", true);
                window.Set("HeadReady", true);
                window.Set("Focused", true);
                window.Set("RemotePhase", "Preparing next block");
                yield return null;
                Visible("Retry headset", false);
                Visible("Begin block", false);
                window.Set("RemotePhase", "Countdown");
                window.Set("RemoteCountdown", 5);
                yield return null;
                Visible("Begin block", false);
                Click("Details");
                yield return null;
                Require(!window.ExitPending, "operator details should not block hands-free admission");
                Click("Overview");
                yield return null;
                Click("Exit");
                yield return null;
                Require(window.ExitPending, "operator confirmation must hold automatic start");
                Click("Cancel");
                yield return null;
                Require(!window.ExitPending, "cancelled exit still holds automatic start");
                Visible("Details");

                window.Run(false);
                var clock = new Clock();
                var session = new PilotSession(new PilotConfiguration("P999", 5, new[] { PilotTask.InkColour }), clock);
                window.Set("Session", session);
                window.Set("Writer", "Not started");
                window.Set("RoomReady", true);
                yield return null;
                Visible("Confirm participant", false);
                Visible("Start headset", false);
                Click("Withdraw");
                yield return null;
                Require(window.ExitPending, "withdrawal confirmation must hold automatic start");
                window.Set("Connected", true);
                yield return null;
                Require(window.ExitPending && window.Commands.Count == 0, "pairing bypassed withdrawal confirmation");
                Click("Cancel");
                yield return null;
                Require(!window.ExitPending, "cancelled withdrawal still holds automatic start");
                Click("Withdraw");
                yield return null;
                Click("Confirm withdrawal", "Withdraw");
                Require(session.Phase == PilotPhase.Setup, "drawing or clicking changed the synthetic session");

                // Headset choices and task transitions are input-driven.
                window.Set("ViewAttempted", true);
                window.Set("ViewRunning", true);
                window.Set("ControllerReady", true);
                yield return null;
                Visible("Start headset", false);
                window.Set("Consent", 1);
                yield return null;
                Require(window.Commands.Count == 0 && session.Phase == PilotPhase.Setup,
                    "desktop advanced before both recording choices");
                window.Set("Consent", 2);
                session.BeginTutorial();
                yield return null;
                Visible("Request exam", false);
                session.MarkPresented(session.CurrentTrial.Id);
                clock.Now += .25;
                Require(session.SubmitPad(session.CurrentTrial.ExpectedPad.Value), "tutorial response rejected");
                yield return null;
                Visible("Request exam", false);
                Visible("Continue tutorial", false);
                session.RequestExam();
                yield return null;
                Visible("Start exam", false);
                session.BeginExam();
                clock.Now += 5;
                session.Tick();
                for (int i = 0; i < 10; i++)
                {
                    session.MarkPresented(session.CurrentTrial.Id);
                    clock.Now += .25;
                    Require(session.SubmitPad(session.CurrentTrial.ExpectedPad.Value), "exam response rejected");
                }
                yield return null;
                Visible("Continue", false);
                Require(window.Commands.Count == 0 && session.Phase == PilotPhase.ExamResult,
                    "desktop advanced beyond the exam result");
                session.Continue();
                // Only the polling loop may start a formal countdown. Neither
                // a blocked nor an eligible desktop panel offers a start button.
                window.Set("StartWait", "Release the trigger.");
                yield return null;
                Visible("Begin block", false);
                window.Set("StartWait", null);
                yield return null;
                Visible("Begin block", false);
                Require(window.Commands.Count == 0 && session.Phase == PilotPhase.BlockReady,
                    "desktop requested or triggered a formal countdown");
                session.SetLiveEyeAvailability(true);
                session.BeginBlock();
                yield return null;
                Visible("Begin block", false);
                Require(window.Commands.Count == 0 && session.Phase == PilotPhase.Countdown, "desktop changed the countdown");
                Debug.Log("PILOT_CONSOLE_FIXTURE_SIZE " + size + " checks=" + checks);
            }
        }
    }

    // Use the internal production types without widening the runtime assembly API.
    public sealed class PilotConsoleWindow : EditorWindow
    {
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static Type Runtime(string name) =>
            typeof(ViveStroopPreviewRig).Assembly.GetType("AvatarStroop.Unity." + name, true);
        static readonly Type Canvas = Runtime("PilotDesktop+Canvas");
        object panel, argument;
        MethodInfo draw;
        internal readonly Dictionary<string, Rect> Controls = new Dictionary<string, Rect>();
        internal readonly List<string> Commands = new List<string>();
        internal Exception Failure;
        internal int Hot, Paint;

        internal string Page => panel.GetType().GetProperty("Current", Members).GetValue(panel).ToString();
        internal bool ExitPending => (bool)panel.GetType().GetProperty("ExitPending", Members).GetValue(panel);
        internal PilotStudySetup Draft => (PilotStudySetup)panel.GetType().GetField("Draft", Members).GetValue(panel);
        internal PilotStudySetup RestorePreferences()
        {
            var type = Runtime("PilotSetupPanel+Preferences");
            var saved = type.GetMethod("From", Members | BindingFlags.Static).Invoke(null, new object[] { Draft });
            var restored = JsonUtility.FromJson(JsonUtility.ToJson(saved), type);
            var target = new PilotStudySetup { ParticipantId = "", EnrollmentSlot = "" };
            type.GetMethod("Apply", Members).Invoke(restored, new object[] { target });
            return target;
        }
        internal void OfferPlan(string path)
        {
            panel.GetType().GetField("sheet", Members).SetValue(panel, path);
            panel.GetType().GetField("hasSheet", Members).SetValue(panel, true);
        }
        internal void Identity(string id) => panel.GetType().GetMethod("UpdateIdentity", Members).Invoke(panel, new object[] { id });
        internal void Set(string key, object value) => argument.GetType().GetField(key, Members).SetValue(argument, value);

        void Use(string name, object state)
        {
            panel = Activator.CreateInstance(Runtime(name), true);
            argument = state;
            draw = panel.GetType().GetMethod("Draw", Members);
        }

        internal void Setup() => Use("PilotSetupPanel", true);
        internal void Run(bool isOperator)
        {
            Use("PilotRunPanel", Activator.CreateInstance(Runtime("PilotRunState"), true));
            Set("Operator", isOperator);
            Set("Code", "AB23CD45");
            Set("RoomInfo", "Synthetic room");
        }

        void Observe(string key, Rect target)
        {
            // The existing observer gives a screen-space corner and a logical
            // IMGUI size. Transform both dimensions for the current canvas.
            var local = GUIUtility.ScreenToGUIPoint(target.position);
            float scale = Mathf.Min(position.width / 1040f, position.height / 680f);
            var offset = (position.size - new Vector2(1040, 680) * scale) * .5f;
            Controls[key] = new Rect(offset + local * scale, target.size * scale);
        }

        void OnGUI()
        {
            if (panel == null || Failure != null) return;
            bool repaint = Event.current.type == EventType.Repaint;
            try
            {
                if (repaint) Controls.Clear();
                ViveResponsiveOwnerLayoutFixture.SetObserver(Observe);
                using ((IDisposable)Activator.CreateInstance(Canvas, new object[] { position.width, position.height }))
                {
                    string command = draw.Invoke(panel, new[] { argument }).ToString();
                    if (command != "None") Commands.Add(command);
                }
                Hot = GUIUtility.hotControl;
                if (repaint) Paint++;
            }
            catch (Exception ex) { Failure = ex; }
            finally { ViveResponsiveOwnerLayoutFixture.SetObserver(null); }
        }
    }
}
#endif
