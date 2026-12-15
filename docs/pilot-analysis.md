# Vive-Study 3.6.2 offline analysis

## Review a session

1. Wait for the Participant CSV writer to show **Closed**. Keep the original `pilot-*.csv` and any companion `.yoked.csv` together. Choose one main log per session. Analyze older A/B/C/D VRAW or CSV files in a separate batch.
2. Run `Analyzer/AvatarStroopAnalyzer.exe`. Select the main logs. To check a source trajectory, select the corresponding clip explicitly. The analyzer will still report the main log if a clip is missing, incomplete or mismatched.
3. Run the analysis and open `report.html` in the new output directory. The report works offline. Keep the directory intact so its relative links work. The English report, methods and field reference describe the data in the accompanying CSV files. Original file names and recorded identifiers are preserved.
4. Check the participant ID, purpose, task order and completion status. Review `block_audit.csv` for missing, interrupted, repeated or degraded blocks. Independent library sessions provide descriptive results only. Use `methods.txt` for eligibility rules and `fields.txt` for columns and units.

Keep reports and recordings private. Both can contain participant identifiers, responses, eye tracking and network information. Exclude recordings, assignment plans and local Photon settings from source control.

The command line uses the same analysis as the desktop application. Omit `--clip` if there is no trajectory. Repeat `--input` for additional sessions.

```powershell
.\Analyzer\AvatarStroopAnalyzer.Cli.exe --input .\private\pilot-session.csv --clip .\private\clip-source.yoked.csv --output .\private\reports
```

## Interpret the pilot report

| Question | Files to check | Interpretation |
| --- | --- | --- |
| Which trials count? | `trials.csv`, `block_audit.csv` | Check descriptive and primary eligibility separately. A visual search timeout counts as incorrect. A trial cut short by the block deadline is censored. Correct RT must be positive and consistent with the presentation and response times. Values over five seconds are flagged and retained. |
| What does each difference measure? | `difficulty_contrasts.csv`, `contrasts.csv` | Difficulty contrasts compare trial types within a block. Live minus Yoked requires one eligible original block per condition in the same participant, task and session. Keep the six questionnaire items separate. |
| How many observations are there? | `event_counts.csv`, `frame_qc.csv`, `frame_anomalies.csv` | Event counts retain all rows. The frame analysis uses the first observation in sequence order for a given render frame. A conflicting frame is unavailable. When all frame IDs are missing, distinct counts are unknown. Never divide old counts by two. |
| Can we estimate a gaze response? | `aoi_descriptive.csv`, `gaze_distribution.csv`, `gaze_responses.csv` | Eye and face regions are geometric estimates awaiting hardware validation. Adjacent valid frames contribute time only across gaps of at most 100 ms. Check actual and five-second shifted windows separately. A blank rate with zero eligible opportunities is undefined. |
| Was gaze available? | `eye_quality.csv`, `eye_availability.csv`, `fallback_episodes.csv` | Native samples describe an entire capture window, which may include rest and questionnaires. Formal frame counts and fallback durations have different denominators. Many short fallbacks may add up to several seconds without any single episode reaching the one-second degradation threshold. |
| How much delay was there? | `live_quality.csv`, `live_echoes.csv`, `pose_holds.csv` | Application round trips, Photon RTT and the local age of a received pose measure different intervals. Count only the first valid echo for each ID in its connection and block. Pose-age counts use strict thresholds above 150, 300 and 500 ms. Missing legacy metrics remain unknown. |
| Was replay verified? | `clip_quality.csv`, `replay_quality.csv` | Check file structure, origin, scene, timing and pose sequence. Check recipient assignment and playback separately. A valid source file alone cannot establish that playback reached a recipient. A known assignment mismatch excludes that Yoked block from the paired comparison. |

## Check presentation version before combining sessions

Inspect the configuration fields "`presentation_version`" and "`operator_prompt_policy`" in the original session CSV. Version 3.6.2 uses "`seminar-room-3-wall-metaperson-5`" with a wall-mounted status display, closer stations and enlarged faces. The session configuration includes "`tracking_frame`" for this layout. Version 3.6.1 used "`seminar-room-2-snow-metaperson-5`" with "`formal_live_only`". Version 3.6.0 used "`seminar-room-1-metaperson-5`". The Operator can see the current stimulus during formal Live trials, including source-library recordings. The rule does not certify that a particular frame arrived or that the Operator looked at it. A change of stimulus can reveal response timing. The protocol sends no response, score, hover, correctness or questionnaire answer to the Operator.

Check `frame_qc.csv` for `recorded_frame_hz` and `avatar_minus_head_mean_m`. The first measures the cadence of recorded render frames. The second is the mean visible avatar eye height minus the participant headset height in metres, counting paired virtual positions once per usable frame. Positive values indicate an elevated avatar. Compare eye levels, check for drift and inspect the actual view on both headsets. Neither measurement establishes physiological eye-tracking accuracy.

Collect new independent sources for `seminar-close-pair-v1`. Keep the two layouts separate when interpreting gaze and task contrasts. A turn towards the rear display during Live can shift observer attention. Standardize the observer instructions and verify the new eye and face regions on the hardware.

The trajectory coordinate check reads `tracking_frame` in the render stream. A legacy stream without this field uses `geometry_version`. Compare the visible room and avatar separately. A matching source and a terminal marker do not establish that the setup was suitable for replay.

Inspect `participant_tracking` in `event_details.csv` for a baseline and equipment changes during formal tasks. The older `headset_or_focus_unavailable` code also covered the participant controller. New records distinguish head tracking, XR focus and controller failures. During a search target preview a brief controller outage can recover before array onset. A continuing outage remains subject to the 300 ms limit at array onset. The clock keeps running.

Keep the renderer and the available observer information consistent between Live and the sources used for Yoked. Label older or unknown sources separately. A common tracking reference alone does not make the visuals, gaze regions or observer behaviour comparable. Inspect the matching geometry version in the AOI records and revalidate the human-scale eye and face regions on the headset. See [the room and avatar checks](studio.md).

## Check network continuity

The Operator headset shows a readiness line for each person. During a delayed countdown, the Participant waits for a current reply before the first trial. During a Live block, a transport gap alone never interrupts the block. The formal deadline stays fixed.

Review `live_quality.csv` for `network_hold_rows` and missing flags. Inspect `pose_holds.csv` for rows above each age threshold. A network hold uses the last head pose and contributes no measured operator gaze or new RTT. Its source sequence and original receipt time remain unchanged. A delay in the local network dispatcher can also cause a hold. Look for `operator_network_gap` in fallback and availability records. Continuous fallback lasting at least one second still marks the block as degraded. Keep the behavioural data and exclude it from the primary pair and completed replay library.

## Check the recording change

Since version 3.5.0, the recorder admits one authorised headset-centre area of interest (AOI) observation per matching participant camera frame. Only a successful enqueue consumes the frame. Invalid gaze still produces an unavailable observation. Presentation confirmation, native eye capture and pose transmission run independently. This change preserves the training, recording choices, automatic countdown and experiment conditions of `contingency-pilot-v1`.

The analyzer uses `render_frame_first_v2` for both AOI counts and timed analyses. It separates sessions, phases, tasks, conditions, blocks, attempts, cameras and views. It keeps source hashes and sequence numbers for review. The `render_callback_summary` event records callback counts, unmatched callbacks, accepted rows, skipped duplicates, stereo passes and the maximum callbacks per frame. It cannot identify the source of duplicate callbacks in older recordings.

## Two-PC verification checklist

Use the same release on both computers and a separate test ID.

1. **Record a source.** Run one Live block in Source library mode. Verify that there is no eye recording during Tutorial or Exam. Watch the five-second countdown after both sides are ready. Confirm one presentation per trial, continuous native samples and pose updates, the questionnaire and the final screen. Repeat with a fresh session to check that frame tracking resets.
2. **Reconcile callbacks.** In `render_callbacks.csv`, expect `matched` for a new complete recording and `not_recorded` for older recordings without the summary. Compare the `gaze_aoi` total in `event_counts.csv`, the summary's `accepted_rows` and the sum of `raw_rows` across phases. Investigate duplicates, conflicts and unmatched callbacks using camera, view, scene and task revisions. Keep both computers' logs.
3. **Verify playback.** In Study mode, assign another participant a valid independent clip of the same task, scene and duration. Check the recipient, hash, start, end and gaps in Yoked playback. Verify continuous 1× playback without looping. Check the inapplicable fields for NoAvatar and the synthetic gaze indicator for sustained gaze.
4. **Test interruptions separately.** Check a cancelled countdown, recovery and deliberate stop in dedicated test sessions. Retain the originals. Live uses head direction during eye loss. A continuous loss of at least one second marks the block as degraded. A network pose older than 300 ms triggers a warning. After 500 ms without an update the avatar keeps the last head orientation and drops measured gaze. Verify that the trial, clock and block survive the delay and that the next valid sample restores gaze. Device tracking, loss of the room and replay gaps have separate rules.
5. **Document remaining uncertainty.** Check spatial gaze accuracy, physical display and input latency, and the end of native capture independently. A library recording alone cannot establish an effect of the observer condition on performance or perceived evaluation.
