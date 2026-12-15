#if STROOP_XR_PREVIEW
using System;
using System.Collections.Generic;
using System.IO;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;

namespace AvatarStroop.Unity
{
    // Composition root. The desktop owns an editable draft, while the running
    // protocol consumes a frozen assignment and loaded replay trajectories.
    public sealed partial class ViveStroopDevelopmentBootstrap
    {
        internal bool PilotSelected { get; private set; }
        internal bool PilotOperator { get; private set; }
        readonly PilotSetupPanel pilotSetup = new PilotSetupPanel();
        readonly PilotRunPanel pilotRun = new PilotRunPanel();
        PilotSession pilotSession;
        PilotSessionRecorder pilotRecorder;
        PilotEyeCapture pilotEyeCapture;
        PilotWozLink pilotLink;
        YokedTrajectoryPlayer pilotReplay;
        YokedTrajectoryRecorder pilotClipRecorder;
        readonly List<YokedTrajectoryRecorder> pilotClosingClips = new List<YokedTrajectoryRecorder>();
        IReadOnlyDictionary<PilotTask, YokedTrajectory> pilotClips;
        readonly VivePreviewTrackpadInput pilotPad = new VivePreviewTrackpadInput(ViveFixedTrackpadMapping.Create(), .5);
        string pilotObserver, pilotNotice;
        string pilotOutput = "", pilotStateKey = "", pilotLastState = "", pilotLastCaptureIssue;
        bool pilotPrepared, pilotEyeAgreed, pilotClosed;
        int pilotConsent, pilotRating = 3, pilotTutorialSelection, pilotEventCursor, pilotRecordBlock = -1, pilotInputFrame = -1;
        long pilotClipSequence;
        double pilotNextSend, pilotTrackingLost = -1, pilotEyeBoundary, pilotTaskChoiceTime;
        PilotPhase pilotPreviousPhase;
        ViveProEyePoll pilotPoll;
        bool pilotEyeValid;
        Vec3 pilotEyeDirection;

        void SelectPackagedPilot()
        {
            if (File.Exists(Path.Combine(Path.GetDirectoryName(Application.dataPath), "contingency-pilot.enabled")))
                EnterPilot();
        }

        void EnterPilot()
        {
            PilotSelected = true;
            sharedClock = new MonotonicClock("pilot-" + Guid.NewGuid().ToString("N"));
        }

        internal bool PilotNeedsEye => pilotPrepared && !pilotClosed &&
            (PilotOperator || pilotConsent >= 2 && pilotEyeAgreed && pilotSession != null &&
                (pilotSession.Phase == PilotPhase.BlockReady || pilotSession.EyeRecordingRequested));

        internal bool PilotPadColours => pilotSession != null && pilotConsent >= 2 && pilotSession.Configuration.ShowPadColours &&
            (pilotSession.Task == PilotTask.InkColour || pilotSession.Task == PilotTask.WordMeaning) &&
            (pilotSession.Phase == PilotPhase.Tutorial || pilotSession.Phase == PilotPhase.Exam || pilotSession.Phase == PilotPhase.Formal);

        // The older development build still offers an explicit opt-in.
        bool DrawPilotEntry()
        {
            if (!PilotSelected && !configured && !rig.ViewRunning &&
                GUILayout.Button("Open Vive-Study contingency pilot", GUILayout.Height(48))) EnterPilot();
            return PilotSelected;
        }

        void PilotAction(Action action)
        {
            try { action(); }
            catch (Exception error)
            {
                pilotNotice = error.Message;
                if (!pilotPrepared) pilotSetup.ReportError(pilotNotice);
                Debug.LogWarning("PILOT_ACTION: " + pilotNotice);
            }
        }

        void PreparePilot(bool asOperator)
        {
            if (pilotPrepared) throw new InvalidOperationException("A session is already prepared.");
            if (!ViveWozPhotonConfiguration.TryLoad(out var appId, out var region, out var issue))
                throw new InvalidOperationException(issue);

            PilotPreparedStudy study = null;
            if (!asOperator && !pilotSetup.Draft.TryPrepare(WorldSpaceExperimentView.GeometryVersion, out study, out issue))
                throw new ArgumentException(issue);

            var session = study == null ? null : new PilotSession(study.Configuration, sharedClock);
            string output = study == null ? "" : Path.Combine(Path.GetDirectoryName(Application.dataPath),
                "PilotData", study.Configuration.ParticipantId, study.Configuration.SessionId);
            PilotOperator = asOperator;
            PreparePilotView();
            view.SetPilotNotice("Getting ready", "The classroom opens after pairing.");
            pilotLink = new PilotWozLink(appId, region, sharedClock, asOperator, study?.RoomCode);
            pilotSession = session;
            pilotOutput = output;
            pilotClips = study?.Clips;
            pilotObserver = study?.ObserverId;
            pilotNotice = null;
            pilotPrepared = true;
            pilotRenderGate = new PilotRenderGate();
            pilotRenderCamera = null;
            pilotCameraOrdinal = 0;
            Camera.onPostRender -= PilotAfterRender;
            Camera.onPostRender += PilotAfterRender;
        }

        void PreparePilotView()
        {
            if (view == null || rig == null || sharedClock == null)
                throw new InvalidOperationException("The pilot requires its scene view, rig and shared clock.");
            // This adapter owns the single mapping and controller legend. Input
            // registration stays in BeginView, immediately before XR starts.
            view.ConfigurePilotObserver(PilotOperator);
            view.SetViveLegacyPreviewNotice(false);
        }
    }
}
#endif
