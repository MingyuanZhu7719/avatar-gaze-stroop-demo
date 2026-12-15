using System;
using System.Collections.Generic;
using System.Globalization;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;

namespace AvatarStroop.Unity
{
    // Adapter to the established classroom, backpack geometry, VIVE legend,
    // feedback symbol and fireworks. It does not own task timing or responses.
    public sealed partial class WorldSpaceExperimentView
    {
        bool pilotViewActive,pilotObserver,pilotObserverReferenceSet,pilotAvatarVisible;
        PilotSession pilotSession;
        PilotTrial pilotDisplayedTrial;
        bool pilotDisplayedCue;
        // Both headsets share the board centre's eye level. The operator
        // stands clear of the frame on the participant's right. These points
        // do not depend on the preview mesh, a live pose or an eye pivot.
        public static Vector3 PilotParticipantEyePosition =>
            new Vector3(TaskDisplayPosition.x,TaskDisplayPosition.y,CenteredParticipantReference.z);
        PilotPeerFrame pilotPeer;
        PilotReadiness pilotOperatorReadiness;
        bool pilotParticipantDelayed;
        int pilotRating=3,pilotTutorialSelection,pilotRenderedFrame=-1;
        string pilotNoticeTitle,pilotNoticeBody,pilotRenderedTrial;
        PilotPhase? pilotLastPhase;
        double pilotPhaseChangedAt;
        Vector3 pilotObserverEyeReference;
        Quaternion pilotObserverFacingReference;
        Vector3 pilotOriginalAvatarPosition,pilotOriginalHeadLocalPosition;
        Quaternion pilotOriginalAvatarRotation,pilotOriginalHeadLocalRotation;
        public Camera PilotCamera {get{return presentationCamera;}}
        // World-space axes of the last requested avatar presentation. A
        // head-forward substitute is visible but never a valid gaze sample.
        public bool PilotAvatarGazeValid {get;private set;}
        public Vector3 PilotAvatarGazeDirection {get;private set;}
        public Vector3 PilotAvatarHeadForward {get;private set;}
        public Vector3 PilotObserverEyePosition {get{CapturePilotObserverReference();return pilotObserverEyeReference;}}
        public Quaternion PilotObserverFacing {get{CapturePilotObserverReference();return pilotObserverFacingReference;}}
        public bool PilotTargetVisible => pilotViewActive && !pilotObserver && pilotSession != null &&
            pilotSession.TargetPreviewActive && PresentationIsAvailable() &&
            String.IsNullOrEmpty(pilotNoticeTitle) && String.IsNullOrEmpty(pilotNoticeBody) &&
            visualSearchRoot != null && visualSearchRoot.gameObject.activeInHierarchy &&
            visualSearchCue != null && visualSearchCue.Root.gameObject.activeInHierarchy &&
            pilotSession.CurrentTrial?.Stimulus?.VisualSearch == shownVisualSearch;
        public bool PilotTrialVisible
        {
            get
            {
                if(!pilotViewActive||pilotObserver||pilotSession==null||pilotSession.CurrentTrial==null||
                    !String.IsNullOrEmpty(pilotNoticeTitle)||!String.IsNullOrEmpty(pilotNoticeBody)||!PresentationIsAvailable())return false;
                var phase=pilotSession.Phase;
                if(!IsPilotTrial(phase))return false;
                if(pilotSession.TargetPreviewActive)return false;
                return pilotSession.CurrentTrial.IsVisualSearch?VisualSearchMeshesAvailable():
                    stimulusText!=null&&stimulusText.gameObject.activeInHierarchy&&stimulusText.GetComponent<Renderer>().enabled;
            }
        }
        // Set only after the existing TextMesh/backpack render witnesses pass.
        // This is a software render timestamp, not a physical photon-onset claim.
        public string PilotRenderedTrialId
        {get{return pilotRenderedFrame==Time.frameCount&&PilotTrialVisible&&pilotSession.CurrentTrial.Id==pilotRenderedTrial?pilotRenderedTrial:null;}}

        void RecordPilotCompletedRender(bool observed,string trial,int frame)
        {
            if(observed&&PilotTrialVisible&&trial==pilotSession.CurrentTrial.Id)
            {pilotRenderedTrial=trial;pilotRenderedFrame=frame;}
        }
        void CapturePilotObserverReference()
        {
            RequireLayout();if(pilotObserverReferenceSet)return;
            // A shorter shared baseline increases angular eye separation in
            // both headsets without zooming the task or moving a received pose.
            // Keep the partner at the same bearing relative to the stimulus.
            var boardSide=TaskDisplayPosition+Vector3.right*1.25f;
            pilotObserverEyeReference=Vector3.Lerp(PilotParticipantEyePosition,boardSide,.75f);
            pilotOriginalAvatarPosition=avatarRoot.position;pilotOriginalAvatarRotation=avatarRoot.rotation;
            pilotOriginalHeadLocalPosition=avatarHead.localPosition;pilotOriginalHeadLocalRotation=avatarHead.localRotation;
            Vector3 toward=PilotParticipantEyePosition-pilotObserverEyeReference;toward.y=0;
            pilotObserverFacingReference=Quaternion.LookRotation(toward.normalized,Vector3.up);
            pilotObserverReferenceSet=true;
        }
        void EnsurePilotPresentation()
        {
            RequireLayout();if(pilotViewActive)return;
            CapturePilotObserverReference();
            LoadPilotStudio();
            pilotViewActive=true;
            viveUnconfiguredPreview=false;viveTaskPreview=true;headsetPreview=true;
            poseWarning="";faultCaption="";hasPresentationFault=false;
            EnsureViveControllerLegend(ViveFixedTrackpadMapping.Create());
            SetHeadsetPreviewCore("","");EnsureHudLayout();EnsurePhaseAnimation();
            if(worldMenuBacking!=null)worldMenuBacking.GetComponent<Renderer>().sharedMaterial.color=PilotNavy;
            if(footerBacking!=null)footerBacking.GetComponent<Renderer>().sharedMaterial.color=PilotNavy;
            SetQuestionnaireLanguage("en");
        }
        public void ConfigurePilotObserver(bool isOperator)
        {
            EnsurePilotPresentation();pilotObserver=isOperator;role=isOperator?Actor.Operator:Actor.Participant;
            HidePilotPerson();
            ConfigureStudioBoard(isOperator);
            EnsureHudLayout();
            ConfigurePilotWall(isOperator);
            avatarRoot.SetPositionAndRotation(pilotOriginalAvatarPosition,pilotOriginalAvatarRotation);
            avatarHead.localPosition=pilotOriginalHeadLocalPosition;avatarHead.localRotation=pilotOriginalHeadLocalRotation;
            if(isOperator)
            {
                // The XR rig and the physical task centre share both clients'
                // coordinates. Only the operator's display face pivots in place.
                avatarRoot.localRotation=Quaternion.identity;
                avatarRoot.position=PilotParticipantEyePosition-avatarHead.localPosition-(leftEye.localPosition+rightEye.localPosition)*.5f;
                HidePilotTaskContent();
            }
            LayoutHud();
        }
        public void SetPilotNotice(string title,string body)
        {SetPilotNotice(title,body,-1);}
        void SetPilotNotice(string title,string body,int recordingChoice)
        {
            EnsurePilotPresentation();pilotNoticeTitle=title;pilotNoticeBody=body;pilotRecordingChoice=recordingChoice;
            if(!String.IsNullOrEmpty(title)||!String.IsNullOrEmpty(body))
            {pilotRenderedFrame=-1;HidePilotPerson();HidePilotTaskContent();}
            LayoutHud();
        }
        public void SetPilotOperatorState(PilotPeerFrame frame,
            PilotReadiness local = PilotReadiness.Unknown, bool delayed = false)
        {
            EnsurePilotPresentation();if(!pilotObserver)throw new InvalidOperationException("Operator presentation required.");
            if(frame==null||!frame.SharePose||!frame.HeadValid)HidePilotPerson();
            pilotPeer=frame;
            pilotOperatorReadiness=local;
            pilotParticipantDelayed=delayed;
            HidePilotTaskContent();LayoutHud();
        }
        public void ApplyPilotSession(PilotSession session,int rating,int tutorialSelection)
        {
            if(session==null)throw new ArgumentNullException("session");
            EnsurePilotPresentation();if(pilotObserver)throw new InvalidOperationException("Participant presentation required.");
            pilotSession=session;pilotRating=Mathf.Clamp(rating,0,5);pilotTutorialSelection=Mathf.Clamp(tutorialSelection,0,1);
            if(pilotLastPhase!=session.Phase){pilotLastPhase=session.Phase;pilotPhaseChangedAt=Time.realtimeSinceStartupAsDouble;pilotRenderedFrame=-1;}
            var trial=session.CurrentTrial;
            if(session.Phase!=PilotPhase.Formal||session.Condition==PilotCondition.NoAvatar)HidePilotPerson();
            // An immutable trial has two possible search presentations. Rebuild
            // only when either changes. Render witnesses, ray/hover, AOI, pose
            // and the response clock still run on each camera frame.
            bool showing=trial!=null&&IsPilotTrial(session.Phase);
            bool cue=session.TargetPreviewActive;
            if(showing&&ReferenceEquals(trial,pilotDisplayedTrial)&&pilotDisplayedCue==cue)return;
            pilotDisplayedTrial=showing?trial:null;pilotDisplayedCue=cue;pilotHintTrial=null;
            var mapped=MapPilotPhase(session.Phase);
            var view=new TaskView {Phase=mapped,BlockIndex=Math.Max(0,session.BlockIndex),UsesTutorial=true,
                TrialId=trial==null?null:trial.Id,Stimulus=trial==null?null:trial.Stimulus,
                ResponseRule=session.Task==PilotTask.WordMeaning?ResponseRule.WordMeaning:ResponseRule.InkColor,
                TaskKind=session.Task==PilotTask.VisualSearch?TaskKind.VisualSearch:TaskKind.Stroop,
                VisualSearch=trial!=null&&trial.IsVisualSearch?trial.Stimulus.VisualSearch:null,
                VisualSearchArrayPresented=!session.TargetPreviewActive,
                TutorialCorrect=trial==null?null:trial.Correct,TutorialExpectedAnswer=trial==null?null:trial.ExpectedAnswer,
                PracticeCorrect=session.ExamCorrect,PracticeTrialCount=10,PracticePassed=session.ExamPassed,
                QuestionnaireItem=session.QuestionText,ReadyEnabled=session.RestRemaining<=0,
                OperatorAvatarVisible=false,ParticipantAvatarVisible=false};
            // Direction trials use the established stimulus renderer/witness;
            // this dummy word is never recorded or displayed as a colour trial.
            if(trial!=null&&trial.Direction.HasValue)view.Stimulus=new Stimulus(Colour.Red,Colour.Red);
            ApplyTaskView(view);
            if(trial!=null&&trial.Direction.HasValue)
            {
                stimulusText.text=PilotArrow(trial.Direction.Value);stimulusText.color=Color.white;
                stimulusText.characterSize=.035f;stimulusText.transform.localScale=Vector3.one;
            }
            else stimulusText.characterSize=StimulusCharacterSize;
            if(trial!=null&&trial.IsVisualSearch)
            {
                // The pilot coordinator owns the existing 1.5-second preview.
                // Do not add a second independent renderer countdown.
                visualSearchCueElapsed=cue?0:VisualSearchTrial.TargetPreviewSeconds;
                if(cue)SetVisualSearchPointer(Vector3.zero,Vector3.forward,false);
                visualSearchRawArrayHeld=false;RefreshVisualSearchArrayVisibility();
            }
            LayoutHud();
        }
        static Phase MapPilotPhase(PilotPhase phase)
        {
            switch(phase)
            {
                case PilotPhase.Tutorial:return Phase.Tutorial;
                case PilotPhase.TutorialFeedback:return Phase.TutorialFeedback;
                case PilotPhase.ExamReady:return Phase.PracticeExamReady;
                case PilotPhase.Exam:return Phase.Practice;
                case PilotPhase.ExamResult:return Phase.PracticeExamResult;
                case PilotPhase.Countdown:return Phase.Countdown;
                case PilotPhase.Formal:return Phase.MainTask;
                case PilotPhase.Questionnaire:return Phase.Questionnaire;
                case PilotPhase.Rest:return Phase.Rest;
                case PilotPhase.Ended:return Phase.Ended;
                default:return Phase.BlockReady;
            }
        }
        static string PilotArrow(PilotDirection direction)
        {switch(direction){case PilotDirection.Up:return "↑";case PilotDirection.Right:return "→";case PilotDirection.Down:return "↓";default:return "←";}}
        static bool IsPilotTrial(PilotPhase phase)
        {return phase==PilotPhase.Tutorial||phase==PilotPhase.Exam||phase==PilotPhase.Formal;}

        void RefreshPilotHints()
        {
            bool hint=pilotSession.Phase==PilotPhase.Tutorial||pilotSession.Configuration.ShowHints;
            bool colour=pilotSession.Task==PilotTask.InkColour||pilotSession.Task==PilotTask.WordMeaning;
            if(controllerLegend!=null)controllerLegend.gameObject.SetActive(false);
            if(viveControllerLegend!=null)viveControllerLegend.gameObject.SetActive(hint&&colour);
            if(tutorialBoardInstructions==null&&hint&&pilotSession.Task!=PilotTask.VisualSearch)
                tutorialBoardInstructions=Text("PilotBoardInstructions",contentRoot,BoardPosition+new Vector3(0,-.35f,-.065f),.014f,64,new Color(.93f,.97f,1f));
            if(tutorialBoardInstructions!=null)
            {
                tutorialBoardInstructions.gameObject.SetActive(hint&&pilotSession.Task!=PilotTask.VisualSearch);
                if(hint&&pilotSession.Task!=PilotTask.VisualSearch)
                    FitBoardInstruction(tutorialBoardInstructions,PilotTaskInstructions(pilotSession.Task),.014f,1.25f,.24f);
            }
            if(visualSearchControls!=null&&pilotSession.Task==PilotTask.VisualSearch)
                visualSearchControls.gameObject.SetActive(hint);
        }
        void HidePilotPerson()
        {
            if(pilotAvatarVisible||avatarRoot.gameObject.activeSelf)
            {
                avatarRoot.gameObject.SetActive(false);
                avatarRevision++;
            }
            pilotAvatarVisible=PilotAvatarGazeValid=false;
            PilotAvatarGazeDirection=PilotAvatarHeadForward=Vector3.zero;
            HeadHeld=EyesHeld=true;
        }

        public void ApplyPilotAvatar(Vec3 position,Rotation head,Vec3 eye,bool headValid,bool eyeValid,bool visible)
        {
            EnsurePilotPresentation();
            headValid=headValid&&position.IsFinite&&head.IsUnit;eyeValid=eyeValid&&eye.IsUnit;
            if(!visible||!headValid||!String.IsNullOrEmpty(pilotNoticeTitle)||!String.IsNullOrEmpty(pilotNoticeBody))
            {
                HidePilotPerson();
                return;
            }
            if(avatarLabel!=null)avatarLabel.gameObject.SetActive(false);
            HeadHeld=false;EyesHeld=!eyeValid;
            PilotAvatarGazeValid=eyeValid;
            Quaternion q=new Quaternion((float)head.X,(float)head.Y,(float)head.Z,(float)head.W);
            avatarHead.rotation=q;
            Vector3 eyeOffset=(leftEye.localPosition+rightEye.localPosition)*.5f;
            var eyeCentre=new Vector3((float)position.X,(float)position.Y,(float)position.Z);
            avatarHead.position=eyeCentre-avatarHead.TransformVector(eyeOffset);
            PoseStudioPerson(eyeCentre);
            if(eyeValid)
            {
                Vector3 local=Quaternion.Inverse(q)*new Vector3((float)eye.X,(float)eye.Y,(float)eye.Z);
                Vector3 up=Mathf.Abs(Vector3.Dot(local.normalized,Vector3.up))>.999f?Vector3.forward:Vector3.up;
                leftEye.localRotation=rightEye.localRotation=Quaternion.LookRotation(local,up);
            }
            // The observer, participant and replay use the same invalid-eye
            // presentation. Clear the last fixation immediately on signal loss.
            else leftEye.localRotation=rightEye.localRotation=Quaternion.identity;
            PilotAvatarHeadForward=avatarHead.forward.normalized;
            PilotAvatarGazeDirection=leftEye.forward.normalized;
            pilotAvatarVisible=true;
            if(!avatarRoot.gameObject.activeSelf)avatarRoot.gameObject.SetActive(true);
            avatarRevision++;
        }
        public bool PilotAoiRenderMatches => eyeAoiLastRenderFrame==Time.frameCount&&
            eyeAoiLastRenderTaskRevision==presentationRevision&&eyeAoiLastRenderAvatarRevision==avatarRevision&&
            PresentationIsAvailable()&&presentationCamera!=null&&presentationCamera.targetTexture==null;

        public Dictionary<string,string> PilotGazeAoi(Vector3 origin,Vector3 direction,bool valid)
        {
            var result=new Dictionary<string,string> {
                {"aoi_schema","pilot-exclusive-surface-proxy-v1"},{"aoi_category","invalid"},
                {"aoi_reason","invalid_ray"},{"aoi_accuracy","unvalidated"},{"geometry_version",PilotSceneVersion},{"tracking_frame",PilotConfiguration.TrackingFrame},
                {"render_frame",eyeAoiLastRenderFrame.ToString(CultureInfo.InvariantCulture)},
                {"render_unity_seconds",eyeAoiLastRenderUnitySeconds.HasValue?eyeAoiLastRenderUnitySeconds.Value.ToString("R",CultureInfo.InvariantCulture):""},
                {"task_revision",presentationRevision.ToString(CultureInfo.InvariantCulture)},
                {"avatar_revision",avatarRevision.ToString(CultureInfo.InvariantCulture)},
                {"avatar_visible",pilotAvatarVisible?"true":"false"},
                {"world_origin",PilotVector(origin)},{"world_direction",PilotVector(direction)} };
            if(!pilotViewActive||pilotObserver||pilotSession==null||pilotSession.Phase!=PilotPhase.Formal)
            {result["aoi_category"]="outside_task";result["aoi_reason"]="outside_formal_task";return result;}
            if(!PilotAoiRenderMatches)
            {result["aoi_reason"]="no_matching_completed_render";return result;}
            // Record the axes the participant actually saw, including Yoked and
            // synthetic direct gaze. Never promote fallback to a measured eye.
            if(pilotAvatarVisible)
            {
                result["avatar_eye_origin"]=PilotVector((leftEye.position+rightEye.position)*.5f);
                result["avatar_gaze_direction"]=PilotVector(PilotAvatarGazeDirection);
                result["avatar_head_forward"]=PilotVector(PilotAvatarHeadForward);
                result["avatar_gaze_valid"]=PilotAvatarGazeValid?"true":"false";
                result["avatar_gaze_mode"]=!PilotAvatarGazeValid?"head_forward":
                    pilotSession.Condition==PilotCondition.SustainedGaze?"synthetic":
                    pilotSession.Condition==PilotCondition.Yoked?"replayed":"live";
            }
            ResolveEyeAoiGeometry();var geometries=new ViveEyeAoiGeometry[6];var matrices=new Matrix4x4[6];
            bool complete=true;
            for(int i=0;i<6;i++)
            {
                var target=eyeAoiGeometry[i];bool needed=i==0||pilotAvatarVisible;
                bool enabled=needed&&target!=null&&AoiRendererEnabled(target)&&AoiFiniteTransform(target);
                if(needed&&!enabled)complete=false;
                geometries[i]=new ViveEyeAoiGeometry(EyeAoiNames[i],enabled,target==null?new Vec3():AoiVec(target.position),
                    target==null?Rotation.Identity:AoiRotation(target.rotation),target==null?new Vec3():AoiVec(target.lossyScale));
                if(target!=null)
                {
                    matrices[i]=target.worldToLocalMatrix;
                    var q=target.rotation;
                    result["geometry_"+EyeAoiNames[i]]=(enabled?"1":"0")+";"+PilotVector(target.position)+";"+
                        q.x.ToString("R",CultureInfo.InvariantCulture)+"/"+q.y.ToString("R",CultureInfo.InvariantCulture)+"/"+
                        q.z.ToString("R",CultureInfo.InvariantCulture)+"/"+q.w.ToString("R",CultureInfo.InvariantCulture)+";"+PilotVector(target.lossyScale);
                }
            }
            if(!complete){result["aoi_reason"]="geometry_unavailable";return result;}
            if(!valid||!AoiFinite(origin)||!AoiFinite(direction)||direction.sqrMagnitude<=0)return result;
            result["aoi_category"]=ClassifyViveAoi(geometries,matrices,origin,direction.normalized);
            result["aoi_reason"]="valid_surface_proxy";return result;
        }
        static string PilotVector(Vector3 value)
        {return value.x.ToString("R",CultureInfo.InvariantCulture)+"/"+value.y.ToString("R",CultureInfo.InvariantCulture)+"/"+value.z.ToString("R",CultureInfo.InvariantCulture);}
        void HidePilotTaskContent()
        {
            pilotDisplayedTrial=null;
            if(stimulusText!=null)stimulusText.gameObject.SetActive(false);
            SuppressVisualSearchStimulus();
            if(tutorialBoardInstructions!=null)tutorialBoardInstructions.gameObject.SetActive(false);
            if(controllerLegend!=null)controllerLegend.gameObject.SetActive(false);
            if(viveControllerLegend!=null)viveControllerLegend.gameObject.SetActive(false);
        }
    }
}
