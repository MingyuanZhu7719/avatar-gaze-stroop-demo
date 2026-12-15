#if STROOP_XR_PREVIEW
using System;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;

namespace AvatarStroop.Unity
{
    public sealed partial class ViveStroopPreviewRig
    {
        internal ViveProEyePoll PilotEyePoll {get;private set;}
        internal ViveProEyeWorker PilotWorker {get{return worker;}}
        bool pilotEyeAttempted;
        internal Vector3 PilotHeadPosition {get{return previewCamera.transform.position;}}
        internal Quaternion PilotHeadRotation {get{return previewCamera.transform.rotation;}}
        internal void PilotStartView(){BeginView();}
        internal bool PilotToolsAvailable => ViveControlledRecordingBuildPolicy.Available &&
            !ViewRunning && worker == null && !quitRequested && !development.Configured && !development.RecordingBlocked;
        internal bool PilotQuitting => quitRequested;
        internal string PilotViewFailure => lastViewFailure ?? status;
        internal void PilotQuit() { RequestQuit(); }

        void PlacePilotHeadset()
        {
            if(development==null||!development.PilotSelected)return;
            previewCamera.transform.SetLocalPositionAndRotation(rawPosition,rawRotation);
            if(development.PilotOperator)
            {
                Quaternion turn=view.PilotObserverFacing*Quaternion.Inverse(Quaternion.Euler(0,previewCamera.transform.eulerAngles.y,0));
                trackingOrigin.rotation=turn*trackingOrigin.rotation;
            }
            AlignPilotPosition(development.PilotOperator);
        }

        internal void AlignPilotPosition(bool observer)
        {
            Vector3 anchor=observer?view.PilotObserverEyePosition:WorldSpaceExperimentView.PilotParticipantEyePosition;
            Vector3 centre=previewCamera.transform.position;
            if(!ViveStartPoseStability.AcceptsVerticalShift(centre.y,anchor.y))
                throw new InvalidOperationException("Check the headset tracking origin before starting.");
            // Move the application rig, including the controller ray, never the
            // tracked camera or its rotation. Preserve all subsequent 6DoF motion.
            trackingOrigin.position+=anchor-centre;
        }
        void UpdatePilotRig()
        {
            if(stopping)FinishStop();
            if(quitRequested&&!starting&&!running&&!stopping&&worker==null){Application.Quit();return;}
            if(!running||starting){development.PollPilot(false);return;}
            try
            {
                ReadHead();
                bool needEye=development.PilotNeedsEye;
                if(!needEye)
                {
                    development.StopPilotEyeCapture();PilotEyePoll=null;pilotEyeAttempted=false;
                    if(worker!=null&&!stopping)StopEye();
                }
                else if(worker==null&&!stopping&&!restartBlocked&&!pilotEyeAttempted&&headReady&&XrFocused)
                {
                    pilotEyeAttempted=true;
                    worker=ViveProEyeWorker.CreateInstalled(clock,ReadHead);
                    if(!worker.Start())SetStatus("Eye client could not start. Missing gaze will be recorded.");
                }
                PilotEyePoll=worker!=null&&!stopping?worker.Poll():null;
                development.PollPilot(headReady&&XrFocused);
            }
            catch(Exception e){development.FailPilot("Headset/eye adapter: "+e.GetType().Name);}
        }
    }
}
#endif
