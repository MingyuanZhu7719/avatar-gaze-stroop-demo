#if !UNITY_5_3_OR_NEWER
using System.IO;
using System.Text;

namespace AvatarStroop.Runtime
{
    internal static class PilotMethods
    {
        internal static void Write(string directory)
        {
            Save(directory, "methods.txt", Rules);
            Save(directory, "fields.txt", Dictionary);
        }
        static void Save(string directory, string name, string text)
        {
            File.WriteAllText(StudyAnalysisFiles.FileSystemPath(Path.Combine(directory, name)),
                "Vive-Study offline analysis " + PilotReport.Version + " · " + PilotFrameReview.Method + "\n\n" + text, new UTF8Encoding(true));
        }

        const string Rules = @"Study design and eligibility

This report describes the selected sessions. It does not estimate population effects. The analyser checks the sequence numbers, identities, readable columns, encoded payloads and footer counts of closed pilot CSV files. It retains a SHA-256 digest of the original bytes. The footer verifies file structure only. Device coverage, display latency and resilience to power loss require separate checks.

From version 3.6.0, configuration.csv identifies the room and avatar (presentation_version) and the rule for sharing stimuli (operator_prompt_policy). In formal_live_only the observer can turn towards the board during Live trials to see the current stimulus. The policy cannot verify receipt, fixation or timing. Review the source session for each Yoked clip. Keep different or undocumented presentations separate when interpreting comparisons. Validate eye and face regions again for a new model.

Version 3.6.2 records the closer stations as tracking_frame = seminar-close-pair-v1. The nominal distance between partners is 1.706 m. The observer reads status on the rear wall. Both the viewing angle of the face and the turn towards the task changed. Use matching Live sources for Yoked. Recheck eye and face classification before interpreting gaze differences across layouts.

Independent library recordings (independent_library) supply clips for replay and contribute descriptive results only. The primary analysis uses eligible original blocks from within_participant_pilot. A block must be complete, have consistent identifiers and pass the protocol checks. Retests, incomplete blocks, degraded Live blocks and known replay assignment mismatches are kept separate. Older logs without a degradation declaration retain their previous eligibility under legacy_unknown. If a log declares the head-direction fallback policy but lacks the required degradation status, the block is ineligible. A brief fallback alone does not exclude a block.

A paired difference requires one eligible original Live block and one eligible original Yoked block for the same participant, session and task. Both must contain usable correct reaction times. Subtract the Yoked median from the Live median. Never pair across sessions. Review repeated sessions and planned blocks that did not start.

Behaviour and ratings

Training includes the tutorial and practice exam. Formal performance excludes both. Balanced item lists do not guarantee a 50/50 split among trials reached before a fixed block deadline. Ink colour, Word meaning, Same direction, Opposite direction and Visual search are separate tasks. Within a colour task, subtract congruent from incongruent. Within visual search, subtract the 12-item result from the 24-item result. These differences describe difficulty within the same block. Use contrasts.csv for Live versus Yoked.

Accuracy counts eligible responses with a verifiable score. An explicit visual search timeout counts as incorrect. Censored, interrupted, pending, ambiguous and inconsistent trials do not contribute to the denominator. Reaction time (RT) runs from the software presentation confirmation to input capture. The analysis makes no correction for display or controller latency. Correct RTs must be positive and agree with the recorded difference between response and onset within one microsecond. RTs over five seconds are flagged and retained. Quantiles use the fractional zero-based position (n - 1) * p in sorted data and linear interpolation between adjacent values.

Report each of the six ordinal ratings on its own 1–5 scale. Distributions keep task, condition, purpose, original or retest, completion and degradation status separate. Each questionnaire can contribute at most one response per item. Duplicate answers are flagged without selecting one. No composite score is calculated.

Clocks and native samples

The main log uses the participant process's monotonic clock in seconds. The formal interval runs from formal_start_seconds to deadline_seconds, shortened by an earlier interruption. Block-relative times remain blank when the start is unknown. Source, native device and Unity clocks are not synchronised. Do not subtract timestamps from different clocks.

Native samples are grouped by capture_id. The task, phase and head pose at write time cannot establish sample alignment. Observed rate is the number of samples minus one divided by the elapsed local observation time between the first and last samples. The experiment does not request eye capture during training. Capture begins with the first formal countdown and may include questionnaires and breaks. A transient Required flag cannot establish spatial error. Eye and face localisation still require device validation.

Frame identity and areas of interest

event_counts.csv preserves all raw rows. Group observations by participant, session, task, condition, block, attempt, phase, analysis view and camera. Use one unambiguous headset_centre stream. Older logs can use a single unnamed stream. Report other views and phases separately. render_frame must be a non-negative decimal 32-bit signed integer.

Group repeat observations even if they are not adjacent. Keep the first row in original sequence order and its timestamp. Compare sorted field digests, omitting only the outer row time and sequence, render_unity_seconds, render_stereo_eye and render_callback_index. Trial, validity, native sample, geometry and revision fields must agree. A conflicting frame counts once as unavailable and breaks the timeline. Missing or malformed IDs in a partially identified stream also leave gaps. If every frame ID is missing, retain the legacy row counts and mark distinct frame counts as unknown. Equal timestamps on different frames still count separately but add no time. If first observations go backwards in time or frame number, keep the counts and suppress time-based estimates. New recordings count authorised observation callbacks in render_callback_summary.

aoi_descriptive.csv and gaze_distribution.csv share one formal timeline. The task board, avatar eyes, rest of face and other regions are mutually exclusive. Facial measures do not apply to NoAvatar. Accumulate time only between adjacent valid observations in increasing time order at most 100 ms apart. Use the first endpoint for the interval's classification. Do not bridge invalid observations or extrapolate beyond the first or last sample. Avatar head-direction fallback uses continuous intervals starting with a fallback flag and can overlap loss on either device. Surface hits and the 8° half-angle cone are geometric estimates from the participant's view. They cannot establish precise fixations, eye contact or causality.

Gaze response windows

A candidate requires a task-board observation within the preceding 0.5 s of continuous evidence, a shift to the face lasting at least 0.1 s and at least 2 s since the previous candidate. Apply the same rules to observed and +5 s windows without wrapping around the block. Check for an out-of-block start, then a missing or invalid start or an avatar already facing the participant. Next check the block cutoff, internal gaps, invalid samples and the recording endpoint.

A response starts when the avatar turns towards the participant 0.3–2.0 s after the window starts and maintains this direction for at least 0.1 s. Require coverage through 2.1 s, including the next sample needed to cover that endpoint. The invalid-frame count stops at 2.1 s. Only fully observed windows with or without a response enter the denominator. With zero eligible windows, the CSV rate stays blank and the report shows “Not estimable”.

Live tracking, network timing and replay

Direction validity uses all formal live_pose rows as the denominator. Joint validity requires valid directions on both devices. Either known invalid direction makes the joint observation invalid. Otherwise uncertain status remains unknown. When tracking is lost, the study can use head direction under the recorded policy. Pair episode start and end markers even if the cause changes within an episode. Do not impute missing or repeated boundaries. For overlapping episodes report the union of intervals and leave individual duration statistics blank. Device state, connectivity, calibration status and direction validity are separate measures.

Count valid, non-negative application round-trip times (RTTs) within formal blocks only when source_phase is Formal. Use the first valid reply per session, block, attempt, connection clock and echo_sequence. Repeated acknowledgements of the same send time count once. Never select the fastest reply. Flag and exclude inconsistent send times or contradictions between RTT and receipt time. A missing connection clock in an older file leaves a single unknown stream per block, so reconnects cannot be verified. Photon round_trip_ms is summarised over pose rows. Application RTT includes transport in both directions and scheduling. Dividing it by two cannot establish one-way display latency.

From version 3.5.1, a transport gap alone does not interrupt a connected Live block. After 500 ms without a new pose, the display keeps the last valid head orientation with forward-facing eyes. A missed dispatcher update can also cause a hold. A network_hold row preserves the source sequence and receipt time. Exclude held gaze and echoes. The reason operator_network_gap distinguishes this fallback from a device reporting invalid gaze. The existing one-second continuous fallback rule still applies. A degraded block retains behavioural observations but cannot supply a completed replay clip or a primary pair.

Pose age is the elapsed local time from receipt of the update to the admission check. Count rows strictly above 150, 300 and 500 ms separately. Prefer measured age, use corresponding legacy flags if available, and leave totals blank for incomplete coverage. End a run on a clock change, non-increasing time, a gap over 100 ms or a return to or below the threshold. Same-source runs also end when the source sequence changes. The timeline reports first and last observations and peak age without extrapolation. An overlap with a trial does not identify the cause of its RT.

Optional Yoked clips use the study's trajectory reader and source eligibility checks. Check the endpoints, timestamp order, gaps over 300 ms, invalid head poses and sustained invalid gaze for one second. When a source log is supplied, compare the task, identities, clocks, scene, duration and per-sample source sequence, send time and receipt time. For the recipient, check the assignment, playback start, phase, coverage and interruptions. Only a separate test can confirm what the recipient saw.";

        const string Dictionary = @"Field definitions and units

Keep the entire report folder together so the local links work. Each input is identified by its file name and SHA-256 digest. The export protects text fields against spreadsheet formulas. Raw identifiers and coded values retain their original spelling.

participant_id is a pseudonymous participant code. session_id identifies a single session. task and condition identify the experimental setting. block_index and trial_index start at zero in the log. The report keeps block indices and numbers trials from one. block_attempt identifies an attempt. is_retest marks a replacement block. purpose distinguishes library recordings from participant sessions.

Blank cells indicate missing, inapplicable or non-estimable values. A numeric zero indicates a measured or counted zero. Suffixes _seconds and _s indicate seconds, _ms indicates milliseconds, _fraction ranges from 0 to 1, and _n indicates a count.

Behaviour and questionnaires

trials.csv
One row per trial. outcome includes Responded, TimedOut, Censored, Interrupted and Pending. flags lists consistency problems. descriptive_accuracy_included and descriptive_rt_included determine descriptive results. accuracy_included and rt_included refer to the primary analysis. The four exclusion fields state why a trial was omitted. correct_rt_over_5s flags a long correct response without removing it.

blocks.csv
One row per block attempt and difficulty. accuracy_n counts scored trials and correct_n counts correct responses. correct_rt_n, correct_rt_median_seconds, correct_rt_mean_seconds, correct_rt_q1_seconds and correct_rt_q3_seconds describe usable correct responses. primary_original_only indicates block eligibility. primary_accuracy_n and primary_rt_n count eligible primary trials.

block_audit.csv
Includes planned blocks that did not start, queued retests and interruption reasons. live_degraded records sustained loss. live_fallback_seconds and live_fallback_episodes come from the block terminal event. live_formal_eye_loss_events counts loss notifications.

difficulty_contrasts.csv
Within-block differences by difficulty. A positive RT difference means the incongruent or larger set took longer.

contrasts.csv
Live minus Yoked within one session and task. flags explains missing differences. participant_task_sessions_in_export identifies repeated sessions.

ratings.csv, rating_audit.csv and rating_distribution.csv
The first table preserves item responses. The audit gives one status per questionnaire item. The distribution counts valid rating levels and separates CannotJudge, NotApplicableNoAvatar, omissions, duplicates and out-of-range answers by condition.

Eye tracking and gaze

eye_quality.csv
eye_acquisition describes unaligned native samples. eye_observation describes observations by phase. valid_direction counts valid directions. reported_ready and required count calibration flags. required_runs counts consecutive runs of Required. native_gap_count counts gaps and native_missing_frames counts skipped frame IDs. The capture stop event supplies tail_coverage. UNVERIFIED_IMMEDIATE_STOP_NO_NATIVE_SEAL means capture stopped without a verified final device boundary.

eye_availability.csv
Device availability and fault fields at each recorded state change or update.

frame_qc.csv
raw_rows counts source rows. unique_frames counts identified frames. duplicate_rows counts excess rows and repeated_frames counts distinct frames with repeats. conflict_frames counts conflicting frame groups. Frame-level counts stay blank when the stream has no frame IDs. selected identifies the formal analysis stream. outside_formal_rows are excluded from formal invalid counts.
recorded_frame_hz uses the interval between the first and last distinct recorded render frames. It does not measure native eye sample rate or display refresh. Each paired height row contains both the headset centre and the visible avatar eye midpoint, in virtual metres. avatar_minus_head_mean_m is positive for an elevated avatar. Repeated callbacks count once. Conflicting frames contribute no height. These values describe setup and do not change trial eligibility.

frame_anomalies.csv
Original sequence numbers and reasons for uncertain or conflicting frame identity.

render_callbacks.csv
Session totals for authorised callbacks, stereo passes and write outcomes checked against raw gaze_aoi rows across phases. matched indicates consistent counts and view identifiers. not_recorded indicates that no summary was supplied. Stereo pass counts alone cannot identify the cause of duplicate records.

aoi_descriptive.csv
render_observations counts formal observations under frame_method. raw_rows is the original row count. eligible sums all classified areas. unavailable counts observations without a valid classification.

gaze_distribution.csv
frames counts formal observations on the selected timeline, including invalid and conflicting frames. If all frame IDs are missing, it counts rows. joint_valid_s is time with valid directions for both sides. mutual_proxy_s estimates time facing one another. avatar_head_fallback_s covers the avatar side only. initiations, eligible and responses count candidates, valid opportunities and responses. The shift_ prefix denotes the shifted control. Missing views and timeline reversals suppress time and window estimates. Avatar metrics stay blank for NoAvatar.

gaze_responses.csv
One row per candidate and shift. initiation_seconds is the original shift to the face. target_seconds is the window start. Relative times use the start of the formal block. required_end_seconds is the required endpoint. observed_seconds is the observed span and valid_seconds sums continuous valid intervals. max_gap_seconds is the largest interval between covering samples. reason distinguishes invalid starts, internal signal loss and gaps. out_of_block, censored, already_toward and missing_window identify excluded windows.

Two-device timing and playback

live_quality.csv
Pose counts, gaze validity, fallback intervals and network percentiles. application_rtt fields use distinct echoes. photon_rtt fields use transport measurements per pose row. pose_age measures time since local receipt. fallback_union_seconds counts verified overlapping intervals only once. network_hold_rows counts frames displayed with the last received head pose during a network gap. It is blank when hold status is unknown on any row. network_hold_unknown_rows counts rows without a usable flag, including older recordings.

fallback_episodes.csv
Start, end, cause and reported duration for each episode.

live_echoes.csv
First reply, repetitions and conflicts by echo ID.

pose_holds.csv
Rows above each threshold, distinct sources and continuous runs.

live_timeline.csv
Events in local clock order. value_seconds is RT for trials, duration for fallback and peak age for a held pose.

clip_quality.csv
Optional trajectory file, footer, source association and eligibility checks. Match the trajectory coordinate frame to tracking_frame. Earlier recordings used geometry_version for the same purpose. The rendered scene now has a separate version. Verify comparable eye height, presentation, observer and protocol before using a technically complete trajectory.

replay_quality.csv and replay_events.csv
Per-block playback status and recorded assignment and playback fields. observed_to_end describes log evidence only.

Provenance

sources.csv lists input file names, hashes and record counts. configuration.csv gives study settings. event_counts.csv counts every original event. event_details.csv preserves lower-frequency events and recording diagnostics. Keep the original log for the full high-frequency data.";
    }
}
#endif
