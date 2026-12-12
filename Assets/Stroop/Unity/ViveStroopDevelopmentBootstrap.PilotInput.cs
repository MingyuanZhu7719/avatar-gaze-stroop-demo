#if STROOP_XR_PREVIEW
using System;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;

namespace AvatarStroop.Unity
{
    public sealed partial class ViveStroopDevelopmentBootstrap
    {
        void PollPilotRecordingChoice(bool ready)
        {
            if (!rig.ViewRunning) return;
            view.ShowPilotRecordingChoice(pilotConsent);
            if (!ready || !PilotControllerReady) return;
            if (pilotController.MenuDown)
            {
                WithdrawPilot();
                return;
            }
            if (!pilotController.TriggerDown) return;
            if (pilotConsent == 0)
            {
                pilotTaskChoiceTime = sharedClock.Now;
                pilotConsent = 1;
                return;
            }

            pilotConsent = 2;
            pilotEyeAgreed = true;
            OpenPilotRecording();
            view.SetPilotNotice(null, null);
            pilotSession.BeginTutorial();
            DrainPilotEvents();
        }

        void ResetPilotInputOnTransition()
        {
            if (pilotSession.Phase == pilotPreviousPhase) return;
            pilotPad.Reset();
            questionnaireGate = null;
            pilotTutorialSelection = 0;
            pilotRating = 3;
            pilotPreviousPhase = pilotSession.Phase;
        }

        void PollPilotAnswer(ViveStroopDeviceFrame input)
        {
            var stage = pilotSession.Phase;
            switch (stage)
            {
                case PilotPhase.TutorialFeedback:
                case PilotPhase.Questionnaire:
                    PollPilotSelection(input);
                    break;
                case PilotPhase.Tutorial:
                case PilotPhase.Exam:
                case PilotPhase.Formal:
                    PollPilotTrial(input);
                    break;
                case PilotPhase.ExamReady:
                    if (input.TriggerDown) pilotSession.BeginExam();
                    break;
                case PilotPhase.ExamResult:
                case PilotPhase.TaskComplete:
                case PilotPhase.Rest:
                    if (input.TriggerDown && pilotSession.RestRemaining <= 0) pilotSession.Continue();
                    break;
            }
        }

        void PollPilotSelection(ViveStroopDeviceFrame input)
        {
            if (questionnaireGate == null) questionnaireGate = new ViveQuestionnaireTrackpadGate(.5);
            int change = questionnaireGate.Observe(true, true, true, input.Trackpad);
            if (pilotSession.Phase == PilotPhase.TutorialFeedback)
            {
                if (change != 0) pilotTutorialSelection = 1 - pilotTutorialSelection;
                if (!input.TriggerDown) return;
                if (pilotTutorialSelection == 1) pilotSession.RequestExam();
                else pilotSession.Continue();
                return;
            }

            pilotRating = Math.Max(1, Math.Min(5, pilotRating - change));
            if (input.TriggerDown) pilotSession.SubmitRating(pilotRating);
            else if (pilotSession.QuestionIndex == 3 && input.MenuDown)
                pilotSession.SubmitRating(null, "CannotJudge");
        }

        void PollPilotTrial(ViveStroopDeviceFrame input)
        {
            // Consume presses even before onset so a held click cannot answer
            // the next trial the instant its stimulus becomes visible.
            var pad = pilotPad.Update(PilotLegacyPhase(pilotSession.Phase), input.Trackpad);
            var trial = pilotSession.CurrentTrial;
            if (trial == null || !trial.Onset.HasValue) return;
            if (!trial.IsVisualSearch)
            {
                if (pad.PressedColour.HasValue) pilotSession.SubmitPad(pad.PressedColour.Value, pilotInputSampleTime);
                return;
            }

            ViveStroopControllerPose pose;
            if (!TryGetCurrentControllerPose(out pose)) return;
            Vector3 origin, direction;
            rig.PilotControllerRay(pose, out origin, out direction);
            view.SetVisualSearchPointer(origin, direction, true);
            if (!input.TriggerDown) return;
            int index;
            string id;
            Vector3 hit;
            if (view.TryHitVisualSearch(origin, direction, out index, out id, out hit))
                pilotSession.SubmitSearch(id, pilotInputSampleTime);
            else
                pilotSession.SubmitSearch(null, pilotInputSampleTime);
        }

        internal static Phase PilotLegacyPhase(PilotPhase phase)
        {
            switch (phase)
            {
                case PilotPhase.Tutorial: return Phase.Tutorial;
                case PilotPhase.TutorialFeedback: return Phase.TutorialFeedback;
                case PilotPhase.ExamReady: return Phase.PracticeExamReady;
                case PilotPhase.Exam: return Phase.Practice;
                case PilotPhase.ExamResult: return Phase.PracticeExamResult;
                case PilotPhase.Countdown: return Phase.Countdown;
                case PilotPhase.Formal: return Phase.MainTask;
                case PilotPhase.Questionnaire: return Phase.Questionnaire;
                case PilotPhase.Rest:
                case PilotPhase.TaskComplete: return Phase.Rest;
                case PilotPhase.Ended: return Phase.Ended;
                default: return Phase.BlockReady;
            }
        }
    }

    public sealed partial class ViveStroopPreviewRig
    {
        internal void PilotControllerRay(ViveStroopControllerPose pose, out Vector3 origin, out Vector3 direction)
        {
            origin = cameraOffset.TransformPoint(pose.LocalPosition);
            direction = cameraOffset.TransformDirection(pose.LocalRotation * Vector3.forward);
        }
    }
}
#endif
