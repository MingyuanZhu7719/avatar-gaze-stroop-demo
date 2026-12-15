# Avatar gaze and Stroop demo

The [Vive-Study contingency pilot 3.2.1](docs/contingency-pilot.md) uses one package for both PCs. The Operator creates a room. The Participant station guides the researcher through task selection, replay assignment and a review of the actual counterbalanced order. Each selected task has four timed conditions in Study mode (Live, Yoked, sustained gaze and no avatar). Source library mode collects independent Live recordings. The update preserves the `contingency-pilot-v1` protocol and CSV format. Build with `--contingency-pilot`. Protocol approval and two-PC headset acceptance remain pending. [Reuse notes](docs/legacy-code-reuse.md) document the supplied Vive projects and retained components.

Unity development software for a VR Stroop task with automatic or live operator-controlled avatar gaze, participant-local eye tracking, and post-block ratings.

The [VIVE participant package](docs/vive-participant-recording.md) links Ink colour, Word meaning and Visual search using a pseudonymous participant code. It assigns A/B/C/D orders and stimulus lists by enrollment slot and saves the assignment with each recording. A WoZ-enabled package supports Automatic or paired operator control for all three tasks and records which mode was used.

The [Visual search task](docs/visual-search.md) adds target-backpack search with controller-ray selection to the A/B/C/D flow. Each 24-trial block mixes twelve 12-object and twelve 24-object trials; local raw/CSV records preserve layouts, object selections and explicit timeouts. WoZ sends the same frozen layout and target/search display stage to the matching operator. The analyzer keeps search results separate from Stroop.

Start with the [VIVE owner workflow](docs/vive-owner-workflow.md) to run a built package, or the [development guide](docs/development.md) to build and test the source. The [documentation index](docs/README.md) separates operating instructions, implementation details, and research requirements.

Use the [local study analyzer](docs/study-analyzer.md) to read completed VRAW/CSV recordings and produce behavioural, questionnaire and eye-quality tables. Deferred eye-accuracy work is tracked in [TODO](docs/TODO.md).

## Current capabilities

| Component | Current scope |
| --- | --- |
| VIVE participant | Classroom presentation, one VIVE wand, unlimited task-specific tutorial, ten-question practice exam, Legacy A/B/C/D and Named multi-block development plans, automatic avatar control, questionnaires, and explicit local recording. |
| Eye acquisition | Installed SRanipal native callbacks, a bounded acquisition queue independent of Unity updates, channel-validity and calibration-query evidence, and graceful completion draining. |
| Researcher eye diagnostics | Optional pre-task live view with independent left/right/combined rays, status and arrival-rate metrics, AOI labels, a selectable 3×3 target grid and head-direction reference. Memory only; no study recording or task/network start. |
| Fixed-target eye validation | Separate opt-in recording in controlled VIVE builds; known classroom targets, steady-head and gentle head-turn passes, software timing and descriptive accuracy/AOI summaries. |
| Gaze analysis records | Raw native frame identity and software timestamps; admitted observations add head pose, completed-render scene geometry and exclusive task/eyes/remaining-face AOI proxies. |
| Live WoZ | Paired participant and operator apps. The operator drives the evaluator avatar. Participants can share live head orientation and gaze so the operator sees their avatar from the evaluator's seat. Participant-local recording is optional. Physical two-PC acceptance is pending. |
| Other development tools | Quest PC Link preview, desktop preview, independent-process simulation, owner console, and read-only journal analysis. |

The local VIVE Automatic recording flow has been exercised in development. Eye/face localization accuracy, calibration-state fluctuations, hardware exposure/display synchronization, and two-physical-PC WoZ still require dedicated validation. This is development software, not an accepted research apparatus.

The [experiment design](docs/experiment-design.md) defines the research baseline. The [PRD](docs/prd.md) records software requirements and subsequent user-approved clarifications. Development build defaults do not replace a frozen study protocol.

## Run a VIVE package

### Vive-Study contingency pilot 3.2.1

Use matching 3.2.1 clients on both PCs. This patch prevents bursts of waiting updates during headset startup from overflowing the pilot receive queue. Both eye streams must be ready at Live admission. If a signal drops during the task, that avatar uses its head direction until recovery. A continuous gap of at least one second flags the original block for descriptive analysis only and prevents publishing its replay. The analyzer pairs Live and Yoked within each session, exports a block audit and provides exploratory gaze and timing reports.

1. Launch `AvatarStroopViveEyePreview.exe` from matching complete packages on both PCs. Use **Eye tools** before setup if you need to check tracking.
2. On **Operator**, select **Create room**. On **Participant**, select **Set up session**. Enter the anonymous ID, enrollment slot and observer ID. Select the session type and one or more of the five tasks.
3. In **Study**, assign a matching Yoked clip per task using **Browse** or a pasted path. In **Review**, check the order, enter the room code and select **Join room**. If you need to collect clips first, use **Source library** for a separate Live-only session.
4. Select **Confirm participant** on Operator and **Start headset** on both PCs. After the participant's headset choices, tutorial and exam, use **Begin block** on Participant. Follow the [pilot session guide](docs/contingency-pilot.md) through file closure and **Open CSV**.

### Earlier A/B/C/D and development packages

1. Open the package's outer `AvatarStroopViveEyePreview.exe` launcher and follow its `START-HERE.txt`. Keep exactly one VIVE wand connected.
2. Choose **Preview (no files)** or **Record locally**. Recording availability depends on the explicit build options.
3. For a local self-test, choose the design, complete any required block/list choices, review the new session folder, and select **Prepare raw + CSV and arm recording + Tutorial**.
4. Select **Start classroom view**, complete the two separate headset recording choices, and release the controls. Tutorial starts once the current readiness checks pass. Learn the selected task with feedback, then choose to enter the ten-question practice exam.
5. At least eight correct answers passes; otherwise return to tutorial and try again. After passing, use the displayed source confirmation action, such as **Confirm Automatic**, then **Begin first block**.
6. After normal completion and file closure, use **Open CSV** to open the session CSV in the Windows default application.

The fixed trackpad mapping is up/red, right/green, down/blue, left/yellow. In questionnaires, up/down changes the rating and trigger confirms. The [self-test guide](docs/controlled-recording-self-test-guide.txt) covers setup, withdrawal checks, output limits and completed-session verification. The [WoZ guide](docs/woz-participant-local-recording.md) covers the separate two-PC path.

Choose **Ink colour** or **Word meaning** before configuring the session. Ink colour remains the default; Word meaning answers RED shown in green with red. The rule stays fixed through tutorial, exam and all blocks and is recorded in task events. Tutorial has no question limit and provides feedback; the exam reports only its final score. The practice exam and each block begin with a five-second countdown; each completed block shows fireworks before its questionnaire. The final questionnaire is followed immediately by six seconds of colorful fireworks and “Thank you for participating!” File conversion and eye cleanup continue in the background; the desktop reports their actual result separately.

Tutorial and practice exam keep behavioural records but do not run or record eye tracking. After the exam is passed, the eye system prepares for formal recording. Eye persistence starts at the first formal block countdown and continues through the formal blocks, questionnaires and rests. This explicit `formal-session-v1` policy is reported as `NOT_REQUESTED_TRAINING` for training; older recordings keep their original eye-recording interpretation.

For the separate accuracy check, choose **Fixed-target eye validation** before configuring a task. The [validation guide](docs/vive-gaze-validation.md) explains target timing, the recorded files and interpretation. Its completion message is not an accuracy pass.

Vive-Study Participant **2.1.0** adds **Researcher eye diagnostics (3 x 3 grid)** before task setup; its matching Operator version is **2026.12.07.1**. Use **Start live check** explicitly, then return after the eye client and headset view finish closing. The [live-check instructions](docs/vive-participant-recording.md#researcher-eye-diagnostics) explain the indicators and grid. This preview keeps the existing acquisition and formal recording flow unchanged; it does not replace HTC calibration or establish eye/face accuracy.

## Build and test

VIVE/Quest Windows packages use a marked isolated Unity project and locally available packages. Follow [Development](docs/development.md) and its linked package instructions for preparation and build commands; running a build does not launch a headset session or start recording. Vendor SDKs and runtime installation are external prerequisites.

Portable regression with an existing .NET 8 SDK:

```sh
dotnet run --project AvatarStroop.Regression.csproj --configuration Release
python -B -m unittest discover -s scripts -p "test_*.py"
```

Before either C# test runner, import the pinned Photon Realtime SDK as described in the [WoZ developer setup](docs/woz-easy-pairing.md#开发与打包). Vendor sources and private app configuration are not stored in Git.

With an installed Unity Mono toolchain, `python scripts/test.py` is an alternative portable test runner. Set `STROOP_UNITY_CONTENTS` to the installation's `Editor/Data` directory on Windows/Linux or `Unity.app/Contents` on macOS when it is outside the discovery paths. Recording-specific suites and Unity verification commands are listed in the development guide.

[GitHub Actions](.github/workflows/regression.yml) runs portable regression on Windows and Ubuntu, independent-process simulation, and Windows Framework launcher/pairing checks. Clean runners restore the pinned Photon SDK from an encrypted dependency bundle using a repository Actions secret, then verify the official archive and imported-file hashes. See [CI dependency setup](docs/ci-photon-sdk.md) for maintenance and fork-PR limitations. No Photon app configuration or live cloud connection is needed for these tests. Software tests do not substitute for headset or spatial-accuracy validation.

## Repository layout

| Path | Purpose |
| --- | --- |
| `Assets/Stroop/Core/` | Experiment state, trial plans, control/transport contracts and portable data models. |
| `Assets/Stroop/Runtime/` | Eye acquisition, recording, source/clock handling, journal readers and development adapters. |
| `Assets/Stroop/Unity/` | Classroom, headset/controller integration and owner interface. `Editor/` contains build entrypoints and Unity fixtures. |
| `Apps/` | Standalone launchers, simulator host, owner console and acquisition probe. |
| `Tests/` | Portable regression, compatibility and synthetic fault/recording tests. |
| `scripts/` | Isolated-project preparation, builds, regression and integration tools. |
| `docs/` | Current operating guides, technical contracts and research requirements. |
| `Packages/`, `ProjectSettings/` | Source-project Unity configuration; isolated XR package preparation is handled by the build scripts. |

Historical-looking names are not a deprecation marker: Legacy A/B/C/D is an active task path, old journal readers preserve data compatibility, and synthetic candidates support executable regression tests.

## Recording and interpretation

Recording is opt-in. The repository contains source and documentation; player packages, private recordings, machine logs and vendor binaries stay outside version control.

Use `record_kind=eye_acquisition` for native acquisition cadence and validity coverage. `observation` can refer to the same native frame and must not be counted as an additional sensor sample. AOI records describe admitted observations and explicit software pose/render times; missing AOIs are not zero dwell. D/no-avatar makes eye/face AOIs not applicable. These proxies are not fixation or mutual-gaze classifications, and software timestamps are not measured photon onset.

See [eye acquisition, AOI and timing](docs/vive-eye-acquisition-cadence.md), [recording/focus behavior](docs/vive-focus-recording-policy.md), and [data formats](docs/README.md#data-and-implementation). Earlier milestone narratives and frozen source snapshots are available in [Git history before the repository cleanup](https://github.com/MingyuanZhu7719/avatar-gaze-stroop-demo/tree/daaab2c42aed92360c9d679a9fef8c608c01cf53); they do not describe the current checkout.
