# Vive-Study seminar room

Both PCs run the same **3.6.0** contingency pilot. Choose Operator on the researcher's PC, create a fresh room and join it as Participant on the other PC. Earlier room versions use a different packet format. The [pilot guide](contingency-pilot.md) covers allocation and setup.

## What the observer sees

The researcher stands beside the board, on the participant's right. Face the participant to watch the avatar. Turn towards the board to inspect the current prompt. The observer's copy rotates about the same task centre for legibility. The actual headset pose still drives the head seen by the participant. The application never turns the observer automatically towards a stimulus. Off-centre items have different apparent positions from the two viewpoints. Do not infer which backpack the researcher fixated from the participant-side board alone.

| Phase or condition | Operator view |
| --- | --- |
| Setup, tutorial, exam, questions, rest and end | Status, no stimulus |
| Live readiness and countdown | Participant pose when available, readiness and countdown, no stimulus |
| Formal Live, including independent source recording | Participant avatar, status and current stimulus at the board |
| Yoked, sustained gaze and no avatar | Status, no participant pose or stimulus |
| Expired participant update or blocking notice | No retained stimulus |

Words preserve both spelling and ink. Arrows show the original direction even in Opposite direction. Search shows a target preview, followed by the same 12 or 24 items in their original slots. The operator display has no response targets. Controller rays, hover, participant selections, correctness, scores, questionnaire responses and the planned sequence are excluded from the prompt. Task changes can still reveal approximate response timing. Follow a consistent observation protocol and give no hints.

The participant remains the timing authority. A response opportunity still requires the existing local render witness. The observer display uses the latest eligible participant update and never acknowledges a trial or starts a second timer. A lost or delayed packet can shorten or omit an observer display. A status older than 500 ms clears it. Connected Live gaps retain the existing head-only fallback for the participant. A new current update can restore gaze and the board independently.

## Interpretation and acceptance

The session configuration records `presentation_version=seminar-room-1-metaperson-5` and `operator_prompt_policy=formal_live_only`. The participant's consent screen describes the Live sharing. These software choices do not replace research consent. The room reference frame is unchanged. Eye and face proxies follow the new anatomy and carry a new geometry identifier. Treat gaze accuracy as unvalidated. The figure uses one standard identity, the same head and eye pivots in every visible condition, and no face upload. Shoulders are estimated from large head turns. Gaze follows the measured combined ray or the existing condition-specific fallback.

Prefer new, independent Live clips recorded with the same observer, apparatus and display policy. Earlier source sessions may have used a different avatar or a researcher who could not see the task. Check the source session CSV even when a clip passes file and duration checks. See the [analysis guide](pilot-analysis.md).

Before using this build for data collection, run two Vive headsets on separate PCs.

1. Establish eye calibration and check the fixation grid. Verify that all prompts and both lower status lines fit in each eye.
2. Confirm a blank operator board in training and the countdown. During formal Live compare each displayed word, arrow, cue and backpack array on both machines. Look at the participant, the middle of the board and back. Verify the apparent head turn and eye direction from the other headset.
3. Check visibility and physical clearance at short and tall eye heights, with ordinary seated or standing head movement. Inspect both eyes for depth errors, occlusion and flicker. Measure frame timing on both PCs in the 24-item display.
4. Check that the board clears between phases and when updates lapse. Confirm status-only operation in all three non-Live conditions. Review the session configuration, degraded periods and AOI hit locations before approving the version or its replay sources.

## Assets and regeneration

The room geometry, furniture, placement, lighting and shaders are original. Meshes, baked lighting and textures are bundled in the Unity resources. Normal builds need neither Blender nor network access for assets. The installed study still uses Photon for pairing and transport. [Studio-Notices.txt](../Assets/StreamingAssets/Studio-Notices.txt) contains the redistribution notice and texture credits.

- [MetaPerson Unity Rendering Sample](https://github.com/avatarsdk/metaperson-unity-rendering-sample/tree/7c0e72b8ec285adc2ea579c40df030ef191f8fbc), BSD 3-Clause. Use the Built-In project's `metaperson_rendering_builtin/Assets/AvatarSDK/MetaPerson/RenderingSample` with the full model 5 and idle FBX files. The export uses a single relaxed stance for limbs. Head, eyes and neck remain pose-driven. A plain knit material replaces the branded shirt texture.
- Poly Haven CC0 inputs, downloaded separately for regeneration. Save the [Alps Field](https://polyhaven.com/a/alps_field) 4K HDR as `alps_field.hdr`, the [Oak Veneer 01](https://polyhaven.com/a/oak_veneer_01) 1K diffuse JPG as `oak_veneer_01.jpg` and the [Wood Floor](https://polyhaven.com/a/wood_floor) 2K diffuse JPG as `wood_floor.jpg` in a single texture directory.

From the repository root, use a separate Python 3.12 environment with `bpy==4.5.18`, `numpy==1.26.4`, `scipy==1.17.1` and `rectpack==0.2.2`. The scripts replace the generated files under `Assets/Stroop/Unity/Resources/Studio`. Retain the licence file. Bake noise and GPU settings can affect regenerated pixels.

```text
python tools/studio/export_metaperson.py <RenderingSample-directory>
python tools/studio/bake_studio.py <texture-directory> --sky --size 3072 --samples 320
```

Run the portable tests, the PilotPresentationFixture in a configured Unity project and the two-PC acceptance sequence after an asset or shader change. The optional Photon cloud probe sends only synthetic stimuli and poses. It does not validate physical display latency.
