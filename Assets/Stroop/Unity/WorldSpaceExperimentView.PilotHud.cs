using System;
using System.Globalization;
using AvatarStroop.Core;
using UnityEngine;

namespace AvatarStroop.Unity
{
    // Headset panels only. The session owns order, timing, scoring and input.
    // This view must not reveal condition, clip, trial or participant IDs.
    public sealed partial class WorldSpaceExperimentView
    {
        static readonly Color PilotNavy=new Color(.052f,.103f,.175f);
        static readonly Color PilotAccent=new Color(.47f,.93f,.86f);
        static readonly Color PilotHint=new Color(.80f,.88f,1f);
        static readonly Color PilotHighlight=new Color(.11f,.29f,.64f);
        static readonly Rect PilotTitle=new Rect(.06f,.048f,.88f,.116f);
        static readonly Rect PilotAction=new Rect(.06f,.775f,.88f,.185f);
        int pilotRecordingChoice=-1;
        Transform pilotDivider,pilotSelection,pilotScale;
        TextMesh[] pilotScaleValues;
        public bool PilotOperatorGazeReady {get;set;}

        static string PilotTaskName(PilotTask task) => AvatarStroop.Runtime.PilotStudySetup.TaskLabel(task);

        static string PilotTaskInstructions(PilotTask task)
        {
            switch(task)
            {
                case PilotTask.InkColour:return "Ignore the word.\nClick the ink colour on the pad.";
                case PilotTask.WordMeaning:return "Ignore the ink colour.\nClick the colour the word names.";
                case PilotTask.SameDirection:return "Click the pad in the same direction.\nFor an up arrow, click the top.";
                case PilotTask.OppositeDirection:return "Click the pad in the opposite direction.\nFor an up arrow, click the bottom.";
                case PilotTask.VisualSearch:return "Match colour and pattern.\nPoint at the backpack and pull the trigger.";
                default:throw new ArgumentOutOfRangeException("task");
            }
        }

        public void ShowPilotRecordingChoice(int step)
        {
            // Keep the software-choice v1 questions and both responses intact.
            if(step==0)SetPilotNotice("Task recording","Save your anonymous task responses locally?",step);
            else if(step==1)SetPilotNotice("Eye tracking and Live sharing",
                "Record gaze during formal blocks and share head/gaze with the observer during Live?",step);
            else throw new ArgumentOutOfRangeException("step");
        }

        Transform PilotBar(string name,Color colour)
        {
            var bar=FlowShape(name,PrimitiveType.Quad,warningRoot,Vector3.zero,Vector3.one,colour);
            bar.gameObject.layer=warningRoot.gameObject.layer;
            return bar;
        }

        void PilotRule(Rect area,float y)
        {
            if(pilotDivider==null)pilotDivider=PilotBar("PilotDivider",new Color(.28f,.48f,.63f));
            PositionBacking(pilotDivider,area,new Rect(.06f,y,.88f,.005f),true);
        }

        void HighlightPilotChoice(Rect area,Rect bounds)
        {
            if(pilotSelection==null)pilotSelection=PilotBar("PilotSelectedOption",PilotHighlight);
            PositionBacking(pilotSelection,area,bounds,true);
        }

        static void ClearPilotLabel(TextMesh label)
        {
            if(label==null)return;
            if(label.text.Length>0)label.text="";
            label.GetComponent<Renderer>().enabled=false;
        }

        void ClearPilotPanel(Rect area,bool backing)
        {
            ClearPilotLabel(developmentBanner);ClearPilotLabel(phaseText);ClearPilotLabel(messageText);
            ClearPilotLabel(provisionalText);ClearPilotLabel(avatarLabel);ClearPilotLabel(previewInputText);
            ClearPilotLabel(previewStatusText);ClearPilotLabel(faultText);
            PositionBacking(headerBacking,area,new Rect(),false);
            PositionBacking(footerBacking,area,new Rect(),false);
            PositionBacking(worldMenuBacking,area,new Rect(0,0,1,1),backing);
            if(pilotDivider!=null)pilotDivider.gameObject.SetActive(false);
            if(pilotSelection!=null)pilotSelection.gameObject.SetActive(false);
            if(pilotScale!=null)pilotScale.gameObject.SetActive(false);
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
            bool trial=!pilotObserver&&!notice&&pilotSession!=null&&IsPilotTrial(pilotSession.Phase);
            ClearPilotPanel(area,!pilotObserver&&!trial);
            if(trial){RefreshPilotHints();return;}
            HidePilotTaskContent();
            if(pilotObserver){LayoutPilotObserver(area,notice);return;}
            if(notice){LayoutPilotNotice(area);return;}
            if(pilotSession==null)return;

            switch(pilotSession.Phase)
            {
                case PilotPhase.Setup:
                    LayoutPilotPage(area,PilotTaskName(pilotSession.Task),PilotTaskInstructions(pilotSession.Task),
                        "Wait for the researcher.");
                    break;
                case PilotPhase.TutorialFeedback:LayoutPilotFeedback(area);break;
                case PilotPhase.ExamReady:
                    LayoutPilotPage(area,"Practice exam","10 questions\nGet 8 or more right to pass.\nSee your score at the end.",
                        "Pull the trigger to start.");
                    break;
                case PilotPhase.ExamResult:
                    bool passed=pilotSession.ExamPassed;
                    LayoutPilotPage(area,passed?"Practice exam passed":"Keep practising",
                        pilotSession.ExamCorrect+" of 10 correct\n"+(passed?"Next up is the main task.":"You need 8 to pass.\nTry again after the tutorial."),
                        passed?"Pull the trigger to continue.":"Pull the trigger to return\nto the tutorial.");
                    break;
                case PilotPhase.BlockReady:
                    LayoutPilotPage(area,PilotTaskName(pilotSession.Task),PilotTaskInstructions(pilotSession.Task),
                        "Release all buttons.\nLook ahead. The countdown\nstarts when both are ready.");
                    break;
                case PilotPhase.Countdown:
                    PilotNumber(area,Math.Max(1,Math.Ceiling(pilotSession.CountdownRemaining)).ToString("0",CultureInfo.InvariantCulture));
                    PilotLine(phaseText,pilotSession.EyeRecordingRequested?"Block starts in":"Practice exam starts in",area,PilotTitle,.090f,PilotAccent,true);
                    PilotLine(messageText,PilotTaskName(pilotSession.Task),area,new Rect(.06f,.65f,.88f,.14f),.09f,Color.white,true);
                    break;
                case PilotPhase.Celebration:
                    LayoutPilotCelebration(area,"Block complete!","A few short questions are next.",6-pilotSession.CelebrationRemaining);
                    break;
                case PilotPhase.Questionnaire:LayoutPilotRating(area);break;
                case PilotPhase.Rest:
                    double remaining=Math.Ceiling(pilotSession.RestRemaining);
                    LayoutPilotPage(area,"Take a break",remaining>0?
                        "Rest for "+remaining.ToString("0",CultureInfo.InvariantCulture)+(remaining==1?" more second.":" more seconds."):"You can continue now.",
                        remaining>0?"Take longer if you like.":"Pull the trigger when ready.");
                    restResponseVisible=remaining<=0;
                    break;
                case PilotPhase.TaskComplete:
                    var next=pilotSession.Configuration.Tasks[pilotSession.TaskIndex+1];
                    LayoutPilotPage(area,"Task complete","Your next tutorial\n"+PilotTaskName(next),"Pull the trigger when ready.");
                    break;
                case PilotPhase.Ended:
                    double elapsed=Time.realtimeSinceStartupAsDouble-pilotPhaseChangedAt;
                    bool completed=pilotSession.EndReason=="Completed";
                    if(completed&&elapsed<6)LayoutPilotCelebration(area,"Experiment complete!","Please keep the headset on for a moment.",elapsed);
                    else LayoutPilotPage(area,completed?"Thank you for participating!":"Session ended","You may remove the headset.","");
                    break;
            }
        }

        void PilotLine(TextMesh label,string text,Rect area,Rect bounds,float height,Color colour,bool centre=false)
        {
            if(label==null||String.IsNullOrEmpty(text))return;
            if(label.color!=colour)label.color=colour;
            // Fit without ellipsis or the legacy "see owner/log" fallback.
            if(centre)FitCentered(label,text,area,bounds,height);
            else FitHud(label,text,area,bounds,height,100);
        }

        void LayoutPilotPage(Rect area,string title,string body,string action)
        {
            PilotLine(phaseText,title,area,PilotTitle,.094f,PilotAccent);
            PilotRule(area,.197f);
            PilotLine(messageText,body,area,new Rect(.06f,.285f,.88f,.425f),.084f,Color.white);
            PilotLine(previewInputText,action,area,PilotAction,.074f,PilotHint);
        }

        void LayoutPilotNotice(Rect area)
        {
            if(pilotRecordingChoice<0)
            {
                LayoutPilotPage(area,pilotNoticeTitle??"Please wait",pilotNoticeBody,"");
                return;
            }
            PilotLine(previewStatusText,"Choice "+(pilotRecordingChoice+1)+" of 2",area,new Rect(.06f,.045f,.88f,.08f),.066f,PilotAccent);
            PilotLine(phaseText,pilotNoticeTitle,area,new Rect(.06f,.15f,.88f,.17f),.079f,Color.white);
            PilotLine(messageText,pilotNoticeBody,area,new Rect(.06f,.35f,.88f,.34f),.075f,Color.white);
            PilotRule(area,.724f);
            PilotLine(previewInputText,"Trigger: agree\nMenu: decline",area,PilotAction,.075f,PilotHint);
        }

        void LayoutPilotFeedback(Rect area)
        {
            LayoutTutorialAnswerMark(area);
            var trial=pilotSession.CurrentTrial;
            string outcome=trial.Correct==true?"Correct!":trial.Correct==false?"Incorrect":"Review answer";
            PilotLine(phaseText,outcome,area,new Rect(.25f,.066f,.69f,.13f),.103f,Color.white);
            PilotLine(messageText,"Correct answer: "+trial.ExpectedAnswer,area,new Rect(.06f,.225f,.88f,.175f),.078f,PilotHint);
            // The cursor, highlight and words convey selection without relying on colour.
            bool exam=pilotTutorialSelection==1;
            HighlightPilotChoice(area,new Rect(.055f,exam?.584f:.438f,.89f,.13f));
            PilotLine(previewInputText,(exam?"":"> ")+"Continue tutorial",area,new Rect(.09f,.46f,.82f,.095f),.078f,Color.white);
            PilotLine(provisionalText,(exam?"> ":"")+"Start practice exam",area,new Rect(.09f,.606f,.82f,.095f),.078f,Color.white);
            PilotLine(previewStatusText,"Click pad up/down to choose.\nPull trigger to confirm.",area,PilotAction,.071f,PilotHint);
        }

        void EnsurePilotScale()
        {
            if(pilotScale!=null)return;
            pilotScale=Child("PilotRatingScale",warningRoot,Vector3.zero);
            pilotScale.gameObject.layer=warningRoot.gameObject.layer;
            pilotScaleValues=new TextMesh[5];
            for(int i=0;i<pilotScaleValues.Length;i++)
            {
                var digit=Text("PilotRating"+(i+1),pilotScale,Vector3.zero,.02f,64,Color.white);
                digit.gameObject.layer=warningRoot.gameObject.layer;
                SetOverlay(digit);
                pilotScaleValues[i]=digit;
            }
        }

        void LayoutPilotRating(Rect area)
        {
            questionnaireResponseVisible=true;
            // Number the prompts that are actually shown. Never describe a
            // skipped item or the reason for its omission on the headset.
            int index=pilotSession.QuestionIndex;
            int ordinal=pilotSession.VisibleQuestionNumber;
            PilotLine(phaseText,"About the last block",area,new Rect(.055f,.025f,.64f,.083f),.075f,PilotAccent);
            PilotLine(provisionalText,"Item "+ordinal,area,new Rect(.77f,.025f,.175f,.083f),.065f,PilotHint);
            PilotLine(messageText,pilotSession.QuestionText,area,new Rect(.055f,.132f,.89f,.31f),.075f,Color.white);

            EnsurePilotScale();
            pilotScale.gameObject.SetActive(true);
            for(int i=0;i<pilotScaleValues.Length;i++)
            {
                bool selected=i+1==pilotRating;
                var box=new Rect(.066f+.18f*i,.464f,.148f,.123f);
                if(selected)HighlightPilotChoice(area,box);
                string number=(i+1).ToString(CultureInfo.InvariantCulture);
                PilotLine(pilotScaleValues[i],selected?"["+number+"]":number,area,box,.087f,selected?Color.white:PilotHint,true);
            }
            PilotLine(previewStatusText,"1 = strongly disagree\n5 = strongly agree",area,new Rect(.055f,.60f,.89f,.14f),.065f,PilotHint);
            PilotRule(area,.748f);
            // ViveQuestionnaireTrackpadGate returns -1 for up. The pilot
            // subtracts this delta, so an up click increases the score.
            string controls="Pad up +1 / down -1\nTrigger: confirm";
            if(index==3)controls+="\nMenu: cannot judge";
            PilotLine(previewInputText,controls,area,new Rect(.055f,.775f,.89f,.21f),.068f,Color.white);
        }

        // A protocol phase is the only remote text the observer needs. Do
        // not surface arbitrary network text or condition/task identifiers.
        internal static string PilotObserverActivity(string phase)
        {
            switch(phase)
            {
                case nameof(PilotPhase.Setup):return "Participant setup";
                case nameof(PilotPhase.Tutorial):
                case nameof(PilotPhase.TutorialFeedback):return "Tutorial";
                case nameof(PilotPhase.ExamReady):
                case nameof(PilotPhase.Exam):
                case nameof(PilotPhase.ExamResult):return "Practice exam";
                case nameof(PilotPhase.BlockReady):return "Preparing next block";
                case nameof(PilotPhase.Countdown):return "Countdown";
                case nameof(PilotPhase.Formal):return "Block in progress";
                case nameof(PilotPhase.Celebration):return "Block complete";
                case nameof(PilotPhase.Questionnaire):return "Questionnaire";
                case nameof(PilotPhase.Rest):return "Rest break";
                case nameof(PilotPhase.TaskComplete):return "Between tasks";
                case nameof(PilotPhase.Ended):return "Session ended";
                default:return "Waiting for status";
            }
        }

        void LayoutPilotObserver(Rect area,bool notice)
        {
            string title=pilotPeer==null?"Observer":PilotObserverActivity(pilotPeer.Phase);
            string detail=pilotPeer==null?"Waiting for a current\nparticipant signal.":
                pilotPeer.SharePose?"Observe naturally.\nDo not give hints.":"Status only.\nNo participant view.";
            if(pilotPeer?.Phase==nameof(PilotPhase.BlockReady))
            {
                if(pilotPeer.SharePose&&!PilotOperatorGazeReady)title="Check your eye tracking";
                else if(pilotPeer.SharePose&&!pilotPeer.EyeValid)title="Check participant gaze";
                detail="Look ahead.\nStarts when both are ready.";
            }
            else if(pilotPeer?.Phase==nameof(PilotPhase.Countdown)&&pilotPeer.CountdownSeconds>=1&&pilotPeer.CountdownSeconds<=5)
            {
                // Mirror the participant's current number. A second observer
                // timer could continue after the participant cancels the start.
                title="Block starts in "+pilotPeer.CountdownSeconds+" s";
                if(pilotPeer.SharePose)detail="Keep looking ahead.\nDo not give hints.";
            }
            // Camera-relative and below the face. This leaves both eyes and
            // the participant's mouth area clear in the neutral head pose.
            PositionBacking(footerBacking,area,new Rect(.04f,.81f,.92f,.37f),true);
            PilotLine(phaseText,notice?pilotNoticeTitle:title,area,new Rect(.08f,.835f,.84f,.09f),.078f,PilotAccent);
            PilotLine(messageText,notice?pilotNoticeBody:detail,area,new Rect(.08f,.95f,.84f,.21f),.073f,Color.white);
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

        void LayoutPilotCelebration(Rect area,string title,string body,double elapsed)
        {
            EnsurePhaseAnimation();phaseAnimationRoot.gameObject.SetActive(true);HidePilotAnimationParts();
            LayoutCompletionFireworks(true,elapsed);
            // Bursts occupy the middle band. Keep both lines clear of it.
            PilotLine(phaseText,title,area,PilotTitle,.092f,PilotAccent,true);
            PilotLine(messageText,body,area,new Rect(.06f,.61f,.88f,.29f),.077f,Color.white,true);
        }
    }
}
