#if STROOP_XR_PREVIEW
using System;
using AvatarStroop.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AvatarStroop.Unity
{
    public sealed partial class ViveStroopDevelopmentBootstrap
    {
        readonly PilotRunState pilotScreen = new PilotRunState();

        internal void DrawPilotConsole()
        {
            if (rig.PilotQuitting)
            {
                PilotDesktop.Brand("Closing");
                PilotDesktop.Center(40, 250, 960, 80, "Closing Vive-Study...", 29, PilotDesktop.Ink);
                return;
            }
            var command = pilotPrepared ? pilotRun.Draw(ReadPilotScreen()) : pilotSetup.Draw(rig.PilotToolsAvailable);
            if (command != PilotCommand.None) PilotAction(() => RunPilotCommand(command));
        }

        PilotRunState ReadPilotScreen()
        {
            var s = pilotScreen;
            // XR startup failure can close the link before the operator sees the reason.
            var room = pilotLink?.Room;
            s.Operator = PilotOperator;
            s.Session = pilotSession;
            s.Ended = pilotClosed;
            s.Consent = pilotConsent;
            s.RoomReady = room?.RoomReady == true;
            s.Code = room?.RoomCode;
            s.PeerJoined = room?.PeerConnected == true;
            s.Connected = pilotLink?.Connected == true;
            s.RoomInfo = room?.Status ?? "Disconnected";
            if (pilotLink != null && (s.Connected || s.Ended))
                s.RoomInfo += "\nNetwork     Superseded updates: " + pilotLink.Superseded +
                    "   /   Longest local service gap: " + Math.Round(pilotLink.LongestServiceGap * 1000) + " ms";
            s.CanRetry = CanReturnToPilotSetup;
            s.ViewRunning = rig.ViewRunning;
            s.HeadReady = rig.HeadReady;
            s.Focused = s.HeadReady && rig.XrFocused;
            s.HeadDetail = !s.ViewAttempted ? "Not started" : room == null ? rig.PilotViewFailure : rig.Status + (s.ViewRunning && !s.HeadReady ? " " + rig.CurrentHeadDiagnostic : "");
            s.ControllerReady = PilotControllerReady;
            s.Controller = PilotControllerStatus;
            s.NeedsEye = PilotNeedsEye;
            s.Gaze = s.NeedsEye && pilotEyeValid;
            s.EyeInfo = !s.NeedsEye || !s.ViewRunning ? "Off" : pilotPoll == null ? "Waiting for HTC eye tracking." :
                pilotPoll.Runtime + "   /   Calibration " + pilotPoll.Calibration + "   /   Gaze " + (s.Gaze ? "valid" : "unavailable");
            s.PeerPose = PilotPeerPoseReady;
            s.PeerEnded = pilotPeerStatus.Ended;
            var peer = PilotCurrentRemote;
            s.PeerEye = s.PeerPose && peer != null && peer.EyeValid;
            s.PeerFormal = s.PeerPose && peer?.Phase == nameof(PilotPhase.Formal);
            s.RemotePhase = peer == null ? null : WorldSpaceExperimentView.PilotObserverActivity(peer.Phase);
            s.Writer = pilotRecorder?.Status ?? "Not started";
            s.Output = pilotRecorder?.FilePath;
            s.Writing = pilotClosingClips.Count > 0 || (pilotRecorder != null && !pilotRecorder.WorkerExited);
            s.CsvClosed = pilotRecorder != null && pilotRecorder.Completed && pilotRecorder.Failure == null;
            s.Notice = pilotRecorder?.Failure ?? pilotNotice ?? (room == null ? rig.PilotViewFailure : null);
            s.StartWait = pilotSession?.Phase == PilotPhase.BlockReady ? PilotBlockWaitReason : null;
            return s;
        }

        bool CanReturnToPilotSetup => pilotClosed && !pilotPeerStatus.Ended && pilotLink != null && pilotLink.Room.Terminal &&
            !pilotScreen.ViewAttempted && !rig.ViewRunning && pilotConsent == 0 && pilotRecorder == null;

        void ReturnToPilotSetup()
        {
            if (!CanReturnToPilotSetup) return;
            pilotLink.Dispose();
            pilotLink = null;
            pilotPrepared = false;
            pilotSession = null;
            pilotClips = null;
            pilotClosed = false;
            pilotScreen.ConfirmSent = false;
            pilotSetup.Navigate(PilotOperator ? PilotSetupPanel.Page.Role : PilotSetupPanel.Page.Review);
            PilotOperator = false;
            EnterPilot();
        }

        void RunPilotCommand(PilotCommand command)
        {
            switch (command)
            {
                case PilotCommand.Create: PreparePilot(true); break;
                case PilotCommand.Join: PreparePilot(false); break;
                case PilotCommand.RetryRoom: ReturnToPilotSetup(); break;
                case PilotCommand.Diagnostics:
                case PilotCommand.Validation:
                    if (!pilotPrepared && rig.PilotToolsAvailable)
                        SceneManager.LoadScene(command == PilotCommand.Diagnostics ?
                            ViveStudyEyeDiagnosticsController.SceneName : ViveGazeValidationController.SceneName);
                    break;
                case PilotCommand.Exit: rig.PilotQuit(); break;
                case PilotCommand.StartHeadset:
                    if (!pilotClosed && !rig.ViewRunning && pilotLink.Room.RoomReady)
                    {
                        pilotScreen.ViewAttempted = true;
                        rig.PilotStartView();
                    }
                    break;
                case PilotCommand.ConfirmPeer:
                    pilotLink.Room.ConfirmPeer();
                    pilotScreen.ConfirmSent = true;
                    break;
                case PilotCommand.BeginBlock:
                    RequestPilotBlockStart();
                    pilotNotice = null;
                    break;
                case PilotCommand.RequestExam: pilotSession.RequestExam(); break;
                case PilotCommand.BeginExam: pilotSession.BeginExam(); break;
                case PilotCommand.Continue: pilotSession.Continue(); break;
                case PilotCommand.Withdraw: WithdrawPilot(); break;
                case PilotCommand.OpenCsv: PilotDesktopFiles.OpenCsv(pilotRecorder); break;
                default: throw new ArgumentOutOfRangeException(nameof(command));
            }
        }
    }
}
#endif
