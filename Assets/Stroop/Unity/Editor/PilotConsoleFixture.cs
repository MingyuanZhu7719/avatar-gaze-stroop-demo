#if UNITY_EDITOR && STROOP_XR_PREVIEW
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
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
            public double Now => 0;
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
                Visible("Choose tasks", false);
                draft.ParticipantId = "invalid";
                yield return null;
                Visible("Choose tasks", false);
                draft.ParticipantId = "P999";
                draft.EnrollmentSlot = "5";
                draft.ObserverId = "R01";
                Click("Source library");
                yield return null;
                Require(draft.SourceLibraryOnly, "source mode was not selected");
                Click("Choose tasks");
                yield return null;
                Page("Tasks");
                Visible("Assign clips", false);
                Click("Ink colour");
                yield return null;
                Visible("Review session", false);
                Click("Visual search");
                yield return null;
                Click("Review session");
                yield return null;
                Page("Review");
                Visible("Room code"); Visible("Join room", false);
                draft.RoomCode = "AB23CD45";
                yield return null;
                Click("Join room", "Join");
                yield return null;
                Click("Back");
                yield return null;
                Page("Tasks");
                Click("Back");
                yield return null;
                Page("Session");
                Click("Study");
                yield return null;
                Require(!draft.SourceLibraryOnly, "study mode was not selected");
                Click("Choose tasks");
                yield return null;
                Page("Tasks");
                Require(draft.Tasks[(int)PilotTask.VisualSearch] && !draft.Tasks[(int)PilotTask.InkColour],
                    "task selection changed on return");
                Click("Assign clips");
                yield return null;
                Page("Clips");
                Visible("Clip VisualSearch"); Visible("Review session", false);
                // No file is opened. Metadata validation belongs to the command handler.
                draft.ClipPaths[(int)PilotTask.VisualSearch] = "synthetic.yoked.csv";
                yield return null;
                Click("Review session");
                yield return null;
                Page("Review");
                Click("Back");
                yield return null;
                Page("Clips");
                Click("Session");
                yield return null;
                Page("Session");
                Require(draft.ParticipantId == "P999" && draft.EnrollmentSlot == "5", "back navigation reset identity");
                Click("Back");
                yield return null;
                Page("Role");

                window.Run(true);
                yield return null;
                Visible("Start headset", false);
                window.Set("RoomReady", true);
                yield return null;
                // The peer arrives between press and release. Both actions
                // occupy the same pixels but need distinct physical clicks.
                Vector2 point = Down("Start headset");
                window.Set("PeerJoined", true);
                yield return null;
                Visible("Confirm participant");
                Require(window.Controls["Confirm participant"].Contains(point), "room race no longer tests overlapping targets");
                Up(point);
                yield return null;
                Click("Confirm participant", "ConfirmPeer");
                window.Set("ConfirmSent", true);
                yield return null;
                Visible("Confirm participant", false);
                point = Down("Start headset");
                window.Set("Connected", true);
                yield return null;
                Up(point, "StartHeadset");
                window.Set("ViewRunning", true);
                yield return null;
                Click("Details");
                yield return null;
                Click("Overview");
                yield return null;
                Click("Exit");
                yield return null;
                Click("Cancel");
                yield return null;
                Visible("Details");

                window.Run(false);
                var session = new PilotSession(new PilotConfiguration("P999", 5, new[] { PilotTask.VisualSearch }), new Clock());
                window.Set("Session", session);
                window.Set("Writer", "Not started");
                window.Set("RoomReady", true);
                yield return null;
                Click("Withdraw");
                yield return null;
                Click("Cancel");
                yield return null;
                Click("Withdraw");
                yield return null;
                Click("Confirm withdrawal", "Withdraw");
                Require(session.Phase == PilotPhase.Setup, "drawing or clicking changed the synthetic session");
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
        internal PilotStudySetup Draft => (PilotStudySetup)panel.GetType().GetField("Draft", Members).GetValue(panel);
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
