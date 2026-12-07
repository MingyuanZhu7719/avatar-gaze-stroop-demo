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
        PilotPeerFrame pilotPeer;
        int pilotRating=3,pilotTutorialSelection,pilotRenderedFrame=-1;
        string pilotNoticeTitle,pilotNoticeBody,pilotRenderedTrial;
        PilotPhase? pilotLastPhase;
        double pilotPhaseChangedAt;
        Vector3 pilotObserverEyeReference;
        Quaternion pilotObserverFacingReference;
        Vector3 pilotOriginalAvatarPosition,pilotOriginalHeadLocalPosition;
        Quaternion pilotOriginalAvatarRotation,pilotOriginalHeadLocalRotation;
        public Camera PilotCamera {get{return presentationCamera;}}
        public Vector3 PilotObserverEyePosition {get{CapturePilotObserverReference();return pilotObserverEyeReference;}}
        public Quaternion PilotObserverFacing {get{CapturePilotObserverReference();return pilotObserverFacingReference;}}
        public bool PilotTrialVisible
        {
            get
            {
                if(!pilotViewActive||pilotObserver||pilotSession==null||pilotSession.CurrentTrial==null||
                    !String.IsNullOrEmpty(pilotNoticeTitle)||!String.IsNullOrEmpty(pilotNoticeBody)||!PresentationIsAvailable())return false;
                var phase=pilotSession.Phase;
                if(phase!=PilotPhase.Tutorial&&phase!=PilotPhase.Exam&&phase!=PilotPhase.Formal)return false;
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
            pilotObserverEyeReference=(leftEye.position+rightEye.position)*.5f;
            pilotOriginalAvatarPosition=avatarRoot.position;pilotOriginalAvatarRotation=avatarRoot.rotation;
            pilotOriginalHeadLocalPosition=avatarHead.localPosition;pilotOriginalHeadLocalRotation=avatarHead.localRotation;
            Vector3 toward=CenteredParticipantReference-pilotObserverEyeReference;toward.y=0;
            pilotObserverFacingReference=Quaternion.LookRotation(toward.normalized,Vector3.up);
            pilotObserverReferenceSet=true;
        }
        void EnsurePilotPresentation()
        {
            RequireLayout();if(pilotViewActive)return;
            CapturePilotObserverReference();pilotViewActive=true;
            viveUnconfiguredPreview=false;viveTaskPreview=true;headsetPreview=true;
            poseWarning="";faultCaption="";hasPresentationFault=false;
            EnsureViveControllerLegend(new Dictionary<ViveTrackpadDirection,Colour>{
                {ViveTrackpadDirection.Up,Colour.Red},{ViveTrackpadDirection.Right,Colour.Green},
                {ViveTrackpadDirection.Down,Colour.Blue},{ViveTrackpadDirection.Left,Colour.Yellow}});
            SetHeadsetPreviewCore("","");EnsureHudLayout();EnsurePhaseAnimation();
            SetQuestionnaireLanguage("en");
        }
        public void ConfigurePilotObserver(bool isOperator)
        {
            EnsurePilotPresentation();pilotObserver=isOperator;role=isOperator?Actor.Operator:Actor.Participant;
            EnsureHudLayout();
            avatarRoot.SetPositionAndRotation(pilotOriginalAvatarPosition,pilotOriginalAvatarRotation);
            avatarHead.localPosition=pilotOriginalHeadLocalPosition;avatarHead.localRotation=pilotOriginalHeadLocalRotation;
            if(isOperator)
            {
                // Keep both clients in exactly the same classroom coordinates.
                // The XR rig moves to the observer eye reference; do not rotate
                // the room or turn the writing surface toward the observer.
                avatarRoot.localRotation=Quaternion.identity;
                avatarRoot.position=CenteredParticipantReference-avatarHead.localPosition-(leftEye.localPosition+rightEye.localPosition)*.5f;
                var environment=contentRoot.Find("ClassroomEnvironment");
                if(environment!=null&&environment.Find("OperatorFrontWall")==null)
                    Primitive("OperatorFrontWall",PrimitiveType.Cube,environment,new Vector3(0,1.5f,-1.05f),new Vector3(6,3,.10f),new Color(.70f,.72f,.70f));
                HidePilotTaskContent();
            }
            LayoutHud();
        }
        public void SetPilotNotice(string title,string body)
        {
            EnsurePilotPresentation();pilotNoticeTitle=title;pilotNoticeBody=body;
            if(!String.IsNullOrEmpty(title)||!String.IsNullOrEmpty(body))
            {pilotRenderedFrame=-1;HidePilotTaskContent();}
            LayoutHud();
        }
        public void SetPilotOperatorState(PilotPeerFrame frame)
        {
            EnsurePilotPresentation();if(!pilotObserver)throw new InvalidOperationException("Operator presentation required.");
            pilotPeer=frame;HidePilotTaskContent();LayoutHud();
        }
        public void ApplyPilotSession(PilotSession session,int rating,int tutorialSelection)
        {
            if(session==null)throw new ArgumentNullException("session");
            EnsurePilotPresentation();if(pilotObserver)throw new InvalidOperationException("Participant presentation required.");
            pilotSession=session;pilotRating=Mathf.Clamp(rating,0,5);pilotTutorialSelection=Mathf.Clamp(tutorialSelection,0,1);
            if(pilotLastPhase!=session.Phase){pilotLastPhase=session.Phase;pilotPhaseChangedAt=Time.realtimeSinceStartupAsDouble;pilotRenderedFrame=-1;}
            var trial=session.CurrentTrial;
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
                visualSearchCueElapsed=session.TargetPreviewActive?0:VisualSearchTrial.TargetPreviewSeconds;
                visualSearchRawArrayHeld=false;RefreshVisualSearchArrayVisibility();
            }
            RefreshPilotHints();
            avatarRoot.gameObject.SetActive(pilotAvatarVisible);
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
        static string PilotTaskName(PilotTask task)
        {switch(task){case PilotTask.InkColour:return "Ink colour";case PilotTask.WordMeaning:return "Word meaning";
            case PilotTask.SameDirection:return "Same direction";case PilotTask.OppositeDirection:return "Opposite direction";default:return "Visual search";}}
        static string PilotTaskInstructions(PilotTask task)
        {
            switch(task)
            {
                case PilotTask.InkColour:return "Use the ink colour. Ignore the word.\nClick the matching trackpad colour.";
                case PilotTask.WordMeaning:return "Read the word. Ignore its ink.\nClick the colour named by the word.";
                case PilotTask.SameDirection:return "Click the trackpad in the arrow's direction.\nUp means top; right means right.";
                case PilotTask.OppositeDirection:return "Click the OPPOSITE trackpad direction.\nUp means bottom; right means left.";
                default:return "Find the matching colour AND pattern.\nPoint at the backpack and pull the trigger.";
            }
        }
        void RefreshPilotHints()
        {
            bool active=pilotSession!=null&&(pilotSession.Phase==PilotPhase.Tutorial||pilotSession.Phase==PilotPhase.Exam||pilotSession.Phase==PilotPhase.Formal);
            bool hint=active&&(pilotSession.Phase==PilotPhase.Tutorial||pilotSession.Configuration.ShowHints);
            bool colour=pilotSession!=null&&(pilotSession.Task==PilotTask.InkColour||pilotSession.Task==PilotTask.WordMeaning);
            if(controllerLegend!=null)controllerLegend.gameObject.SetActive(false);
            if(viveControllerLegend!=null)viveControllerLegend.gameObject.SetActive(hint&&colour);
            if(tutorialBoardInstructions==null&&hint&&pilotSession.Task!=PilotTask.VisualSearch)
                tutorialBoardInstructions=Text("PilotBoardInstructions",contentRoot,BoardPosition+new Vector3(0,-.35f,-.065f),.014f,64,new Color(.93f,.97f,1f));
            if(tutorialBoardInstructions!=null)
            {
                tutorialBoardInstructions.gameObject.SetActive(hint&&pilotSession.Task!=PilotTask.VisualSearch);
                if(hint)FitBoardInstruction(tutorialBoardInstructions,PilotTaskInstructions(pilotSession.Task),.014f,1.25f,.24f);
            }
            if(visualSearchControls!=null&&pilotSession!=null&&pilotSession.Task==PilotTask.VisualSearch)
                visualSearchControls.gameObject.SetActive(hint);
        }
        public void ApplyPilotAvatar(Vec3 position,Rotation head,Vec3 eye,bool headValid,bool eyeValid,bool visible)
        {
            EnsurePilotPresentation();
            headValid=headValid&&position.IsFinite&&head.IsUnit;eyeValid=eyeValid&&eye.IsUnit;
            pilotAvatarVisible=visible&&headValid;avatarRoot.gameObject.SetActive(pilotAvatarVisible);
            if(avatarLabel!=null)avatarLabel.gameObject.SetActive(false);
            HeadHeld=!headValid;EyesHeld=!eyeValid;
            if(!pilotAvatarVisible)return;
            Quaternion q=new Quaternion((float)head.X,(float)head.Y,(float)head.Z,(float)head.W);
            avatarHead.rotation=q;
            Vector3 eyeOffset=(leftEye.localPosition+rightEye.localPosition)*.5f;
            avatarHead.position=new Vector3((float)position.X,(float)position.Y,(float)position.Z)-q*eyeOffset;
            if(eyeValid)
            {
                Vector3 local=Quaternion.Inverse(q)*new Vector3((float)eye.X,(float)eye.Y,(float)eye.Z);
                Vector3 up=Mathf.Abs(Vector3.Dot(local.normalized,Vector3.up))>.999f?Vector3.forward:Vector3.up;
                leftEye.localRotation=rightEye.localRotation=Quaternion.LookRotation(local,up);
            }
            // During a brief invalid-eye interval the last local orientation is
            // displayed held, independently of the still-valid head. The caller
            // records EyeValid=false and enforces the sustained-loss policy.
            avatarRevision++;
        }
        public Dictionary<string,string> PilotGazeAoi(Vector3 origin,Vector3 direction,bool valid)
        {
            var result=new Dictionary<string,string> {
                {"aoi_schema","pilot-exclusive-surface-proxy-v1"},{"aoi_category","invalid"},
                {"aoi_reason","invalid_ray"},{"aoi_accuracy","unvalidated"},{"geometry_version",GeometryVersion},
                {"render_frame",eyeAoiLastRenderFrame.ToString(CultureInfo.InvariantCulture)},
                {"render_unity_seconds",eyeAoiLastRenderUnitySeconds.HasValue?eyeAoiLastRenderUnitySeconds.Value.ToString("R",CultureInfo.InvariantCulture):""},
                {"task_revision",presentationRevision.ToString(CultureInfo.InvariantCulture)},
                {"avatar_revision",avatarRevision.ToString(CultureInfo.InvariantCulture)},
                {"avatar_visible",pilotAvatarVisible?"true":"false"},
                {"world_origin",PilotVector(origin)},{"world_direction",PilotVector(direction)} };
            if(!pilotViewActive||pilotObserver||pilotSession==null||pilotSession.Phase!=PilotPhase.Formal)
            {result["aoi_category"]="outside_task";result["aoi_reason"]="outside_formal_task";return result;}
            if(eyeAoiLastRenderFrame!=Time.frameCount||eyeAoiLastRenderTaskRevision!=presentationRevision||
                eyeAoiLastRenderAvatarRevision!=avatarRevision||!PresentationIsAvailable()||presentationCamera==null||
                presentationCamera.targetTexture!=null)
            {result["aoi_reason"]="no_matching_completed_render";return result;}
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
            if(stimulusText!=null)stimulusText.gameObject.SetActive(false);
            SuppressVisualSearchStimulus();
            if(tutorialBoardInstructions!=null)tutorialBoardInstructions.gameObject.SetActive(false);
            if(controllerLegend!=null)controllerLegend.gameObject.SetActive(false);
            if(viveControllerLegend!=null)viveControllerLegend.gameObject.SetActive(false);
        }
        void ClearPilotPanel(Rect area,bool backing)
        {
            foreach(var label in new[]{developmentBanner,phaseText,messageText,provisionalText,avatarLabel,previewInputText,previewStatusText,faultText})
                if(label!=null){label.text="";label.GetComponent<Renderer>().enabled=false;}
            PositionBacking(headerBacking,area,new Rect(),false);PositionBacking(footerBacking,area,new Rect(),false);
            PositionBacking(worldMenuBacking,area,new Rect(0,0,1,1),backing);
            if(tutorialAnswerMark!=null)tutorialAnswerMark.gameObject.SetActive(false);
            if(phaseAnimationRoot!=null)phaseAnimationRoot.gameObject.SetActive(false);
        }
        void LayoutPilotHud()
        {
            if(warningRoot==null||presentationCamera==null)return;
            layoutStamp++;faultCoversStimulus=false;
            questionnaireResponseVisible=questionnaireInstructionVisible=restResponseVisible=false;
            var area=new Rect(-FixedMenuWidth*.5f,-FixedMenuHeight*.5f,FixedMenuWidth,FixedMenuHeight);
            bool notice=!String.IsNullOrEmpty(pilotNoticeTitle)||!String.IsNullOrEmpty(pilotNoticeBody);
            if(pilotObserver)
            {
                HidePilotTaskContent();ClearPilotPanel(area,false);
                // Small status panel below the participant's face. No trial
                // stimulus, response, correctness, RT or replay label is sent.
                string title=notice?pilotNoticeTitle:pilotPeer==null?"Observer":"Participant: "+pilotPeer.Phase;
                string text=notice?pilotNoticeBody:pilotPeer==null?"Waiting for participant connection.":
                    pilotPeer.SharePose?"Observe naturally.\nDo not give hints.":"Monitor session status only.";
                // Below the participant's face, with a readable angular size.
                // Extending below the fixed board area is intentional: this
                // operator-only panel is camera relative and contains no task.
                PositionBacking(footerBacking,area,new Rect(.04f,.76f,.92f,.37f),true);
                FitHud(phaseText,title??"",area,new Rect(.07f,.78f,.86f,.085f),.073f,3);
                FitHud(messageText,text??"",area,new Rect(.07f,.89f,.86f,.21f),.071f,100);
                return;
            }
            bool task=pilotSession!=null&&(pilotSession.Phase==PilotPhase.Tutorial||pilotSession.Phase==PilotPhase.Exam||pilotSession.Phase==PilotPhase.Formal);
            ClearPilotPanel(area,!task||notice);
            if(notice)
            {
                HidePilotTaskContent();
                FitHud(phaseText,pilotNoticeTitle??"Please wait",area,new Rect(.05f,.08f,.90f,.17f),.080f,3);
                FitHud(messageText,pilotNoticeBody??"",area,new Rect(.06f,.32f,.88f,.54f),.075f,100);
                return;
            }
            if(pilotSession==null)return;
            if(task){RefreshPilotHints();return;}
            string heading="",body="",controls="";var phase=pilotSession.Phase;
            switch(phase)
            {
                case PilotPhase.Setup:
                    heading=PilotTaskName(pilotSession.Task);body=PilotTaskInstructions(pilotSession.Task);
                    controls="Pull the trigger to begin the tutorial.";break;
                case PilotPhase.TutorialFeedback:
                    LayoutTutorialPanel(area);
                    FitHud(messageText,"Correct answer: "+(pilotSession.CurrentTrial==null?"":pilotSession.CurrentTrial.ExpectedAnswer),area,new Rect(.07f,.28f,.86f,.20f),.063f,100);
                    FitHud(previewInputText,TutorialMenuText(pilotTutorialSelection),area,new Rect(.07f,.51f,.86f,.22f),.062f,100);
                    FitHud(previewStatusText,"Trackpad: choose\nTrigger: confirm",area,new Rect(.07f,.77f,.86f,.18f),.069f,100);
                    return;
                case PilotPhase.ExamReady:
                    heading="Practice exam";body="10 questions. At least 8 correct to pass.\nYour score appears at the end.";
                    controls="Pull the trigger when you are ready.";break;
                case PilotPhase.ExamResult:
                    heading=pilotSession.ExamPassed?"Practice exam passed":"Keep practising";
                    body="You answered "+pilotSession.ExamCorrect+" of 10 correctly.\n"+(pilotSession.ExamPassed?"You are ready for the experiment.":"Return to the tutorial, then try again.");
                    controls="Pull the trigger to continue.";break;
                case PilotPhase.BlockReady:
                    heading="Ready for the next block";body=PilotTaskInstructions(pilotSession.Task);
                    controls="The researcher will start when everything is ready.";break;
                case PilotPhase.Countdown:
                    heading="Get ready";body="Keep the controller ready.";
                    PilotNumber(area,Math.Ceiling(pilotSession.CountdownRemaining).ToString("0"));break;
                case PilotPhase.Celebration:
                    heading="Block complete!";body="A few short questions are next.";
                    PilotFireworks(6-pilotSession.CelebrationRemaining);break;
                case PilotPhase.Questionnaire:
                    heading="About the last block";body=pilotSession.QuestionText;
                    controls="Trackpad up/down: choose\nTrigger: confirm"+
                        (pilotSession.QuestionIndex==3?"\nMenu: cannot judge":"");questionnaireResponseVisible=true;
                    FitHud(phaseText,heading,area,new Rect(.04f,.035f,.92f,.09f),.075f,3);
                    FitHud(messageText,body,area,new Rect(.055f,.17f,.89f,.32f),.083f,100);
                    FitHud(previewStatusText,"1: strongly disagree\n5: strongly agree\n"+(pilotRating==0?"Cannot judge":"Selected: "+pilotRating),area,new Rect(.055f,.53f,.89f,.22f),.067f,100);
                    FitHud(previewInputText,controls,area,new Rect(.055f,.77f,.89f,.21f),.067f,100);return;
                case PilotPhase.Rest:
                    heading="Take a break";body=pilotSession.RestRemaining>0?"Rest for at least "+Math.Ceiling(pilotSession.RestRemaining).ToString("0")+" more seconds.":"Continue whenever you feel ready.";
                    controls=pilotSession.RestRemaining>0?"You can take longer if you wish.":"Pull the trigger to continue.";
                    restResponseVisible=true;break;
                case PilotPhase.TaskComplete:
                    heading="Task complete";body="The next task starts with a new tutorial.";
                    controls="Pull the trigger when you are ready.";break;
                case PilotPhase.Ended:
                    double finalElapsed=Time.realtimeSinceStartupAsDouble-pilotPhaseChangedAt;
                    bool finalCelebration=pilotSession.EndReason=="Completed"&&finalElapsed<6;
                    heading=finalCelebration?"Experiment complete!":pilotSession.EndReason=="Completed"?"Thank you for participating!":"Session ended";
                    body=finalCelebration?"Please keep the headset on for a moment.":"You may remove the headset.";
                    if(finalCelebration)PilotFireworks(finalElapsed);break;
            }
            FitHud(phaseText,heading,area,new Rect(.05f,.07f,.90f,.19f),.082f,3);
            bool number=phase==PilotPhase.Countdown;
            FitHud(messageText,body,area,new Rect(.06f,number?.58f:.32f,.88f,number?.18f:.40f),.075f,100);
            FitHud(previewInputText,controls,area,new Rect(.06f,.79f,.88f,.18f),.068f,100);
        }
        void HidePilotAnimationParts()
        {
            phaseNumber.gameObject.SetActive(false);instructionDemo.gameObject.SetActive(false);demoCaption.gameObject.SetActive(false);
            progressTrack.gameObject.SetActive(false);progressFill.gameObject.SetActive(false);completionSparks.gameObject.SetActive(false);
            if(viveInstructionDemo!=null)viveInstructionDemo.gameObject.SetActive(false);
            if(viveSelectionText!=null)viveSelectionText.gameObject.SetActive(false);
        }
        void PilotNumber(Rect area,string value)
        {
            EnsurePhaseAnimation();phaseAnimationRoot.gameObject.SetActive(true);HidePilotAnimationParts();
            phaseNumber.gameObject.SetActive(true);FitCentered(phaseNumber,value,area,new Rect(.25f,.28f,.50f,.25f),.22f);
        }
        void PilotFireworks(double elapsed)
        {
            EnsurePhaseAnimation();phaseAnimationRoot.gameObject.SetActive(true);HidePilotAnimationParts();
            LayoutCompletionFireworks(true,elapsed);
        }
    }
}
