# Vive-Study 3.5.0 offline analysis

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

## Check the recording change

Version 3.5.0 admits one authorised headset-centre area of interest (AOI) observation per matching participant camera frame. Only a successful enqueue consumes the frame. Invalid gaze still produces an unavailable observation. Presentation confirmation, native eye capture and pose transmission run independently. This change preserves the training, recording choices, automatic countdown and experiment conditions of `contingency-pilot-v1`.

The analyzer uses `render_frame_first_v2` for both AOI counts and timed analyses. It separates sessions, phases, tasks, conditions, blocks, attempts, cameras and views. It keeps source hashes and sequence numbers for review. The `render_callback_summary` event records callback counts, unmatched callbacks, accepted rows, skipped duplicates, stereo passes and the maximum callbacks per frame. It cannot identify the source of duplicate callbacks in older recordings.

## Two-PC verification checklist

Use the same release on both computers and a separate test ID.

1. **Record a source.** Run one Live block in Source library mode. Verify that there is no eye recording during Tutorial or Exam. Watch the five-second countdown after both sides are ready. Confirm one presentation per trial, continuous native samples and pose updates, the questionnaire and the final screen. Repeat with a fresh session to check that frame tracking resets.
2. **Reconcile callbacks.** In `render_callbacks.csv`, expect `matched` for a new complete recording and `not_recorded` for older recordings without the summary. Compare the `gaze_aoi` total in `event_counts.csv`, the summary's `accepted_rows` and the sum of `raw_rows` across phases. Investigate duplicates, conflicts and unmatched callbacks using camera, view, scene and task revisions. Keep both computers' logs.
3. **Verify playback.** In Study mode, assign another participant a valid independent clip of the same task, scene and duration. Check the recipient, hash, start, end and gaps in Yoked playback. Verify continuous 1× playback without looping. Check the inapplicable fields for NoAvatar and the synthetic gaze indicator for sustained gaze.
4. **Test interruptions separately.** Check a cancelled countdown, recovery and deliberate stop in dedicated test sessions. Retain the originals. Live uses head direction during eye loss. A continuous loss of at least one second marks the block as degraded. A network pose older than 300 ms triggers a warning and expires above 500 ms. Device tracking and replay gaps have separate limits.
5. **Document remaining uncertainty.** Check spatial gaze accuracy, physical display and input latency, and the end of native capture independently. A library recording alone cannot establish an effect of the observer condition on performance or perceived evaluation.
