#if STROOP_XR_PREVIEW
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;

namespace AvatarStroop.Unity
{
    public sealed partial class ViveStroopDevelopmentBootstrap
    {
        internal bool PilotSelected {get;private set;}
        internal bool PilotOperator {get;private set;}
        PilotSession pilotSession;
        PilotSessionRecorder pilotRecorder;
        PilotEyeCapture pilotEyeCapture;
        PilotWozLink pilotLink;
        YokedTrajectoryPlayer pilotReplay;
        YokedTrajectoryRecorder pilotClipRecorder;
        readonly List<YokedTrajectoryRecorder> pilotClosingClips=new List<YokedTrajectoryRecorder>();
        readonly Dictionary<PilotTask,YokedTrajectory> pilotClips=new Dictionary<PilotTask,YokedTrajectory>();
        readonly bool[] pilotTasks={true,false,false,false,false};
        readonly string[] pilotClipPaths={"","","","",""};
        readonly VivePreviewTrackpadInput pilotPad=new VivePreviewTrackpadInput(ViveFixedTrackpadMapping.Create(),.5);
        string pilotId="P001",pilotSlot="0",pilotDuration="120",pilotRoom="",pilotObserver="R01",pilotNotice="Select tasks and enter an anonymous participant ID.";
        string pilotOutput="",pilotStateKey="",pilotLastState="",pilotLastCaptureIssue;
        bool pilotLibrary,pilotHints=true,pilotColours=true,pilotAllowReplacement=true,pilotPrepared,pilotEyeAgreed,pilotClosed,pilotWantStart;
        int pilotConsent,pilotRating=3,pilotTutorialSelection,pilotEventCursor,pilotRecordBlock=-1,pilotInputFrame=-1;
        long pilotClipSequence;
        double pilotNextSend,pilotTrackingLost=-1,pilotEyeBoundary,pilotTaskChoiceTime;
        PilotPhase pilotPreviousPhase;
        ViveProEyePoll pilotPoll;
        bool pilotEyeValid;
        Vec3 pilotEyeDirection;
        void SelectPackagedPilot()
        {
            if(!File.Exists(Path.Combine(Path.GetDirectoryName(Application.dataPath),"contingency-pilot.enabled")))return;
            PilotSelected=true;sharedClock=new MonotonicClock("pilot-"+Guid.NewGuid().ToString("N"));
        }
        internal bool PilotNeedsEye {get{return pilotPrepared&&!pilotClosed&&(PilotOperator||pilotConsent>=2&&pilotEyeAgreed&&pilotSession!=null&&
            (pilotSession.Phase==PilotPhase.BlockReady||pilotSession.EyeRecordingRequested));}}
        internal bool PilotPadColours {get{return pilotSession!=null&&pilotConsent>=2&&pilotSession.Configuration.ShowPadColours&&
            (pilotSession.Task==PilotTask.InkColour||pilotSession.Task==PilotTask.WordMeaning)&&
            (pilotSession.Phase==PilotPhase.Tutorial||pilotSession.Phase==PilotPhase.Exam||pilotSession.Phase==PilotPhase.Formal);}}

        bool DrawPilotEntry()
        {
            if(!PilotSelected)
            {
                if(!configured&&!rig.ViewRunning&&GUILayout.Button("New study pilot: Live / Yoked / sustained gaze / no avatar",GUILayout.Height(48)))
                {PilotSelected=true;sharedClock=new MonotonicClock("pilot-"+Guid.NewGuid().ToString("N"));}
                if(!PilotSelected)return false;
            }
            GUILayout.Label("VIVE-STUDY | CONTINGENCY PILOT");
            GUILayout.Label("Five optional tasks. Protocol parameters are saved with each session.");
            if(!pilotPrepared)
            {
                PilotOperator=GUILayout.Toggle(PilotOperator,"This computer is the researcher / Operator");
                if(!PilotOperator)
                {
                    GUILayout.Label("Anonymous participant ID");pilotId=GUILayout.TextField(pilotId);
                    GUILayout.Label("Enrollment slot (0 = first; keep this assignment for this participant)");pilotSlot=GUILayout.TextField(pilotSlot);
                    pilotLibrary=GUILayout.Toggle(pilotLibrary,"Independent source-library session (Live only)");
                    for(int i=0;i<5;i++)
                    {
                        pilotTasks[i]=GUILayout.Toggle(pilotTasks[i],((PilotTask)i).ToString());
                        if(pilotTasks[i]&&!pilotLibrary){GUILayout.Label("Assigned Yoked clip for "+(PilotTask)i);pilotClipPaths[i]=GUILayout.TextField(pilotClipPaths[i]);}
                    }
                    GUILayout.Label("Seconds per formal block (pilot default 120)");pilotDuration=GUILayout.TextField(pilotDuration);
                    pilotHints=GUILayout.Toggle(pilotHints,"Show task instructions during exam and formal trials");
                    pilotColours=GUILayout.Toggle(pilotColours,"Show four colours on trackpad during colour-task questions");
                    pilotAllowReplacement=GUILayout.Toggle(pilotAllowReplacement,"Offer one replacement for each interrupted block at task end");
                    GUILayout.Label("Observer ID for clip provenance (same trained researcher)");pilotObserver=GUILayout.TextField(pilotObserver);
                    GUILayout.Label("Operator Photon room code");pilotRoom=GUILayout.TextField(pilotRoom).ToUpperInvariant();
                }
                if(GUILayout.Button(PilotOperator?"Prepare Operator and create room":"Prepare study and validate assigned clips",GUILayout.Height(45)))PilotAction(PreparePilot);
            }
            else
            {
                if(pilotLink!=null)
                {
                    GUILayout.Label("Room: "+pilotLink.Room.RoomCode+" | "+pilotLink.Room.Status);
                    if(PilotOperator&&pilotLink.Room.PeerConnected&&!pilotLink.Room.PeerConfirmed&&GUILayout.Button("Confirm this participant"))PilotAction(()=>pilotLink.Room.ConfirmPeer());
                }
                if(!rig.ViewRunning&&GUILayout.Button("Start headset classroom",GUILayout.Height(44)))PilotAction(()=>rig.PilotStartView());
                GUILayout.Label(rig.HeadReady?"Headset tracked":"Headset: "+rig.CurrentHeadDiagnostic);
                GUILayout.Label(rig.Status);
                if(pilotPoll!=null)GUILayout.Label("Eye runtime: "+pilotPoll.Runtime+" | Calibration: "+pilotPoll.Calibration+" | Current gaze: "+(pilotEyeValid?"valid":"unavailable"));
                if(PilotOperator)GUILayout.Label("The headset shows the participant only during Live. Questions and answers are never sent to this view.");
                else if(pilotSession!=null)
                {
                    GUILayout.Label("Participant: "+pilotSession.Configuration.ParticipantId+" | Task: "+pilotSession.Task+" | "+pilotSession.Phase);
                    GUILayout.Label("Condition: "+pilotSession.Condition+" | Block: "+pilotSession.BlockIndex+" | Attempt: "+pilotSession.BlockAttempt);
                    if(pilotSession.Phase==PilotPhase.BlockReady&&GUILayout.Button("Begin block (when tracking and source are ready)",GUILayout.Height(44)))pilotWantStart=true;
                    if(pilotSession.Phase==PilotPhase.TutorialFeedback&&GUILayout.Button("Continue tutorial"))PilotAction(()=>pilotSession.Continue());
                    if((pilotSession.Phase==PilotPhase.Tutorial||pilotSession.Phase==PilotPhase.TutorialFeedback)&&GUILayout.Button("Participant requests practice exam"))PilotAction(()=>pilotSession.RequestExam());
                    if(pilotSession.Phase==PilotPhase.ExamReady&&GUILayout.Button("Begin 10-question practice exam"))PilotAction(()=>pilotSession.BeginExam());
                    if(pilotSession.Phase==PilotPhase.ExamResult&&GUILayout.Button("Continue after exam result"))PilotAction(()=>pilotSession.Continue());
                    if(pilotSession.Phase==PilotPhase.Rest)GUILayout.Label("Minimum rest remaining: "+Math.Ceiling(pilotSession.RestRemaining)+" seconds");
                    if((pilotSession.Phase==PilotPhase.TaskComplete||pilotSession.Phase==PilotPhase.Rest&&pilotSession.RestRemaining<=0)&&GUILayout.Button("Continue when participant is ready"))PilotAction(()=>pilotSession.Continue());
                    if(pilotSession.Phase!=PilotPhase.Ended&&GUILayout.Button("Withdraw and keep existing partial data"))PilotAction(()=>pilotSession.Withdraw());
                }
                if(pilotRecorder!=null)GUILayout.Label("CSV: "+pilotRecorder.FilePath+"\nWriter: "+pilotRecorder.Status+(pilotRecorder.Failure==null?"":" | "+pilotRecorder.Failure));
                if(!String.IsNullOrEmpty(pilotOutput))GUILayout.Label("Output folder: "+pilotOutput);
            }
            GUILayout.Label(pilotNotice);
            return true;
        }
        void PilotAction(Action action){try{action();}catch(Exception e){pilotNotice=e.Message;Debug.LogWarning("PILOT_ACTION: "+e.Message);}}
        void PreparePilot()
        {
            if(pilotPrepared)throw new InvalidOperationException("A session is already prepared.");
            string appId,region,issue;
            if(!ViveWozPhotonConfiguration.TryLoad(out appId,out region,out issue))throw new InvalidOperationException(issue);
            if(!PilotOperator)
            {
                int slot;double seconds;
                if(!Int32.TryParse(pilotSlot,out slot)||!Double.TryParse(pilotDuration,NumberStyles.Float,CultureInfo.InvariantCulture,out seconds))throw new ArgumentException("Enter a numeric enrollment slot and duration.");
                var tasks=new List<PilotTask>();for(int i=0;i<5;i++)if(pilotTasks[i])tasks.Add((PilotTask)i);
                var config=new PilotConfiguration(pilotId,slot,tasks,blockSeconds:seconds,showHints:pilotHints,showPadColours:pilotColours,sourceLibraryOnly:pilotLibrary,allowReplacement:pilotAllowReplacement);
                YokedClipMetadata.Token(pilotObserver,"observerId");
                pilotClips.Clear();
                if(!pilotLibrary)foreach(var task in config.Tasks)
                {
                    var clip=YokedTrajectoryFile.Load(pilotClipPaths[(int)task].Trim().Trim('"'));
                    clip.Metadata.ValidateRecipient(config.ParticipantId,task.ToString(),WorldSpaceExperimentView.GeometryVersion,config.BlockSeconds);
                    if(!String.Equals(clip.Metadata.ObserverId,pilotObserver,StringComparison.Ordinal))throw new InvalidOperationException("The assigned clip uses a different observer ID.");
                    clip.ValidatePilotSource(.3,config.LiveEyeLossSeconds);pilotClips.Add(task,clip);
                }
                pilotSession=new PilotSession(config,sharedClock);
                pilotOutput=Path.Combine(Path.GetDirectoryName(Application.dataPath),"PilotData",config.ParticipantId,config.SessionId);
            }
            PreparePilotView();
            pilotLink=new PilotWozLink(appId,region,sharedClock,PilotOperator,PilotOperator?null:pilotRoom);
            pilotPrepared=true;Camera.onPostRender+=PilotAfterRender;
            pilotNotice=PilotOperator?"Start the headset view, then confirm the intended participant.":"Start the headset view. The participant will make the recording/sharing choices there.";
            view.SetPilotNotice("Ready","Please wait for the researcher to start the headset view.");
        }
        void PreparePilotView()
        {
            if(view==null||rig==null||sharedClock==null)throw new InvalidOperationException("The pilot requires its scene view, rig and shared clock.");
            // The pilot adapter owns its fixed mapping and legend. Calling the
            // legacy ConfigureViveDevelopmentPreview first creates the same
            // legend twice and aborts both roles before room creation. Retain
            // the legacy duplicate-configuration guard; use the pilot entry
            // point for both first preparation and a preconfigured pilot view.
            view.ConfigurePilotObserver(PilotOperator);
            view.SetViveLegacyPreviewNotice(false);
            // Input registration belongs to BeginView/PrepareInputBeforeXr,
            // immediately before the XR loader starts, for either pilot role.
        }
        void ServicePilot()
        {
            if(!pilotPrepared)return;
            try
            {
                if(pilotLink!=null)pilotLink.Service();
                if(pilotLink!=null&&pilotLink.Room.Terminal&&!pilotClosed)FailPilot("Photon connection ended: "+(pilotLink.Failure??"closed"));
                if(pilotRecorder!=null&&pilotRecorder.Failure!=null&&!pilotClosed)FailPilot("CSV writer failed: "+pilotRecorder.Failure);
                for(int i=pilotClosingClips.Count-1;i>=0;i--)if(pilotClosingClips[i].WorkerExited)
                {var clip=pilotClosingClips[i];if(!clip.Completed)pilotNotice="Clip incomplete: "+clip.Fault;clip.Dispose();pilotClosingClips.RemoveAt(i);}
                DrainPilotEvents();
            }
            catch(Exception e){FailPilot("Service: "+e.Message);}
        }
        internal void PollPilot(bool ready)
        {
            if(!pilotPrepared||pilotClosed||device==null||pilotInputFrame==Time.frameCount)return;
            pilotInputFrame=Time.frameCount;
            try
            {
                var inputPhase=pilotSession==null?PilotPhase.Setup:pilotSession.Phase;
                var phase=pilotSession==null?Phase.Preparation:PilotLegacyPhase(pilotSession.Phase);
                var input=device.Read(phase,ready);bool usable=ready&&input.InputReady;
                pilotPoll=rig.PilotEyePoll;ReadPilotGaze();
                if(PilotOperator){PollPilotOperator(ready,input);return;}
                if(pilotConsent<2)
                {
                    view.SetPilotNotice(pilotConsent==0?"Task recording":"Eye tracking and Live sharing",pilotConsent==0?
                        "Save your anonymous task responses locally?\nTrigger: agree   Menu: decline":
                        "Record gaze during formal blocks and share\nhead/gaze with the observer during Live?\nTrigger: agree   Menu: decline");
                    if(usable&&input.MenuDown){pilotSession.Withdraw();pilotConsent=2;pilotClosed=true;view.SetPilotNotice("Session ended","Please speak with the researcher.");return;}
                    if(usable&&input.TriggerDown)
                    {
                        if(pilotConsent==0)pilotTaskChoiceTime=sharedClock.Now;
                        pilotConsent++;
                        if(pilotConsent==2)
                        {
                            pilotEyeAgreed=true;pilotRecorder=new PilotSessionRecorder(pilotOutput,pilotSession.Configuration.ParticipantId,pilotSession.Configuration.SessionId);
                            pilotRecorder.RecordObservation(sharedClock.Now,"recording_choices",new Dictionary<string,string>{
                                {"task_recording","true"},{"formal_eye_recording","true"},{"live_head_eye_cloud_sharing","true"},
                                {"task_choice_poll_seconds",N(pilotTaskChoiceTime)},{"eye_choice_poll_seconds",N(sharedClock.Now)},
                                {"prompt_version","pilot-software-choices-v1"},{"scope","software_choices_not_ethics_consent"}});
                            foreach(var assigned in pilotClips)
                            {
                                var meta=assigned.Value.Metadata;
                                pilotRecorder.RecordObservation(sharedClock.Now,"yoked_assignment",new Dictionary<string,string>{
                                    {"task",assigned.Key.ToString()},{"clip_id",meta.ClipId},{"clip_sha256",assigned.Value.SourceSha256},
                                    {"source_participant_id",meta.SourceParticipantId},{"source_session_id",meta.SourceSessionId},
                                    {"observer_id",meta.ObserverId},{"coordinate_frame",meta.CoordinateFrameId},
                                    {"duration_seconds",N(meta.DurationSeconds)},{"timeline_basis",meta.TimelineBasis},
                                    {"assignment_policy","researcher_preassigned_before_training"}});
                            }
                            view.SetPilotNotice(null,null);pilotSession.BeginTutorial();DrainPilotEvents();
                        }
                    }
                    return;
                }
                if(pilotClosed)return;
                if(!ready||!input.DeviceReady)
                {
                    if(pilotTrackingLost<0)pilotTrackingLost=sharedClock.Now;
                    if(sharedClock.Now-pilotTrackingLost>=.3&&(pilotSession.Phase==PilotPhase.Formal||pilotSession.Phase==PilotPhase.Countdown&&pilotSession.EyeRecordingRequested))pilotSession.InterruptBlock("headset_or_focus_unavailable");
                }
                else pilotTrackingLost=-1;
                pilotStateKey=pilotSession.Configuration.SessionId+":"+pilotSession.TaskIndex+":"+pilotSession.BlockIndex;
                bool live=pilotSession.Condition==PilotCondition.Live&&(pilotSession.Phase==PilotPhase.BlockReady||pilotSession.Phase==PilotPhase.Countdown||pilotSession.Phase==PilotPhase.Formal);
                SendPilotPose(live&&ready,pilotStateKey,pilotSession.Task.ToString(),pilotSession.Phase.ToString(),pilotSession.Condition.ToString());
                PilotPeerFrame peer;bool peerReady=pilotLink.TryPose(pilotStateKey,.3,out peer);
                pilotSession.SetLiveEyeAvailability(pilotEyeValid&&peerReady&&peer.EyeValid,"participant_or_observer_eye_unavailable");
                if(pilotWantStart&&pilotSession.Phase==PilotPhase.BlockReady&&usable&&!input.TriggerHeld&&!input.Trackpad.Pressed&&!input.MenuHeld)
                {
                    if(pilotSession.CanBeginBlock)
                    {pilotWantStart=false;pilotSession.BeginBlock();}
                    else pilotNotice="Waiting for current head/gaze from both participants. Complete HTC calibration if needed.";
                }
                pilotSession.Tick();
                if(pilotSession.Phase==PilotPhase.Formal&&pilotSession.Condition==PilotCondition.Live&&!peerReady)
                    pilotSession.InterruptBlock("operator_pose_expired_300ms");
                UpdatePilotSource(peerReady?peer:null);
                UpdatePilotCapture();
                // An edge observed before Tick changed the panel cannot answer
                // a questionnaire or acknowledge a page that has never rendered.
                if(usable&&inputPhase==pilotSession.Phase)PollPilotAnswer(input);
                if(pilotSession.Phase!=pilotPreviousPhase){pilotPad.Reset();questionnaireGate=null;pilotTutorialSelection=0;pilotRating=3;pilotPreviousPhase=pilotSession.Phase;}
                view.ApplyPilotSession(pilotSession,pilotRating,pilotTutorialSelection);
                DrainPilotEvents();
                if(pilotSession.Phase==PilotPhase.Ended)FinishPilot();
            }
            catch(Exception e){FailPilot("Pilot frame: "+e.Message);}
        }
        void PollPilotOperator(bool ready,ViveStroopDeviceFrame input)
        {
            view.SetPilotNotice(null,null);
            var remote=pilotLink.Latest;
            bool share=remote!=null&&remote.SharePose&&sharedClock.Now-remote.ReceivedAt<=.3;
            SendPilotPose(share&&ready,remote==null?"waiting":remote.StateKey,"",remote==null?"Waiting":remote.Phase,remote==null?"":remote.Condition);
            view.SetPilotOperatorState(remote);
            view.ApplyPilotAvatar(remote==null?new Vec3():remote.Position,remote==null?Rotation.Identity:remote.HeadRotation,
                remote==null?new Vec3(0,0,1):remote.EyeDirection,share&&remote.HeadValid,share&&remote.EyeValid,share);
        }
        void ReadPilotGaze()
        {
            pilotEyeValid=false;pilotEyeDirection=new Vec3(0,0,1);
            var e=pilotPoll==null?null:pilotPoll.Eye;Vec3 unit;
            if(e==null||e.NoUser||pilotPoll.Runtime!=ViveEyeRuntimeState.Working||!pilotPoll.EyeDeviceConnected||e.Combined==null||!e.Combined.DirectionReportedValid||
                sharedClock.Now-e.ObservedLocalSeconds<0||sharedClock.Now-e.ObservedLocalSeconds>.1||!ViveProEyeSdkDirection.TryGetUnitDirection(e.Combined.Direction,out unit))return;
            Vector3 world=rig.PilotHeadRotation*new Vector3((float)-unit.X,(float)unit.Y,(float)unit.Z);
            pilotEyeDirection=ToVec(world.normalized);pilotEyeValid=rig.HeadReady;
        }
        void SendPilotPose(bool share,string key,string task,string phase,string condition)
        {
            if(pilotLink==null||!pilotLink.Connected)return;
            string state=key+"/"+phase+"/"+share;
            if(sharedClock.Now<pilotNextSend&&state==pilotLastState)return;
            pilotNextSend=sharedClock.Now+1.0/30;pilotLastState=state;
            var q=rig.PilotHeadRotation;
            pilotLink.Send(new PilotPeerFrame{StateKey=key,Task=task,Phase=phase,Condition=condition,SharePose=share,HeadValid=share&&rig.HeadReady,
                EyeValid=share&&pilotEyeValid,Position=ToVec(rig.PilotHeadPosition),HeadRotation=new Rotation(q.x,q.y,q.z,q.w),EyeDirection=pilotEyeDirection});
        }
        void PollPilotAnswer(ViveStroopDeviceFrame input)
        {
            var stage=pilotSession.Phase;var pad=pilotPad.Update(PilotLegacyPhase(stage),input.Trackpad);
            if(stage==PilotPhase.TutorialFeedback||stage==PilotPhase.Questionnaire)
            {
                if(questionnaireGate==null)questionnaireGate=new ViveQuestionnaireTrackpadGate(.5);
                int change=questionnaireGate.Observe(true,true,true,input.Trackpad);
                if(stage==PilotPhase.TutorialFeedback&&change!=0)pilotTutorialSelection=1-pilotTutorialSelection;
                else pilotRating=Math.Max(1,Math.Min(5,pilotRating-change));
                if(input.TriggerDown){if(stage==PilotPhase.Questionnaire)pilotSession.SubmitRating(pilotRating);else if(pilotTutorialSelection==1)pilotSession.RequestExam();else pilotSession.Continue();}
                else if(stage==PilotPhase.Questionnaire&&pilotSession.QuestionIndex==3&&input.MenuDown)pilotSession.SubmitRating(null,"CannotJudge");
                return;
            }
            if(stage==PilotPhase.Tutorial||stage==PilotPhase.Exam||stage==PilotPhase.Formal)
            {
                var trial=pilotSession.CurrentTrial;if(trial==null||!trial.Onset.HasValue)return;
                if(trial.IsVisualSearch)
                {
                    ViveStroopControllerPose pose;if(!TryGetCurrentControllerPose(out pose))return;
                    Vector3 origin,direction;rig.PilotControllerRay(pose,out origin,out direction);
                    view.SetVisualSearchPointer(origin,direction,true);
                    if(input.TriggerDown){int index;string id;Vector3 hit;if(view.TryHitVisualSearch(origin,direction,out index,out id,out hit))pilotSession.SubmitSearch(id);}
                }
                else if(pad.PressedColour.HasValue)pilotSession.SubmitPad(pad.PressedColour.Value);
                return;
            }
            if(!input.TriggerDown)return;
            if(stage==PilotPhase.ExamReady)pilotSession.BeginExam();
            else if(stage==PilotPhase.ExamResult||stage==PilotPhase.TaskComplete||stage==PilotPhase.Rest&&pilotSession.RestRemaining<=0)pilotSession.Continue();
        }
        internal static Phase PilotLegacyPhase(PilotPhase phase)
        {
            switch(phase){case PilotPhase.Tutorial:return Phase.Tutorial;case PilotPhase.TutorialFeedback:return Phase.TutorialFeedback;
                case PilotPhase.ExamReady:return Phase.PracticeExamReady;case PilotPhase.Exam:return Phase.Practice;case PilotPhase.ExamResult:return Phase.PracticeExamResult;
                case PilotPhase.Countdown:return Phase.Countdown;case PilotPhase.Formal:return Phase.MainTask;case PilotPhase.Questionnaire:return Phase.Questionnaire;
                case PilotPhase.Rest:case PilotPhase.TaskComplete:return Phase.Rest;case PilotPhase.Ended:return Phase.Ended;default:return Phase.BlockReady;}
        }
        void PilotAfterRender(Camera camera)
        {
            if(!PilotSelected||pilotSession==null||pilotConsent<2||pilotClosed||camera!=view.PilotCamera||!rig.HeadReady||!rig.XrFocused||camera.cullingMask==0)return;
            var t=pilotSession.CurrentTrial;
            if(t!=null&&!t.Onset.HasValue&&!pilotSession.TargetPreviewActive&&view.PilotRenderedTrialId==t.Id&&
                (pilotSession.Phase==PilotPhase.Tutorial||pilotSession.Phase==PilotPhase.Exam||pilotSession.Phase==PilotPhase.Formal))
                PilotAction(()=>pilotSession.MarkPresented(t.Id));
            if(pilotRecorder!=null&&pilotSession.EyeRecordingRequested)
            {
                var fields=view.PilotGazeAoi(rig.PilotHeadPosition,new Vector3((float)pilotEyeDirection.X,(float)pilotEyeDirection.Y,(float)pilotEyeDirection.Z),pilotEyeValid);
                foreach(var context in PilotContext())fields[context.Key]=context.Value;
                fields["native_frame"]=pilotPoll==null||pilotPoll.Eye==null?"":pilotPoll.Eye.FrameSequence.ToString(CultureInfo.InvariantCulture);
                fields["native_timestamp"]=pilotPoll==null||pilotPoll.Eye==null?"":pilotPoll.Eye.Timestamp.ToString(CultureInfo.InvariantCulture);
                fields["ray_origin_basis"]="headset_centre_approximation_not_anatomical_eye_origin";
                pilotRecorder.RecordObservation(sharedClock.Now,"gaze_aoi",fields);
            }
        }
        void UpdatePilotCapture()
        {
            if(pilotRecorder==null)return;
            if(!pilotSession.EyeRecordingRequested){StopPilotEyeCapture();return;}
            if(pilotEyeCapture==null&&rig.PilotWorker!=null){pilotEyeBoundary=sharedClock.Now;pilotEyeCapture=new PilotEyeCapture(rig.PilotWorker,pilotRecorder);pilotLastCaptureIssue=null;}
            if(pilotEyeCapture!=null&&pilotEyeCapture.TryStart(pilotEyeBoundary))pilotEyeCapture.Drain(sharedClock.Now,PilotContext());
            string captureIssue=pilotEyeCapture==null?"Native eye capture unavailable: no worker.":pilotEyeCapture.CurrentIssue;
            if(captureIssue!=pilotLastCaptureIssue)
            {
                pilotLastCaptureIssue=captureIssue;
                var changed=PilotContext();changed["capture_issue"]=captureIssue??"";
                changed["capture_id"]=pilotEyeCapture==null?"":pilotEyeCapture.CaptureId;
                changed["state"]=captureIssue==null?"NoCurrentIssue":"UnavailableOrIncomplete";
                pilotRecorder.RecordObservation(sharedClock.Now,"eye_capture_issue",changed);
                if(captureIssue!=null)pilotNotice=captureIssue;
            }
            var fields=PilotContext();fields["eye_valid"]=pilotEyeValid?"true":"false";fields["head_valid"]=rig.HeadReady?"true":"false";
            fields["native_capture_issue"]=captureIssue??"";
            fields["native_capture_started"]=(pilotEyeCapture!=null&&pilotEyeCapture.Started).ToString();
            fields["native_frame"]=pilotPoll==null||pilotPoll.Eye==null?"":pilotPoll.Eye.FrameSequence.ToString(CultureInfo.InvariantCulture);
            fields["native_timestamp"]=pilotPoll==null||pilotPoll.Eye==null?"":pilotPoll.Eye.Timestamp.ToString(CultureInfo.InvariantCulture);
            fields["eye_observed_seconds"]=pilotPoll==null||pilotPoll.Eye==null?"":N(pilotPoll.Eye.ObservedLocalSeconds);
            fields["runtime"]=pilotPoll==null?"Unknown":pilotPoll.Runtime.ToString();
            fields["calibration"]=pilotPoll==null?"Unknown":pilotPoll.Calibration.ToString();
            var p=rig.PilotHeadPosition;var q=rig.PilotHeadRotation;
            fields["head_x"]=N(p.x);fields["head_y"]=N(p.y);fields["head_z"]=N(p.z);
            fields["head_qx"]=N(q.x);fields["head_qy"]=N(q.y);fields["head_qz"]=N(q.z);fields["head_qw"]=N(q.w);
            fields["gaze_world_x"]=N(pilotEyeDirection.X);fields["gaze_world_y"]=N(pilotEyeDirection.Y);fields["gaze_world_z"]=N(pilotEyeDirection.Z);
            fields["observation_basis"]="Unity_update_current_head_not_native_capture";
            pilotRecorder.RecordEye(sharedClock.Now,fields);
        }
        Dictionary<string,string> PilotContext()
        {return new Dictionary<string,string>{{"task",pilotSession.Task.ToString()},{"phase",pilotSession.Phase.ToString()},{"condition",pilotSession.Condition.ToString()},
            {"block_index",pilotSession.BlockIndex.ToString()},{"block_attempt",pilotSession.BlockAttempt.ToString()},{"learning_stage","formal"},
            {"trial_id",pilotSession.CurrentTrial==null?"":pilotSession.CurrentTrial.Id},{"purpose",pilotLibrary?"independent_library":"within_participant_pilot"}};}
        static string N(double value){return value.ToString("R",CultureInfo.InvariantCulture);}
        void UpdatePilotSource(PilotPeerFrame peer)
        {
            bool formal=pilotSession.Phase==PilotPhase.Formal;
            if(!formal)
            {
                view.ApplyPilotAvatar(new Vec3(),Rotation.Identity,new Vec3(0,0,1),false,false,false);
                if(pilotClipRecorder!=null){pilotClipRecorder.RequestComplete();pilotClosingClips.Add(pilotClipRecorder);pilotClipRecorder=null;}
                pilotRecordBlock=-1;pilotReplay=null;return;
            }
            if(pilotSession.Condition==PilotCondition.Yoked)
            {
                var clip=pilotClips[pilotSession.Task];
                if(pilotReplay==null)
                {
                    pilotReplay=new YokedTrajectoryPlayer(clip,.3);pilotReplay.Start(pilotSession.FormalStartTime.Value);
                    var fields=PilotContext();fields["clip_id"]=clip.Metadata.ClipId;fields["source_participant_id"]=clip.Metadata.SourceParticipantId;
                    fields["source_session_id"]=clip.Metadata.SourceSessionId;fields["clip_sha256"]=clip.SourceSha256;fields["playback_rate"]="1";
                    pilotRecorder.RecordObservation(sharedClock.Now,"replay_started",fields);
                }
                var f=pilotReplay.Advance(sharedClock.Now);
                if(f.Status==YokedReplayStatus.Gap||f.Status==YokedReplayStatus.Invalid||f.Status==YokedReplayStatus.Ended)
                {pilotSession.InterruptBlock("replay_"+f.Status);return;}
                view.ApplyPilotAvatar(f.HeadPosition,f.HeadRotation,f.EyeDirection,f.HeadValid,f.EyeValid,true);
                var fields2=PilotContext();fields2["clip_id"]=clip.Metadata.ClipId;fields2["playback_seconds"]=N(f.ElapsedSeconds);
                fields2["source_sequence"]=f.SourceSequence.ToString();fields2["replay_status"]=f.Status.ToString();
                pilotRecorder.RecordObservation(sharedClock.Now,"replay_observation",fields2);
            }
            else if(pilotSession.Condition==PilotCondition.Live)
            {
                if(peer==null)return;
                view.ApplyPilotAvatar(peer.Position,peer.HeadRotation,peer.EyeDirection,peer.HeadValid,peer.EyeValid,true);
                if(pilotRecordBlock!=pilotSession.BlockIndex)
                {
                    pilotRecordBlock=pilotSession.BlockIndex;pilotClipSequence=0;
                    var meta=new YokedClipMetadata("clip-"+Guid.NewGuid().ToString("N"),pilotSession.Configuration.ParticipantId,pilotSession.Configuration.SessionId,
                        pilotObserver,pilotSession.Task.ToString(),WorldSpaceExperimentView.GeometryVersion,pilotSession.Configuration.BlockSeconds,
                        "participant-received-display-request-monotonic",sharedClock.ClockId,pilotLink.Room.OperatorClockId);
                    Directory.CreateDirectory(pilotOutput);pilotClipRecorder=new YokedTrajectoryRecorder(Path.Combine(pilotOutput,meta.ClipId+".yoked.csv"),meta);
                }
                if(!pilotClipRecorder.TryAppend(new YokedTrajectorySample(pilotClipSequence++,pilotSession.FormalElapsedSeconds,peer.Position,peer.HeadRotation,
                    peer.EyeDirection,peer.HeadValid,peer.EyeValid,peer.Sequence,peer.SentAt,peer.ReceivedAt)))
                {pilotSession.InterruptBlock("source_clip_write_failed");pilotNotice="Source clip failed: "+pilotClipRecorder.Fault;return;}
                var fields=PilotContext();fields["pose_age_seconds"]=N(sharedClock.Now-peer.ReceivedAt);fields["held_over_150ms"]=(sharedClock.Now-peer.ReceivedAt>.15).ToString();
                fields["round_trip_ms"]=pilotLink.Room.RoundTripMilliseconds.ToString();fields["eye_valid"]=peer.EyeValid.ToString();
                fields["source_sent_seconds"]=N(peer.SentAt);fields["receipt_seconds"]=N(peer.ReceivedAt);
                fields["source_clock_id"]=pilotLink.Room.OperatorClockId;fields["pose_age_basis"]="local_receipt_age_not_end_to_end_latency";
                pilotRecorder.RecordObservation(sharedClock.Now,"live_pose",fields);
            }
            else if(pilotSession.Condition==PilotCondition.SustainedGaze)
            {
                Vector3 origin=view.PilotObserverEyePosition;Vector3 dir=(rig.PilotHeadPosition-origin).normalized;
                Quaternion rotation=Quaternion.LookRotation(dir,Vector3.up);
                view.ApplyPilotAvatar(ToVec(origin),new Rotation(rotation.x,rotation.y,rotation.z,rotation.w),ToVec(dir),true,true,true);
            }
            else view.ApplyPilotAvatar(new Vec3(),Rotation.Identity,new Vec3(0,0,1),false,false,false);
        }
        void DrainPilotEvents()
        {
            if(pilotSession==null||pilotRecorder==null)return;
            while(pilotEventCursor<pilotSession.Events.Count)
                if(!pilotRecorder.RecordEvent(pilotSession.Events[pilotEventCursor++]))
                {
                    pilotNotice="CSV writer failed: "+pilotRecorder.Failure;
                    if(pilotSession.Phase!=PilotPhase.Ended)pilotSession.TechnicalEnd("recording_unavailable");
                    ShowPilotFailure();
                    StopPilotEyeCapture();pilotRecorder.RequestComplete("RecordingFailed");pilotClosed=true;break;
                }
        }
        internal void StopPilotEyeCapture(){if(pilotEyeCapture!=null){pilotEyeCapture.Stop();pilotEyeCapture=null;}}
        void FinishPilot()
        {
            if(pilotClosed)return;DrainPilotEvents();StopPilotEyeCapture();
            if(pilotClipRecorder!=null){pilotClipRecorder.RequestComplete();pilotClosingClips.Add(pilotClipRecorder);pilotClipRecorder=null;}
            if(pilotRecorder!=null)pilotRecorder.RequestComplete(pilotSession.EndReason);pilotClosed=true;
            if(pilotLink!=null)SendPilotPose(false,pilotStateKey,pilotSession.Task.ToString(),"Ended","");
        }
        internal void FailPilot(string reason)
        {
            pilotNotice=reason;Debug.LogError("PILOT_STOP: "+reason);
            if(pilotSession!=null&&!pilotClosed&&pilotSession.Phase!=PilotPhase.Ended){pilotSession.TechnicalEnd(reason);FinishPilot();}
            pilotClosed=true;
            ShowPilotFailure();
        }
        void ShowPilotFailure()
        {
            if(view==null)return;
            view.ApplyPilotAvatar(new Vec3(),Rotation.Identity,new Vec3(0,0,1),false,false,false);
            view.SetPilotNotice("Session stopped","Please speak with the researcher.\nExisting data is retained; recording is not confirmed.");
        }
        void ClosePilot()
        {
            if(!PilotSelected)return;
            Camera.onPostRender-=PilotAfterRender;StopPilotEyeCapture();
            if(pilotSession!=null&&pilotSession.Phase!=PilotPhase.Ended)pilotSession.Withdraw();
            if(pilotRecorder!=null){DrainPilotEvents();pilotRecorder.Complete(pilotSession==null?"Closed":pilotSession.EndReason,500);}
            if(pilotClipRecorder!=null)pilotClipRecorder.Dispose();
            foreach(var clip in pilotClosingClips)clip.Dispose();pilotClosingClips.Clear();
            if(pilotLink!=null){pilotLink.Dispose();pilotLink=null;}
            pilotClosed=true;
        }
    }
    public sealed partial class ViveStroopPreviewRig
    {
        internal void PilotControllerRay(ViveStroopControllerPose pose,out Vector3 origin,out Vector3 direction)
        {origin=cameraOffset.TransformPoint(pose.LocalPosition);direction=cameraOffset.TransformDirection(pose.LocalRotation*Vector3.forward);}
    }
}
#endif
