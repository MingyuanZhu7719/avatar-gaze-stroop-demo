#!/usr/bin/env python3
"""Build a standalone VIVE development task preview from a marked isolated project.
It does not open a player, initialize hardware, start capture, or modify the system runtime.
"""
import argparse
import datetime
import importlib.util
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
def load(name, file):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(file))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module

prepare = load("quest_prepare", "prepare-quest-preview.py")
rehearsal = load("vive_rehearsal_build", "build-vive-eye-preview.py")
photon = load("vive_woz_photon_sdk", "photon-sdk.py")
PILOT_PROTOCOL = "contingency-pilot-v1"
PILOT_MARKER = "contingency-pilot.enabled"
PILOT_PRODUCT_VERSION = "3.6.2"


def recording_options(controlled, legacy, woz, participant, pilot=False):
    # The new package reuses all existing participant/XR/network build capabilities.
    # This grants no runtime task, recording or networking permission.
    return (True, True, True, True) if pilot else (controlled, legacy, woz, participant)

def validate_recording_options(controlled, legacy, woz=False, participant=False):
    if participant and (not controlled or not legacy):
        raise ValueError("Participant recording requires the local A/B/C/D recorder.")
    if woz and not (controlled and legacy):
        raise ValueError("--legacy-woz-recording-development requires both --controlled-recording-development and --legacy-raw-recording-development.")
    if legacy and not controlled:
        raise ValueError("--legacy-raw-recording-development requires --controlled-recording-development.")


def editor_environment(output, controlled=False, legacy=False, woz=False, participant=False, pilot=False):
    controlled, legacy, woz, participant = recording_options(controlled, legacy, woz, participant, pilot)
    validate_recording_options(controlled, legacy, woz, participant)
    environment = dict(os.environ, STROOP_VIVE_CLASSROOM_OUTPUT=str(output))
    # Ambient variables must never turn an ordinary/named build into a legacy build.
    environment.pop("STROOP_VIVE_CONTROLLED_RECORDING_DEVELOPMENT", None)
    environment.pop("STROOP_VIVE_LEGACY_RAW_RECORDING_DEVELOPMENT", None)
    environment.pop("STROOP_VIVE_LEGACY_WOZ_RECORDING_DEVELOPMENT", None)
    environment.pop("STROOP_VIVE_PARTICIPANT_RECORDING", None)
    environment.pop("STROOP_VIVE_CONTINGENCY_PILOT", None)
    if participant: environment["STROOP_VIVE_PARTICIPANT_RECORDING"] = "1"
    if controlled: environment["STROOP_VIVE_CONTROLLED_RECORDING_DEVELOPMENT"] = "1"
    if legacy: environment["STROOP_VIVE_LEGACY_RAW_RECORDING_DEVELOPMENT"] = "1"
    if woz: environment["STROOP_VIVE_LEGACY_WOZ_RECORDING_DEVELOPMENT"] = "1"
    if pilot: environment["STROOP_VIVE_CONTINGENCY_PILOT"] = "1"
    return environment


def recording_manifest(controlled=False, legacy=False, woz=False, participant=False, pilot=False):
    controlled, legacy, woz, participant = recording_options(controlled, legacy, woz, participant, pilot)
    validate_recording_options(controlled, legacy, woz, participant)
    result = {"recording_default": False,
            "fixed_target_validation_available": controlled,
            "fixed_target_validation_default": False,
            "optional_local_eye_and_task_recording": controlled,
            "controlled_recording_development": controlled,
            "legacy_raw_recording_development": legacy,
            "legacy_woz_recording_development": woz,
            "participant_recording": participant,
            "unrecorded_legacy_woz_available": not participant,
            "photon_woz_available": not participant or woz,
            "network_recording_available": woz,
            "participant_local_woz_recording_available": woz,
            "woz_recording_scope": ("participant-local storage after explicit choices; hardware, LAN and session coverage unvalidated" if woz else
                                    "unavailable in this Automatic-only participant package" if participant else
                                    "unavailable; Legacy WoZ remains unrecorded"),
            "named_explicit_recording_requested": controlled and not participant,
            "legacy_explicit_recording_requested": legacy,
            "preview_configuration_records": False,
            "preview_task_records": "preview unavailable" if participant else "memory only until close; no task or eye files",
            "recording_scope": ("participant A/B/C/D with assigned orders and local Automatic or explicitly paired WoZ recording" if participant and woz else
                                "participant A/B/C/D with assigned orders and local Automatic recording" if participant else
                                "named and legacy explicit self-tests; optional participant-local Legacy WoZ recording" if woz else
                                "named and legacy explicit self-tests" if legacy else
                                "named explicit self-tests only; legacy is memory-only" if controlled else
                                "ordinary preview only; recording unavailable"),
            "coverage_scope": ("verify completed sessions in the local raw and CSV files" if participant else
                               "controlled local self-test; real hardware and session coverage unvalidated" if controlled else
                               "local VIVE recording unavailable; no session coverage established")}
    if pilot:
        result.update(contingency_pilot=True, protocol=PILOT_PROTOCOL,
                      product_name="Vive-Study - Contingency Pilot", product_version=PILOT_PRODUCT_VERSION,
                      default_setup="contingency_pilot", startup_marker=PILOT_MARKER,
                      available_tasks=["InkColour", "WordMeaning", "SameDirection", "OppositeDirection", "VisualSearch"],
                      available_conditions=["Live", "Yoked", "SustainedGaze", "NoAvatar"],
                      recording_scope="explicit participant choices; local pilot CSV plus optional source trajectories; no legacy A/B/C/D relabeling",
                      woz_observer_task_visibility="formal_live_only",
                      avatar_model="MetaPerson-5", pilot_scene="seminar-room-3-wall-metaperson-5",
                      tracking_frame="seminar-close-pair-v1", operator_status="rear_wall",
                      eye_recording_policy="formal_windows_only_no_tutorial_or_exam",
                      protocol_frozen=False, hardware_validated=False, network_default=False,
                      coverage_scope="pilot implementation; physical two-PC/headset acceptance and fine eye accuracy remain unverified")
    return result


def build_intent(source, output, controlled=False, legacy=False, woz=False, participant=False, pilot=False):
    controlled, legacy, woz, participant = recording_options(controlled, legacy, woz, participant, pilot)
    validate_recording_options(controlled, legacy, woz, participant)
    result = {"source": str(source), "output": str(output),
            "purpose": ("VIVE participant recording with Automatic and optional WoZ" if participant and woz else
                        "VIVE Automatic participant recording" if participant else "VIVE development task preview"),
            "participant_recording": participant,
            "controlled_recording_development": controlled, "legacy_raw_recording_development": legacy,
            "legacy_woz_recording_development": woz}
    if pilot:
        result.update(contingency_pilot=True, protocol=PILOT_PROTOCOL,
                      purpose="Vive-Study contingency pilot: Live / Yoked / sustained gaze / no avatar")
    return result


def start_here_text(controlled=False, legacy=False, guide="", woz=False, participant=False, pilot=False):
    if pilot:
        return (f"VIVE-STUDY - CONTINGENCY PILOT {PILOT_PRODUCT_VERSION}\n"
                f"Protocol {PILOT_PROTOCOL}\n\n"
                "Use the same complete package on both PCs. Keep UnityPlayer and its contingency-pilot.enabled marker together.\n"
                "Run AvatarStroopViveEyePreview.exe on each PC. Opening the package starts no XR view, task, network connection or recording.\n"
                "Use Eye tools before starting setup if you need to check tracking.\n\n"
                "1. On the Operator PC, select Create room and share the room code with the researcher at the Participant PC.\n"
                "2. On the Participant PC, select Set up session. Enter the participant ID and room code. P001 suggests slot 0, P002 slot 1.\n"
                "   Check the slot, observer and mode. Edit the suggested slot if the original assignment differs.\n"
                "   Choose Study for Live WoZ, Yoked replay, sustained gaze and no avatar. Choose Source library to collect Live clips only.\n"
                "3. Use Tasks and settings to change Ink colour, Word meaning, Same direction, Opposite direction or Visual search (backpacks).\n"
                "   After manual pairing the station remembers task and observer settings, but never the participant, slot, clips or room.\n"
                "4. For Study, choose Assign clips and Browse or paste a path. Each task needs a matching independently acquired source clip.\n"
                "   Use Live clips from this station layout. Earlier versions placed the observer farther away.\n"
                "   Optional: prepare session-plan.csv beside this guide before startup using session-plan.example.csv as a template.\n"
                "   The plan supplies the assignment for each ID. Select Enter manually to use editable settings instead.\n"
                "5. Check the assigned order and select Join room to validate the files and connect.\n"
                "6. On the Operator PC, verify the peer and select Confirm participant. Both headsets start automatically.\n"
                "7. The participant makes both recording and sharing choices in the headset. Tutorial and exam save task responses only.\n"
                "   Eye recording is limited to formal windows. After passing the exam or finishing a rest, press and release Trigger in the headset.\n"
                "   Both headsets must be tracked and focused. Release all buttons. The five-second countdown starts automatically\n"
                "   when both sides are ready. Restoring a lost headset or controller starts a fresh countdown.\n"
                "   Check both readiness rows and the timer on the wall to the left of the participant in the operator view.\n"
                "   The operator sees the current task on the board only during a formal Live block. Turn towards the board to see it.\n"
                "   No answers, results, controller selections or questionnaire responses are shared. Do not give cues.\n"
                "   Start Live with both gaze signals ready. During Live, eye loss uses head direction and answers continue.\n"
                "   A gap of 1 s or longer marks the block as degraded. Keep its CSV separate from primary comparisons and do not use its clip.\n"
                "   The Operator headset shows Participant and Operator readiness and mirrors the countdown.\n"
                "   Settle into a comfortable posture before each block. Both views align at eye level before the countdown.\n"
                "   Formal blocks use the scheduled duration (default 2 minutes). Trial count varies with response speed.\n"
                "   The Operator sees the time left. The participant can keep answering until the block ends.\n"
                "   Network gaps do not stop Live. After 500 ms the last head pose is held without measured gaze.\n"
                "   A delayed countdown waits for a current reply. Actual room loss and tracking faults remain separate.\n"
                "8. Use Details to check status. Withdraw stops the session and preserves existing partial data.\n"
                "   Wait for the CSV writer to show Closed, then select Open CSV on the Participant PC.\n\n"
                "9. In the offline analyzer, select one closed pilot CSV per session. Optionally select the associated .yoked.csv files.\n"
                "   Open report.html for the English report. Check frame_qc.csv and render_callbacks.csv before using gaze results.\n"
                "   Keep source recordings and analysis output private.\n"
                "   Source library sessions are descriptive only. A validated clip still needs a separate playback test.\n\n"
                "Two-PC headset acceptance, fine eye accuracy and final study protocol approval remain pending.\n\n" + guide)
    scope = recording_manifest(controlled, legacy, woz, participant)["recording_scope"]
    if participant:
        heading = ("VIVE PARTICIPANT STUDY\nPackage scope: " + scope + ".\n"
                   "Recording and network connections are OFF by default. Opening this package starts no task, XR, eye source or file capture.\n")
        if woz:
            heading += ("This package includes optional participant-local WoZ recording. Choose Automatic for one-PC use, or explicitly select WoZ for a paired operator.\n"
                        "Ink colour, Word meaning and Visual search are available in either mode.\n"
                        "Both modes use the same participant ID, assigned task lists and A/B/C/D order.\n"
                        + photon.room_guide() +
                        "The operator must confirm forwarding and participant-local storage. Both headset recording choices and explicit recording start remain required.\n"
                        "Participant raw eyes, answers, timings and ratings are not sent to the operator. Optional live avatar sharing has a separate headset choice.\n")
        else:
            heading += "This package supports Automatic only. WoZ and Photon room connection are unavailable; WoZ instructions below apply only to a separately enabled package.\n"
        return heading + "\n" + guide
    heading = ("VIVE DEVELOPMENT PREVIEW / LOCAL SELF-TEST\nPackage scope: " + scope + ".\n"
               "Recording is OFF by default. Building or opening the package starts no task, XR, eye source or file capture.\n"
               "Choose Preview (no files) for a non-recording run. Task records stay in memory until close, with no task or eye files.\n")
    if controlled:
        heading += ("FIXED-TARGET EYE VALIDATION\n"
                    "Before configuring a task, choose Fixed-target eye validation. Complete calibration in HTC's interface.\n"
                    "Start headset view, then Start validation and record. Follow the eight targets for two steady-head passes.\n"
                    "At the break, select Begin gentle head-turn passes for two more passes. No trackpad answers are required.\n"
                    "After capture closes, Open validation summary or Open sample CSV. Files are separate under LocalGazeValidationData.\n"
                    "Completion means the sequence and save finished; accuracy has no automatic pass threshold.\n\n")
        woz_notice = ("OPTIONAL PARTICIPANT-LOCAL LEGACY WOZ RECORDING\n"
                      "This separately opted-in development package adds recorded Legacy WoZ; network and recording remain OFF by default.\n"
                      "Choose Record locally, Legacy A/B/C/D, and Use a second-PC WoZ operator. Local storage, both headset choices and explicit recording start remain required.\n"
                      + photon.room_guide() +
                      "The operator explicitly allows forwarding plus participant-local storage before starting. Never use Automatic for a declared recorded WoZ session.\n"
                      "Participant files may include mapped operator head/eye poses plus source, time and status. Participant raw eyes, answers, timings and ratings never go to the operator. Photon uses WSS; advanced manual LAN messages are authenticated, not encrypted.\n"
                      "Desktop focus changes do not stop a running participant writer. XR focus gaps hold task input/presentation while healthy raw acquisition continues and focus state is recorded. After recording starts, eye-only stale, repeated or invalid samples do not stop the task; CSV marks NO_NEW_SAMPLE/MISSING without fabricated gaze. Actual head/controller integrity, writer faults, source revocation or withdrawal remain separate safety boundaries; incomplete/UNKNOWN output is not a completed recording.\n"
                      "SHORT CHECK: after one or two main trials, revoke the source and check pause plus cleared avatar. This stops with a raw prefix, not a completed session or completed-session CSV. Do not run four blocks just for this check.\n"
                      "Completed-session CSV requires a later full, normally completed session and successful local close/verification; it is not expected after the short stop check.\n"
                      "Hardware, LAN, gaze accuracy and full-session coverage remain unvalidated. No data submission is needed.\n\n"
                      "SEPARATE LOCAL AUTOMATIC / NAMED SELF-TEST GUIDE\n" if woz else "")
        return heading + "Runtime, storage, separate headset choices and explicit start checks must still pass.\n\n" + woz_notice + guide
    return heading + (
        "Manual participant pause is disabled. Trigger confirms only the current selection or instruction; release it before the next confirmation. Genuine XR focus/tracking holds retain their recovery checks. Desktop Withdraw task is the reliable withdrawal control; Escape is not handled in every failed state.\n"
        "Trackpad colours are fixed: up red, right green, down blue, left yellow. Hardware, LAN and study validation are pending.\n"
        "Open the outer launcher only when no other VIVE preview is running. Choose Preview (no files), select a design, click Configure preview (no recording), then Start classroom view. Keep exactly one VIVE wand connected; it is selected automatically, regardless of its left/right assignment. The trackpad sector threshold is fixed at 0.5.\n"
        "Follow the headset startup prompt, release controls and hold still briefly. Real head movement is preserved; the virtual floor may shift.\n"
        "Eye diagnostics can start automatically once the classroom view is ready; this is not file recording. Calibration and actual tracking must remain valid. Focus loss alone no longer cancels setup or stops the raw writer; task visibility and focus are reported separately.\n"
        "The pre-session input rehearsal is not consent and does not create a session or record data.\n"
        "SteamVR is selected for this process only. The system runtime and existing Quest build are not changed.\n"
        "This package has not been validated in a headset and does not establish eye accuracy or complete-session coverage.\n\n"
        "OPTIONAL UNRECORDED LEGACY WOZ\n"
        "For two-way viewing, choose live avatar sharing in the participant headset after alignment. The matching operator app can then show the participant's head and gaze during active WoZ trials.\n"
        "Use the matching operator package on a second prepared PC. Its START-HERE explains process-local SteamVR startup; do not change the system runtime.\n"
        "Choose Preview (no files), Legacy A/B/C/D, and Use a second-PC WoZ operator (unrecorded). Complete practice.\n"
        + photon.room_guide() +
        "For a short check, answer one or two main trials, then use Stop WoZ source and task. Confirm the task pauses and avatar clears; no automatic resume.\n"
        "WoZ recording/export is unavailable. Existing separate local-recording packages are unchanged. No data submission is needed.\n")


def run_editor(editor, project, output, action, controlled=False, legacy=False, woz=False, participant=False, pilot=False):
    environment = editor_environment(output, controlled, legacy, woz, participant, pilot)
    suffix = datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%S%fZ")
    log = output / ("unity-vive-classroom-" + action.lower() + "-" + suffix + ".log")
    command = [str(editor), "-batchmode", "-quit", "-projectPath", str(project), "-buildTarget", "Win64",
               "-executeMethod", "AvatarStroop.Unity.Editor.ViveStroopPreviewBuild." + action, "-logFile", str(log)]
    if action != "RenderFixture": command.append("-nographics")
    print("Unity " + action + "; log: " + str(log), flush=True)
    result = subprocess.run(command, env=environment)
    output_text = log.read_text(encoding="utf-8", errors="replace") if log.is_file() else ""
    expected = {"Configure": "VIVE_CLASSROOM_CONFIGURED:", "BuildWindowsPreview": "VIVE_CLASSROOM_BUILD_COMPLETE:",
                "BuildContingencyPilot": "VIVE_CONTINGENCY_PILOT_BUILD_COMPLETE:",
                "RenderFixture": "VIVE_CLASSROOM_FIXTURE_COMPLETE:"}[action]
    if result.returncode or expected not in output_text:
        raise ValueError("Unity " + action + " failed or did not acknowledge completion; inspect " + str(log))

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--editor", type=Path, required=True)
    parser.add_argument("--project", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--check-only", action="store_true")
    parser.add_argument("--controlled-recording-development", action="store_true", help="Build a separately marked Development player with explicit opt-in local test recording; never starts it.")
    parser.add_argument("--legacy-raw-recording-development", action="store_true", help="Also opt into legacy A/B/C/D raw recording capability; requires --controlled-recording-development. No recording starts automatically.")
    parser.add_argument("--legacy-woz-recording-development", action="store_true", help="Also opt into participant-local Legacy WoZ recording; requires both existing recording flags. No network or recording starts automatically.")
    parser.add_argument("--participant-recording", action="store_true", help="Build the A/B/C/D participant package with pseudonymous IDs and assigned stimulus lists. Automatic only unless --legacy-woz-recording-development is also explicit.")
    parser.add_argument("--contingency-pilot", action="store_true", help=f"Build Vive-Study Contingency Pilot {PILOT_PRODUCT_VERSION} with five tasks and four conditions. Includes the existing participant and WoZ build capabilities. Does not start a task or device.")
    parser.add_argument("--render-fixture", action="store_true", help="Render a synthetic Editor image; no XR or eye capture.")
    parser.add_argument("--photon-config", type=Path, help="Private Photon config to copy beside the inner player; never printed or committed.")
    args = parser.parse_args()
    try:
        if args.contingency_pilot:
            args.participant_recording = args.legacy_woz_recording_development = True
        if args.participant_recording:
            args.controlled_recording_development = args.legacy_raw_recording_development = True
        validate_recording_options(args.controlled_recording_development, args.legacy_raw_recording_development, args.legacy_woz_recording_development, args.participant_recording)
        mode_options = {k: True for k, enabled in (("woz", args.legacy_woz_recording_development), ("participant", args.participant_recording), ("pilot", args.contingency_pilot)) if enabled}
        if sys.platform != "win32": raise ValueError("Windows is required.")
        source, project, editor, output = ROOT.resolve(), args.project.resolve(), args.editor.resolve(), args.output.resolve()
        prepare.verify_workspace_project(source, project)
        prepare.check_editor(editor)
        record = prepare.verify_prepared(source, project)
        photon.verify(source)
        if args.photon_config: photon.validate_config(args.photon_config)
        # A distinct new output only: never reuse or overwrite the rehearsal.
        if (not output.is_relative_to(source.parent) or output == source.parent or output == source or
            output.is_relative_to(source) or source.is_relative_to(output) or output == project or
            output.is_relative_to(project) or project.is_relative_to(output)):
            raise ValueError("Output must be a separate workspace directory.")
        for parent in (output,) + tuple(output.parents): prepare.reject_link(parent)
        if output.exists() and any(output.iterdir()): raise ValueError("Choose a new empty output directory; existing builds are preserved.")
        if args.check_only:
            print("Marked project, source inventory, cached packages and new output verified; no program launched.")
            return 0
        output.mkdir(parents=True, exist_ok=True)
        intent = project / "vive-classroom-isolated-intent.json"
        if intent.exists():
            raise ValueError("Classroom intent already exists. Preserve the previous project and use a new isolated project.")
        prepare.write_json(intent, build_intent(source, output, args.controlled_recording_development, args.legacy_raw_recording_development, **mode_options))
        marker = output / "vive-classroom-build.json"
        provenance = {"format": 1, "project": str(project), "editor_version": prepare.EDITOR_VERSION,
                      "source_files": record["source_files"], "packages": prepare.PACKAGES, "status": "configuring",
                      "explicit_xr_start": True, "explicit_eye_start": True, "development_task_requires_configuration": True,
                      "separate_eye_and_task_choices_required": True, "existing_local_directory_required": True,
                      "network_default": False,
                      "network_requires_explicit_pairing": True, "network_recording_available": False, "input_configured": False,
                      "headset_validated": False, "eye_accuracy_validated": False, "system_runtime_changed": False}
        provenance.update(recording_manifest(args.controlled_recording_development, args.legacy_raw_recording_development, **mode_options))
        prepare.write_json(marker, provenance)
        run_editor(editor, project, output, "Configure", args.controlled_recording_development, args.legacy_raw_recording_development, **mode_options);prepare.verify_prepared(source, project)
        action = "BuildContingencyPilot" if args.contingency_pilot else "BuildWindowsPreview"
        run_editor(editor, project, output, action, args.controlled_recording_development, args.legacy_raw_recording_development, **mode_options);prepare.verify_prepared(source, project)
        player = output / "UnityPlayer/AvatarStroopViveEyePlayer.exe"
        launcher = rehearsal.compile_launcher(editor, source, output)
        photon_package = photon.package_files(source, player.parent, args.photon_config)
        prepare.verify_prepared(source, project)
        if args.render_fixture:
            run_editor(editor, project, output, "RenderFixture", args.controlled_recording_development, args.legacy_raw_recording_development, **mode_options);prepare.verify_prepared(source, project)
        if not player.is_file() or not launcher.is_file() or list(output.rglob("SRanipal.dll")):
            raise ValueError("Missing player/launcher or unexpected vendor DLL.")
        if args.contingency_pilot:
            startup_marker = player.parent / PILOT_MARKER
            if not startup_marker.is_file() or startup_marker.read_text(encoding="utf-8").strip() != PILOT_PROTOCOL:
                raise ValueError("Contingency pilot player is missing its matching startup marker.")
        guide = ""
        if args.contingency_pilot:
            (output / "LocalParticipantData").mkdir(exist_ok=False)
            guide = (source / "docs/contingency-pilot.md").read_text(encoding="utf-8")
            template = "session-plan.example.csv"
            (output / template).write_bytes((source / "docs" / template).read_bytes())
        elif args.participant_recording:
            (output / "LocalParticipantData").mkdir(exist_ok=False)
            guide = (source / "docs/vive-participant-recording.md").read_text(encoding="utf-8")
        elif args.controlled_recording_development:
            (output / "LocalSelfTestData").mkdir(exist_ok=False)
            guide = (source / "docs/controlled-recording-self-test-guide.txt").read_text(encoding="utf-8")
        (output / "START-HERE.txt").write_text(start_here_text(args.controlled_recording_development, args.legacy_raw_recording_development, guide, **mode_options), encoding="utf-8")
        provenance.update(status="built", executable=launcher.name, executable_sha256=prepare.digest(launcher),
                          player=player.relative_to(output).as_posix(), player_sha256=prepare.digest(player),
                          photon_sdk=photon_package,
                          scene_checks=prepare.read_json(output / "vive-classroom-scene-validation.json"))
        prepare.write_json(marker, provenance)
        print((f"Built Vive-Study Contingency Pilot {PILOT_PRODUCT_VERSION}: " if args.contingency_pilot else "Built VIVE development preview: ") + str(launcher) + "; not headset validated.")
        return 0
    except (OSError, ValueError, KeyError, subprocess.CalledProcessError) as error:
        parser.error(str(error))

if __name__ == "__main__":
    sys.exit(main())
