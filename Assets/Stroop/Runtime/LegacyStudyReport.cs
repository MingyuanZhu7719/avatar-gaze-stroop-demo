#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace AvatarStroop.Runtime
{
    // The original A/B/C/D protocol has its own training, timing and AOI rules.
    internal sealed class LegacyStudyReport : StudyReportPage
    {
        internal static void Write(IList<StudyAnalysisSource> sources, string methods, string directory, CancellationToken token)
        {
            var page = new LegacyStudyReport();
            page.Add("<header><div class='brand'><i></i>Vive-Study <small>Offline report · ",
                H(StudyAnalysis.Version), "</small></div><nav><a href='#sessions'>Sessions</a>",
                "<a href='#files'>Data and methods</a></nav></header><main>",
                "<div class='hero'><div class='eyebrow'>Legacy A/B/C/D / ",
                CountLabel(sources.Count, "session", "sessions"), "</div><h1>Stroop study report</h1>",
                "<p>Descriptive analysis · ", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'", Inv), "</p></div>");
            page.Note("Use gaze measures to check sampling and recording quality. Eye and face areas still require spatial validation.", true);
            page.Add("<div id='sessions'></div>");
            foreach (var source in sources)
            {
                token.ThrowIfCancellationRequested();
                page.Session(source);
            }
            page.Files(methods);
            page.Save(directory);
        }

        void Session(StudyAnalysisSource source)
        {
            var a = source.Analysis;
            Add("<section class='panel'><div class='eyebrow'>Session ", H(a.SessionId), "</div><h2>",
                H(Path.GetFileName(source.Path)), "</h2><p class='hash'>Source SHA-256 · ", H(source.Sha256), "</p>");
            Add("<p>", CountLabel(a.Trials.Count(x => x.Scope == "Formal"), "formal trial", "formal trials"), " · ",
                CountLabel(a.Trials.Count(x => x.Tutorial), "tutorial trial", "tutorial trials"), " · ",
                CountLabel(a.Trials.Count(x => x.Practice), "exam or practice trial", "exam or practice trials"), " · ",
                CountLabel(a.Trials.Count(x => x.Scope == "Unknown"), "trial of unknown phase", "trials of unknown phase"), " · ",
                CountLabel(a.Ratings.Count, "rating", "ratings"), " · Completed blocks ", a.EndedBlocks, " / ",
                a.PlannedBlocks.HasValue ? a.PlannedBlocks.Value.ToString(Inv) : "Unknown", ".</p>");
            Add("<p>Source · ", H(a.RunKind), " / ", H(a.Source), ". ",
                source.Read.ChainVerified ? "The VRAW integrity chain was verified." :
                    "The CSV was parsed without verifying the original integrity chain.",
                " File integrity alone cannot establish complete session coverage.</p>");
            if (a.ParticipantId != null)
                Add("<p>Participant ", H(a.ParticipantId), " · ", H(a.ParticipantTask), " · Block order ", H(a.ConditionOrder),
                    " · Lists ", H(a.ListByBlock), " · Initial B target ", H(a.BInitialTarget), " · Control mode ", H(a.ControlMode), "</p>");
            if (a.TrainingEyeExpectation == "NOT_REQUESTED_TRAINING")
                Add("<p>Eye capture begins with the first formal countdown and can continue through questionnaires and rest periods. ",
                    "Training deliberately omits eye capture. Leave training validity undefined instead of assigning 0% or counting missing samples. ",
                    "Training responses are still recorded. Check coverage in each formal block.</p>");
            foreach (string warning in a.Warnings)
                Note(warning, true);
            if (a.WozPoseHolds.Count > 0)
                Add("<p>WoZ operator pose holds · ", a.WozPoseHolds.Count, " observations, ",
                    a.WozPoseHolds.Count(x => !x.FollowingObservedTime.HasValue), " without a following endpoint. ",
                    "The times in woz_pose_holds.csv bound software observations. Exact display duration and participant gaze require separate evidence.</p>");
            Training(a);
            Performance(a);
            Ratings(a);
            EyeQuality(a);
            Add("</section>");
        }

        void Training(StudyAnalysis a)
        {
            if (a.TrainingAttempts.Count == 0)
                return;
            Add("<h3>Tutorial and practice exam</h3><p>Training trials are excluded from formal results. ",
                "Flags identify missing or inconsistent training records.</p>");
            Begin("Phase / protocol", "Attempt", "Recorded score", "Pass mark", "Result", "Flags");
            foreach (var p in a.TrainingAttempts.OrderBy(x => x.Attempt))
            {
                string status = !p.CompletionObserved ? "Completion unrecorded" : !p.Passed.HasValue ? "Unknown" :
                    p.Passed.Value ? "Passed" : "Failed or returned to tutorial";
                Row(p.Scope + " / " + (p.TrainingProtocol ?? "Legacy"), p.Attempt, N(p.CorrectFirst) + " / " + N(p.Planned),
                    N(p.Threshold), status, String.Join(", ", p.Flags));
            }
            End();
        }

        void Performance(StudyAnalysis a)
        {
            Add("<h3>Formal accuracy and reaction time</h3><p>Stroop accuracy uses unambiguous responses. ",
                "Visual search also counts explicit timeouts as incorrect. RT includes correct, uninterrupted trials with consistent timing. ",
                "The analyser retains long responses. Visual search RT includes finding and selecting the item with the controller. ",
                "Results are shown separately for 12 and 24 items.</p>");
            Begin("Block / condition", "Task / rule", "Congruence / items", "Scored / trials", "Timeouts", "Accuracy", "Correct RTs",
                "Median (ms)", "Mean (ms)");
            foreach (var b in a.Summaries().Where(x => x.Scope == "Formal"))
            {
                string level = b.TaskKind == "VisualSearch" ? b.SetSize.HasValue ? b.SetSize.Value.ToString(Inv) : "Unknown" : b.Congruence;
                Row(b.Block + " / " + b.Condition, b.TaskKind + " / " + b.Rule, level, b.AccuracyN + " / " + b.Trials,
                    b.TimedOut, Percent(b.Accuracy), b.RtN, Ms(b.MedianRt, 1), Ms(b.MeanRt, 1));
            }
            End();
        }

        void Ratings(StudyAnalysis a)
        {
            Add("<h3>Questionnaire responses</h3><p>Each item is reported separately. ",
                "The report does not combine items into a perceived evaluation score.</p>");
            Begin("Block / condition", "Item", "Rating", "Version", "Flags");
            foreach (var r in a.Ratings)
                Row(r.Block + " / " + r.Condition, r.Item, r.Value, r.Version, r.Flags);
            End();
        }

        void EyeQuality(StudyAnalysis a)
        {
            Add("<h3>Eye tracking and areas of interest</h3><p>Native samples cannot be aligned reliably to blocks, so rates cover the recording. ",
                "Area proportions use recorded task context and can include repeated native samples. ",
                "They cannot establish fixation duration.</p>");
            if (a.EyeAvailability.Any(x => x.State == "MISSING"))
                Note("Eye tracking data were unavailable or the client failed. See eye_availability.csv for reasons and observation times. " +
                    "DATA_RESUMED means that samples returned. Verify gaze validity and calibration separately. " +
                    "Behavioural results remain available independently.", true);
            foreach (var e in a.EyeGroups.Where(x => x.AcquisitionRows > 0))
                Add("<p>Native samples ", N(e.AcquisitionRows), " · Callback rate ", N(e.ObservedHz, 1),
                    " Hz · Valid combined rays ", N(e.CombinedValid), " / ", N(e.AcquisitionRows),
                    " · SDK calibration states ", H(StudyAnalysisFiles.Counts(e.Calibration)), ".</p>");
            Begin("Block / condition / segment", "Valid AOI / observations", "Board", "Eyes", "Rest of face");
            foreach (var e in a.EyeGroups.Where(x => x.Phase == "MainTask"))
            {
                string condition = a.Condition(e.Block);
                bool absent = condition == "D" || condition == "NoAvatar";
                Row(e.Block + " / " + condition + " / " + e.Segment, e.AoiEligible + " / " + e.Observations,
                    AoiPercent(e, "Task"), absent ? "N/A" : AoiPercent(e, "Eyes"), absent ? "N/A" : AoiPercent(e, "RemainingFace"));
            }
            End();
        }

        static string AoiPercent(StudyEyeGroup e, string key)
        {
            long count;
            e.Aoi.TryGetValue(key, out count);
            return Percent(e.AoiEligible == 0 ? (double?) null : (double) count / e.AoiEligible);
        }

        static string Percent(double? value) => value.HasValue ? N(value * 100, 1) + "%" : "—";

        void Files(string methods)
        {
            Add("<section class='panel files' id='files'><h2>Data and methods</h2>",
                "<p>Keep the original files. Each analysis creates a new folder. CSV times are in seconds unless labelled otherwise. ",
                "Block indices start at zero.</p>");
            Links("Behaviour and ratings", "trials", "blocks", "contrasts", "training_attempts", "visual_search_items",
                "visual_search_events", "ratings");
            Links("Eye tracking and poses", "eye_quality", "eye_availability", "woz_pose_holds", "aoi_observations");
            Links("Source records", "sources", "event_counts");
            Add("<h3>Before drawing conclusions</h3><p>Check task rules, interruptions, missing data and long RTs. ",
                "Compare tracking quality across conditions and retain the questionnaire version. ",
                "Use the prespecified study design, participant IDs and cleaning rules for statistical inference.</p>",
                "<details><summary>Analysis methods</summary><pre>", H(methods), "</pre></details>",
                "<p><a href='methods.txt'>Open methods.txt</a></p></section>",
                "<footer>Local analysis. Keep this research data private.<a href='#top'>Back to top ↑</a></footer></main></body></html>");
        }
    }
}
#endif
