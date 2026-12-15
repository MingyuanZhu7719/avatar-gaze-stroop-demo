"""New pilot packaging regressions. Never launches Unity, XR or a participant player."""
import contextlib
import importlib.util
import io
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
CHECK = ROOT / "build/contingency-pilot-packaging-check"
SPEC = importlib.util.spec_from_file_location("pilot_package_build", Path(__file__).with_name("build-vive-stroop-preview.py"))
build = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(build)
FLAGS = ("controlled_recording_development", "legacy_raw_recording_development", "legacy_woz_recording_development", "participant_recording")
ENV_FLAGS = tuple("STROOP_VIVE_" + flag.upper() for flag in FLAGS) + ("STROOP_VIVE_CONTINGENCY_PILOT",)


class ContingencyPilotBuildOptionsTests(unittest.TestCase):
    def setUp(self):
        CHECK.mkdir(parents=True, exist_ok=True)
        self.directory = tempfile.TemporaryDirectory(prefix="synthetic-", dir=CHECK)
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)

    def test_explicit_pilot_enables_all_capabilities_and_records_unvalidated_protocol(self):
        manifest = build.recording_manifest(pilot=True)
        intent = build.build_intent(self.root, self.root / "out", pilot=True)
        for field in FLAGS:
            self.assertTrue(manifest[field])
            self.assertTrue(intent[field])
        self.assertEqual(build.PILOT_PROTOCOL, manifest["protocol"])
        self.assertEqual(build.PILOT_PROTOCOL, intent["protocol"])
        self.assertEqual("Vive-Study - Contingency Pilot", manifest["product_name"])
        self.assertEqual("3.6.2", manifest["product_version"])
        self.assertEqual("contingency-pilot-v1", manifest["protocol"])
        self.assertEqual(["InkColour", "WordMeaning", "SameDirection", "OppositeDirection", "VisualSearch"], manifest["available_tasks"])
        self.assertEqual(["Live", "Yoked", "SustainedGaze", "NoAvatar"], manifest["available_conditions"])
        for field in ("hardware_validated", "recording_default", "network_default", "protocol_frozen"):
            self.assertFalse(manifest[field])
        self.assertEqual("formal_live_only", manifest["woz_observer_task_visibility"])
        self.assertEqual("rear_wall", manifest["operator_status"])
        self.assertEqual("seminar-close-pair-v1", manifest["tracking_frame"])
        self.assertEqual("seminar-room-3-wall-metaperson-5", manifest["pilot_scene"])
        self.assertEqual("formal_windows_only_no_tutorial_or_exam", manifest["eye_recording_policy"])

    def test_ambient_pilot_flags_never_change_old_build(self):
        with patch.dict(os.environ, {name: "1" for name in ENV_FLAGS}):
            old = build.editor_environment(self.root)
            pilot = build.editor_environment(self.root, pilot=True)
        for flag in ENV_FLAGS:
            self.assertNotIn(flag, old)
            self.assertEqual("1", pilot[flag])
        self.assertNotIn("contingency_pilot", build.recording_manifest())
        self.assertNotIn("contingency_pilot", build.build_intent(self.root, self.root))

    def test_pilot_guide_states_actual_tasks_recording_boundaries_and_pending_acceptance(self):
        guide = build.start_here_text(guide="SYNTHETIC PILOT GUIDE", pilot=True)
        for text in ("3.6.2", "contingency-pilot-v1", "Operator PC", "Participant PC", "Study", "Source library",
                     "Ink colour", "Word meaning", "Same direction", "Opposite direction", "Visual search",
                     "Live WoZ", "Yoked replay", "sustained gaze", "no avatar",
                     "wall to the left", "Live clips from this station layout",
                     "formal windows", "independently acquired source clip", "contingency-pilot.enabled",
                     "starts no XR view, task, network connection or recording", "acceptance", "pending"):
            self.assertIn(text, guide)
        steps = ("Eye tools", "Create room", "Set up session", "Tasks and settings", "Assign clips", "Browse", "Join room",
                 "Confirm participant", "Both headsets start automatically", "five-second countdown starts automatically", "Details", "Withdraw", "Closed", "Open CSV")
        self.assertNotIn("Begin block", guide)
        self.assertNotIn("Start headset", guide)
        self.assertIn("P001 suggests slot 0", guide)
        self.assertIn("Network gaps do not stop Live", guide)
        self.assertIn("Participant and Operator readiness", guide)
        self.assertIn("session-plan.csv", guide)
        offsets = [guide.index(step) for step in steps]
        self.assertEqual(sorted(offsets), offsets)
        self.assertTrue(guide.endswith("SYNTHETIC PILOT GUIDE"))

    def test_new_editor_action_uses_explicit_pilot_environment_and_own_completion_marker(self):
        with patch.object(build.subprocess, "run") as run, patch.object(Path, "is_file", return_value=True), patch.object(Path, "read_text", return_value="VIVE_CONTINGENCY_PILOT_BUILD_COMPLETE:"), contextlib.redirect_stdout(io.StringIO()):
            run.return_value.returncode = 0
            build.run_editor("NEVER-LAUNCHED", self.root, self.root, "BuildContingencyPilot", pilot=True)
            command = run.call_args.args[0]
            self.assertIn("AvatarStroop.Unity.Editor.ViveStroopPreviewBuild.BuildContingencyPilot", command)
            self.assertIn("-nographics", command)
            for flag in ENV_FLAGS:
                self.assertEqual("1", run.call_args.kwargs["env"][flag])
        with patch.object(build.subprocess, "run") as run, patch.object(Path, "is_file", return_value=True), patch.object(Path, "read_text", return_value="VIVE_CLASSROOM_BUILD_COMPLETE:"), contextlib.redirect_stdout(io.StringIO()):
            run.return_value.returncode = 0
            with self.assertRaisesRegex(ValueError, "did not acknowledge completion"):
                build.run_editor("NEVER-LAUNCHED", self.root, self.root, "BuildContingencyPilot", pilot=True)

    def run_mocked_main(self, marker, check_only=False):
        source, project, output = self.root / "source", self.root / "project", self.root / "output"
        (source / "docs").mkdir(parents=True)
        project.mkdir()
        (source / "docs/session-plan.example.csv").write_bytes(b"synthetic template")
        (source / "docs/contingency-pilot.md").write_text("SYNTHETIC PILOT GUIDE", encoding="utf-8")
        args = ["build", "--editor", "NEVER-LAUNCHED", "--project", str(project), "--output", str(output), "--contingency-pilot"]
        if check_only:
            args.append("--check-only")

        def fake_editor(editor, actual_project, actual_output, action, controlled, legacy, **options):
            self.assertEqual((project, output, True, True), (actual_project, actual_output, controlled, legacy))
            self.assertEqual({"woz": True, "participant": True, "pilot": True}, options)
            if action == "BuildContingencyPilot":
                (output / "UnityPlayer").mkdir()
                (output / "UnityPlayer/AvatarStroopViveEyePlayer.exe").write_text("NOT A PROGRAM", encoding="utf-8")
                (output / "vive-classroom-scene-validation.json").write_text("{}", encoding="utf-8")
                if marker is not None:
                    (output / "UnityPlayer" / build.PILOT_MARKER).write_text(marker, encoding="utf-8")

        def fake_launcher(*unused):
            result = output / "AvatarStroopViveEyePreview.exe"
            result.write_text("NOT A PROGRAM", encoding="utf-8")
            return result

        with patch.object(build, "ROOT", source), patch.object(build.sys, "argv", args), patch.object(build.sys, "platform", "win32"), patch.object(build.prepare, "verify_workspace_project"), patch.object(build.prepare, "check_editor"), patch.object(build.prepare, "verify_prepared", return_value={"source_files": {}}), patch.object(build.prepare, "reject_link"), patch.object(build.photon, "verify"), patch.object(build.photon, "package_files", return_value={"version": "synthetic"}), patch.object(build, "run_editor", side_effect=fake_editor) as run, patch.object(build.rehearsal, "compile_launcher", side_effect=fake_launcher) as launcher, patch.object(build.subprocess, "run", side_effect=AssertionError("No external process permitted in mocked build")), contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
            if marker != build.PILOT_PROTOCOL and not check_only:
                with self.assertRaises(SystemExit) as error:
                    build.main()
                self.assertEqual(2, error.exception.code)
            else:
                self.assertEqual(0, build.main())
        return project, output, run, launcher

    def test_main_packages_new_entry_with_marker_and_protocol_guide(self):
        project, output, run, unused = self.run_mocked_main(build.PILOT_PROTOCOL)
        self.assertEqual(["Configure", "BuildContingencyPilot"], [call.args[3] for call in run.call_args_list])
        intent = json.loads((project / "vive-classroom-isolated-intent.json").read_text(encoding="utf-8"))
        manifest = json.loads((output / "vive-classroom-build.json").read_text(encoding="utf-8"))
        for field in FLAGS + ("contingency_pilot",):
            self.assertTrue(intent[field])
            self.assertTrue(manifest[field])
        self.assertEqual("built", manifest["status"])
        self.assertFalse(manifest["hardware_validated"])
        self.assertTrue((output / "LocalParticipantData").is_dir())
        self.assertEqual(b"synthetic template", (output / "session-plan.example.csv").read_bytes())
        self.assertFalse((output / "session-plan.csv").exists())
        self.assertEqual(build.PILOT_PROTOCOL, (output / "UnityPlayer" / build.PILOT_MARKER).read_text(encoding="utf-8"))
        self.assertEqual(build.start_here_text(guide="SYNTHETIC PILOT GUIDE", pilot=True), (output / "START-HERE.txt").read_text(encoding="utf-8"))

    def test_missing_marker_rejects_package_without_success_claim(self):
        unused, output, run, launcher = self.run_mocked_main(None)
        self.assertNotEqual("built", json.loads((output / "vive-classroom-build.json").read_text(encoding="utf-8"))["status"])
        self.assertFalse((output / "START-HERE.txt").exists())

    def test_wrong_protocol_marker_rejects_package(self):
        unused, output, run, launcher = self.run_mocked_main("contingency-pilot-obsolete")
        self.assertNotEqual("built", json.loads((output / "vive-classroom-build.json").read_text(encoding="utf-8"))["status"])

    def test_check_only_performs_no_editor_launcher_or_output_writes(self):
        project, output, run, launcher = self.run_mocked_main(None, check_only=True)
        run.assert_not_called()
        launcher.assert_not_called()
        self.assertFalse(output.exists())
        self.assertFalse((project / "vive-classroom-isolated-intent.json").exists())

    def test_editor_reuses_pipeline_and_writes_marker_only_after_success(self):
        source = (ROOT / "Assets/Stroop/Unity/Editor/ViveStroopPreviewBuild.cs").read_text(encoding="utf-8-sig")
        self.assertIn("public static void BuildContingencyPilot(){BuildPlayer(true);}", source)
        self.assertIn("public static void BuildWindowsPreview(){BuildPlayer(false);}", source)
        self.assertEqual(1, source.count("BuildPipeline.BuildPlayer("))
        self.assertIn("Require(intent.contingency_pilot==pilot", source)
        self.assertIn('pilot?"Vive-Study - Contingency Pilot"', source)
        self.assertIn(f'if(pilot)PlayerSettings.bundleVersion="{build.PILOT_PRODUCT_VERSION}";', source)
        self.assertIn("else if(participant)PlayerSettings.bundleVersion=SessionConfiguration.ParticipantBuildVersion;", source)
        self.assertLess(source.index("result.summary.result==BuildResult.Succeeded"), source.index('"contingency-pilot.enabled"'))
        self.assertIn('Path.Combine(Path.GetDirectoryName(executable),"contingency-pilot.enabled"),PilotConfiguration.Version', source)

    def test_actual_csharp_pilot_guard_rejects_ambient_mismatch_and_missing_capabilities(self):
        csc = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        if os.name != "nt" or not csc.is_file():
            self.skipTest("Official installed Windows C# compiler unavailable; no Unity fallback")
        source = (ROOT / "Assets/Stroop/Unity/Editor/ViveStroopPreviewBuild.cs").read_text(encoding="utf-8-sig")
        helper = source.split("// BEGIN PURE CONTINGENCY PILOT BUILD REQUEST", 1)[1].split("// END PURE CONTINGENCY PILOT BUILD REQUEST", 1)[0]
        harness = r'''
static class PilotRequestChecks {
    static int Main() {
        string[] values={null,"","1","0","true"," 1","1 "};
        string[] protocols={null,"contingency-pilot-v1","old"};
        int checks=0;
        foreach(string env in values)foreach(string protocol in protocols)for(int intent=0;intent<2;intent++)for(int bits=0;bits<16;bits++) {
            bool c=(bits&1)!=0,l=(bits&2)!=0,w=(bits&4)!=0,p=(bits&8)!=0;
            bool expected=(String.IsNullOrEmpty(env)||env=="1")&&(env=="1")== (intent==1)&&
                (intent==0||(bits==15&&protocol=="contingency-pilot-v1"));
            bool accepted=false;
            try {ViveContingencyPilotBuildRequest.Validate(env,intent==1,protocol,c,l,w,p);accepted=true;}
            catch(InvalidOperationException) {}
            if(accepted!=expected)throw new Exception("pilot request mismatch");
            checks++;
        }
        Console.WriteLine("PASS "+checks+" pure pilot build-request cases");
        return 0;
    }
}
'''
        test_source = self.root / "PilotRequestChecks.cs"
        executable = self.root / "PilotRequestChecks.exe"
        test_source.write_text("using System;\n" + helper + harness, encoding="utf-8")
        result = subprocess.run([str(csc), "/nologo", "/noconfig", "/warnaserror+", "/target:exe", "/out:" + str(executable), str(test_source)], capture_output=True, text=True)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        result = subprocess.run([str(executable)], capture_output=True, text=True)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("PASS 672 pure pilot build-request cases", result.stdout)


if __name__ == "__main__":
    unittest.main()
