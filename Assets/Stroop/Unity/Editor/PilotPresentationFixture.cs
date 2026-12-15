#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
#if STROOP_XR_PREVIEW
using UnityEngine.XR.Management;
#endif

namespace AvatarStroop.Unity.Editor
{
    // Synthetic camera/mesh checks only. Does not open XR, eye acquisition,
    // network rooms or participant files, and does not claim headset acceptance.
    public static class PilotPresentationFixture
    {
        sealed class Clock:IClock
        {public double Now{get;set;}public string ClockId{get{return "synthetic-pilot-presentation";}}}
        static int checks;
        static string output;
        static void Require(bool value,string reason)
        {checks++;if(!value)throw new InvalidOperationException("Pilot presentation: "+reason);}
        static WorldSpaceExperimentView View()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var camera=new GameObject("SyntheticPilotCamera").AddComponent<Camera>();
            camera.nearClipPlane=.05f;camera.farClipPlane=20;camera.aspect=1100f/720;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.035f,.045f,.06f);
            camera.stereoTargetEye=StereoTargetEyeMask.None;
            var view=new GameObject("SyntheticPilotClassroom").AddComponent<WorldSpaceExperimentView>();
            view.Initialize(camera,Actor.Participant);
            // Enter through the same mannequin preview used by the player.
            view.SetViveUnconfiguredPreview("Waiting for the headset.");
            Require(view.AvatarRoot.gameObject.activeSelf,"preflight mannequin was not present");
            view.ConfigurePilotObserver(false);
            Require(!view.AvatarRoot.gameObject.activeSelf,"unposed mannequin leaked into pilot setup");
            camera.transform.SetPositionAndRotation(WorldSpaceExperimentView.PilotParticipantEyePosition,Quaternion.identity);
            view.SetPresentationAvailable(true);return view;
        }
        static Transform Named(WorldSpaceExperimentView view,string name)
        {return view.GetComponentsInChildren<Transform>(true).FirstOrDefault(x=>x.name==name);}
        static string VisibleText(WorldSpaceExperimentView view)
        {
            // Include the camera in this check so a stale floating overlay
            // cannot evade prompt and sharing checks.
            var labels=view.GetComponentsInChildren<TextMesh>(true).Union(view.PilotCamera.GetComponentsInChildren<TextMesh>(true));
            return String.Join("\n",labels.Where(x=>x.gameObject.activeInHierarchy&&x.GetComponent<Renderer>().enabled).Select(x=>x.text));
        }
        static void Readable(WorldSpaceExperimentView view,string field,double minimumPixels)
        {
            var label=(TextMesh)typeof(WorldSpaceExperimentView).GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(view);
            Readable(view,label,minimumPixels);
        }
        static void Readable(WorldSpaceExperimentView view,TextMesh label,double minimumPixels)
        {
            string field=label.name;
            var renderer=label.GetComponent<Renderer>();
            Require(label.gameObject.activeInHierarchy&&renderer.enabled&&label.text.Length>0,field+" is not visible");
            var bounds=renderer.localBounds;float min=Single.PositiveInfinity,max=Single.NegativeInfinity;
            for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)
            {
                var world=label.transform.TransformPoint(bounds.center+Vector3.Scale(bounds.extents,new Vector3(x,y,0)));
                var viewport=view.PilotCamera.WorldToViewportPoint(world);
                Require(viewport.z>0&&viewport.x>=0&&viewport.x<=1&&viewport.y>=0&&viewport.y<=1,field+" extends outside the camera");
                min=Math.Min(min,viewport.y);max=Math.Max(max,viewport.y);
            }
            double pixels=(max-min)*720/(1+label.text.Count(x=>x=='\n'));
            Require(pixels>=minimumPixels,field+" glyph-line height is only "+pixels.ToString("F1")+"px");
        }
        static void Render(WorldSpaceExperimentView view,string name)
        {
            var camera=view.PilotCamera;var previous=RenderTexture.active;
            var target=new RenderTexture(1100,720,24,RenderTextureFormat.ARGB32);
            var image=new Texture2D(1100,720,TextureFormat.RGB24,false);
            try
            {
                camera.targetTexture=target;camera.Render();RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,1100,720),0,0);image.Apply();
                File.WriteAllBytes(Path.Combine(output,name+".png"),image.EncodeToPNG());
                Require(view.PilotRenderedTrialId==null,"offscreen render must not admit a participant response");
                var shown=VisibleText(view);
                foreach(string forbidden in new[]{"Yoked","NoAvatar","SustainedGaze","Live WoZ","P999","see owner/log"})
                    Require(!shown.Contains(forbidden),name+" leaked "+forbidden);
            }
            finally
            {camera.targetTexture=null;RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(target);}
        }
        static PilotSession Session(Clock clock,PilotTask task,bool hints=true)
        {return new PilotSession(new PilotConfiguration("P999",0,new[]{task},blockSeconds:2,showHints:hints,sourceLibraryOnly:true),clock);}
        static void Answer(PilotSession session,Clock clock,bool correct=true)
        {
            if(session.TargetPreviewActive){clock.Now+=2;session.Tick();}
            session.MarkPresented(session.CurrentTrial.Id);clock.Now+=.2;
            if(session.CurrentTrial.IsVisualSearch)
            {
                var layout=session.CurrentTrial.Stimulus.VisualSearch;
                session.SubmitSearch(correct?layout.TargetId:layout.Items.First(x=>x.Id!=layout.TargetId).Id);
            }
            else session.SubmitPad(correct?session.CurrentTrial.ExpectedPad.Value:(Colour)(((int)session.CurrentTrial.ExpectedPad.Value+1)%4));
        }
        static void CheckPartner(WorldSpaceExperimentView view,Vector3 target)
        {
            var left=Named(view,"LeftEye");var right=Named(view,"RightEye");
            var from=view.PilotCamera.transform.position;
            Require(Vector3.Distance((left.position+right.position)*.5f,target)<.0001f,
                "scaling displaced the eyes from the shared head pose");
            Require(Mathf.Abs(Vector3.Distance(left.position,right.position)-.0656f)<.0001f,"incorrect eye separation");
            Require(Mathf.Abs(Vector3.Angle(left.position-from,right.position-from)-2.203f)<.02f,
                "face-on eye separation changed in one headset");
            Require(Mathf.Abs(Named(view,"Shoes").GetComponent<Renderer>().bounds.min.y-.008f)<.003f &&
                Mathf.Abs(Named(view,"Foot contact").position.y-.009f)<.001f,"feet detached from floor");
            foreach(var eye in new[]{left,right})
            {
                var proxy=eye.Find("Eye proxy");
                Require(Vector3.Distance(proxy.position,eye.position)<.0001f &&
                    Mathf.Abs(proxy.lossyScale.x-.0342f)<.0001f,"eye AOI lost the enlarged eye");
                Require(Vector3.Dot(eye.forward,(from-target).normalized)>.9999f,"direct gaze axis changed");
            }
        }

        static void CheckWall(WorldSpaceExperimentView view)
        {
            var frame=Named(view,"Observer wall display");
            Require(frame!=null && frame.gameObject.activeInHierarchy,"rear wall display missing");
            var screen=frame.parent;
            Require(screen.parent==Named(view,"SeminarRoom") && !screen.IsChildOf(view.PilotCamera.transform) &&
                Mathf.Abs(screen.position.z+3.255f)<.001f && Vector3.Dot(screen.forward,Vector3.back)>.9999f,
                "status is detached from the rear wall");
            foreach(var r in screen.GetComponentsInChildren<MeshRenderer>())
            {
                if(!r.enabled || r.transform==frame)continue;
                Require(r.sharedMaterial.HasProperty("_DepthTest") &&
                    r.sharedMaterial.GetInt("_DepthTest")== (int)UnityEngine.Rendering.CompareFunction.LessEqual,
                    r.name+" can show through the participant");
                // All corners of each active element must fit in the physical display.
                var bounds=r.localBounds;
                for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)
                {
                    var corner=bounds.center+Vector3.Scale(bounds.extents,new Vector3(x,y,0));
                    var point=frame.InverseTransformPoint(r.transform.TransformPoint(corner));
                    Require(Mathf.Abs(point.x)<.501f && Mathf.Abs(point.y)<.501f && point.z<-.5f,
                        r.name+" extends off the rear display");
                }
            }
        }

        static void CheckObserverMotion(WorldSpaceExperimentView view)
        {
            var camera=view.PilotCamera.transform;
            var position=camera.position;var facing=camera.rotation;
            var target=WorldSpaceExperimentView.PilotParticipantEyePosition;
            var direct=(position-target).normalized;
            var q=Quaternion.LookRotation(direct,Vector3.up);
            var pose=new Vec3(target.x,target.y,target.z);
            var head=new Rotation(q.x,q.y,q.z,q.w);
            view.ApplyPilotAvatar(pose,head,new Vec3(direct.x,direct.y,direct.z),true,true,true);
            CheckPartner(view,target);
            Render(view,"observer-eye-contact");
            // Change just the eyes. The gaze sent by the other client must
            // not turn the head, move the screen or change the camera.
            var glance=Quaternion.Euler(0,-20,0)*direct;
            view.ApplyPilotAvatar(pose,head,new Vec3(glance.x,glance.y,glance.z),true,true,true);
            Require(Vector3.Dot(view.AvatarHead.forward,direct)>.9999f &&
                Vector3.Dot(Named(view,"LeftEye").forward,glance)>.9999f &&
                Vector3.Dot(Named(view,"RightEye").forward,glance)>.9999f,"a glance changed head orientation");
            Render(view,"observer-glance");

            var screen=Named(view,"Observer wall display").parent;
            var fixedCentre=screen.position;var fixedRotation=screen.rotation;
            var before=view.PilotCamera.WorldToViewportPoint(fixedCentre);
            Require(before.x>.1f && before.x<.36f && before.y>.5f,"status is not on the left rear panels");
            camera.position+=new Vector3(.14f,.08f,-.12f);
            camera.rotation=Quaternion.LookRotation(fixedCentre-camera.position,Vector3.up);
            view.SetPilotOperatorState(new PilotPeerFrame{Phase="Formal",Task="InkColour",SharePose=true,
                BlockSecondsRemaining=93,HeadValid=true,ParticipantReadiness=PilotReadiness.Ready},PilotReadiness.Ready);
            Render(view,"observer-wall");
            CheckWall(view);
            var after=view.PilotCamera.WorldToViewportPoint(screen.position);
            Require((screen.position-fixedCentre).sqrMagnitude<.000001f&&Quaternion.Angle(screen.rotation,fixedRotation)<.01f &&
                after.x-before.x>.14f&&VisibleText(view).Contains("1:33 left"),"status followed a moving headset or stopped updating");
            camera.SetPositionAndRotation(position,facing);
        }

        static void StudioChecks(WorldSpaceExperimentView view)
        {
            var camera=view.PilotCamera;
            var anchor=view.PilotObserverEyePosition;
            var originalPosition=camera.transform.position;
            var originalRotation=camera.transform.rotation;
            float fov=camera.fieldOfView;
            var shell=Named(view,"Room interior").GetComponent<MeshRenderer>();
            Require(shell.gameObject.activeInHierarchy&&shell.sharedMaterial.shader.isSupported,"studio surface unavailable");
            var skin=Named(view,"Head and neck").GetComponent<MeshRenderer>();
            Require(skin.enabled&&skin.transform.parent==view.AvatarHead&&skin.GetComponent<MeshFilter>().sharedMesh.vertexCount>2000,"tracked face unavailable");
            Require(!Named(view,"HeadShape").GetComponent<Renderer>().enabled,"placeholder face still visible");
            var left=Named(view,"LeftEye");var right=Named(view,"RightEye");
            CheckPartner(view,anchor);
            foreach(var part in view.AvatarRoot.GetComponentsInChildren<Renderer>(true))
                if(part.enabled)Require(part.sharedMaterial!=null&&part.sharedMaterial.shader.isSupported,"avatar shader unavailable");
            var board=WorldSpaceExperimentView.TaskDisplayPosition;
            var baseline=board+Vector3.right*1.25f-originalPosition;
            Require(Vector3.Distance(anchor-originalPosition,baseline*.75f)<.0001f &&
                Mathf.Abs(originalPosition.y-anchor.y)<.0001f,"operator station changed height, bearing or distance");
            // Check the actual projection at eye level, including the width
            // of the avatar. A lateral offset alone cannot prove clearance.
            var shoulder=anchor+view.PilotObserverFacing*Vector3.right*.30f;
            var frameEdge=board+Vector3.right*.71f;
            Require(camera.WorldToViewportPoint(shoulder).x>camera.WorldToViewportPoint(frameEdge).x,
                "partner overlaps the participant task board");
            Require(Named(view,"Observer wall display")==null,"operator status leaked into participant view");
            Render(view,"studio-participant");
            camera.transform.rotation=Quaternion.LookRotation(anchor-originalPosition,Vector3.up);
            Render(view,"participant-eye-contact");
            camera.fieldOfView=78;
            camera.transform.rotation=Quaternion.Euler(16,18,0);
            Render(view,"studio-full-length");
            camera.fieldOfView=76;
            camera.transform.rotation=Quaternion.Euler(8,-46,0);
            Render(view,"studio-daylight");
            camera.transform.rotation=Quaternion.Euler(0,-90,0);
            Render(view,"studio-snow");
            camera.transform.rotation=Quaternion.Euler(8,92,0);
            Render(view,"studio-seating");
            camera.fieldOfView=25;
            camera.transform.SetPositionAndRotation(anchor+view.PilotObserverFacing*Vector3.forward*.76f,
                Quaternion.LookRotation(view.PilotObserverFacing*Vector3.back,Vector3.up));
            Render(view,"studio-gaze");
            var toward=(WorldSpaceExperimentView.TaskDisplayPosition-anchor).normalized;
            var turned=Quaternion.LookRotation(toward,Vector3.up);
            view.ApplyPilotAvatar(new Vec3(anchor.x,anchor.y,anchor.z),new Rotation(turned.x,turned.y,turned.z,turned.w),
                new Vec3(toward.x,toward.y,toward.z),true,true,true);
            Require(Vector3.Dot(view.PilotAvatarHeadForward,toward)>.9999f&&
                Vector3.Dot(view.PilotAvatarGazeDirection,toward)>.9999f,"pose no longer targets the inspected board");
            Require(Vector3.Distance((left.position+right.position)*.5f,anchor)<.0001f,"turn displaced tracked eyes");
            Require(Vector3.Dot(skin.transform.forward,toward)>.9999f&&
                (skin.transform.position-anchor).sqrMagnitude<.000001f,"rendered face detached from gaze pivots");
            Require(Quaternion.Angle(Named(view,"MetaPerson").rotation,turned)<38f,"shoulders did not follow a large head turn");
            camera.fieldOfView=32;
            camera.transform.SetPositionAndRotation(anchor+view.PilotObserverFacing*Vector3.forward*1.37f-Vector3.up*.15f,
                Quaternion.LookRotation(view.PilotObserverFacing*Vector3.back,Vector3.up));
            Render(view,"studio-board-gaze");
            camera.transform.SetPositionAndRotation(originalPosition,originalRotation);
            camera.fieldOfView=fov;
            Render(view,"studio-participant-board-gaze");
            var q=view.PilotObserverFacing;
            var gaze=(WorldSpaceExperimentView.PilotParticipantEyePosition-anchor).normalized;
            view.ApplyPilotAvatar(new Vec3(anchor.x,anchor.y,anchor.z),new Rotation(q.x,q.y,q.z,q.w),
                new Vec3(gaze.x,gaze.y,gaze.z),true,true,true);
        }

        static void CheckLiveBoard(WorldSpaceExperimentView view)
        {
            var camera=view.PilotCamera;
            var facing=camera.transform.rotation;
            var point=WorldSpaceExperimentView.TaskDisplayPosition;
            var root=Named(view,"Live observer board");
            Require(root!=null && (root.position-point).magnitude<.001f,"operator copy no longer coincides with the participant task");
            var toward=(point-camera.transform.position).normalized;
            Require(Vector3.Dot(toward,root.forward)>.99f,"operator sees the back of the task board");
            camera.transform.rotation=Quaternion.LookRotation(toward,Vector3.up);
            CheckWall(view);
            Require(!GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera),
                Named(view,"Observer wall display").GetComponent<Renderer>().bounds),"status follows the turn to the board");
            var seen=new System.Collections.Generic.HashSet<int>();
            foreach(PilotTask task in Enum.GetValues(typeof(PilotTask)))
            {
                var clock=new Clock();
                var s=new PilotSession(new PilotConfiguration("P999",0,new[]{task},sourceLibraryOnly:true),clock);
                s.BeginTutorial();s.RequestExam();s.BeginExam();clock.Now+=5;s.Tick();
                for(int j=0;j<10;j++)Answer(s,clock);
                s.Continue();s.SetLiveEyeAvailability(true);s.BeginBlock();clock.Now+=5;s.Tick();
                var frame=new PilotPeerFrame { Phase="Formal",Task=task.ToString(),Condition="Live",
                    SharePose=true,HeadValid=true,EyeValid=true,BlockSecondsRemaining=s.BlockSecondsRemaining,ParticipantReadiness=PilotReadiness.Ready };
                for(int j=0;j<24;j++)
                {
                    if(s.TargetPreviewActive)
                    {
                        frame.Prompt=PilotPrompt.Capture(s,true,false);
                        view.SetPilotOperatorState(frame,PilotReadiness.Ready);
                        Require(root.gameObject.activeInHierarchy && Named(view,"Observer example").gameObject.activeInHierarchy,
                            "target cue missing");
                        for(int k=0;k<24;k++)Require(!Named(view,"Observer slot "+k).gameObject.activeInHierarchy,
                            "array leaked during target preview");
                        if(j==0)Render(view,"operator-target");
                        clock.Now+=1.6;s.Tick();
                    }
                    s.MarkPresented(s.CurrentTrial.Id);
                    frame.Prompt=PilotPrompt.Capture(s,false,true);
                    view.SetPilotOperatorState(frame,PilotReadiness.Ready);
                    Require(root.gameObject.activeInHierarchy&&!view.PilotTrialVisible&&view.PilotRenderedTrialId==null,
                        "operator prompt entered participant timing or was hidden");
                    if(s.CurrentTrial.IsVisualSearch)
                    {
                        var layout=s.CurrentTrial.Stimulus.VisualSearch;
                        for(int k=0;k<24;k++)
                        {
                            var slot=Named(view,"Observer slot "+k);
                            var item=layout.Items.FirstOrDefault(v=>v.Slot==k);
                            Require(slot.gameObject.activeInHierarchy==(item!=null),"wrong operator slot");
                            if(item==null)continue;
                            var actual=slot.Find("BodyColour").GetComponent<Renderer>().sharedMaterial.color;
                            Require(actual==SearchPalette(item.Colour)&&slot.Find("Pattern"+item.Pattern).gameObject.activeInHierarchy,
                                "wrong backpack attributes");
                            Require(!slot.Find("HoverOutline").gameObject.activeSelf,"observer sees controller hover");
                        }
                        if(seen.Add(layout.SetSize))Render(view,"operator-search-"+layout.SetSize);
                        if(seen.Count==2)break;
                        Answer(s,clock);
                    }
                    else
                    {
                        var displayed=Named(view,"Observer stimulus").GetComponent<TextMesh>();
                        string expected=s.CurrentTrial.Direction.HasValue?
                            new[]{"↑","→","↓","←"}[(int)s.CurrentTrial.Direction.Value]:
                            s.CurrentTrial.Stimulus.Word.ToString().ToUpperInvariant();
                        Require(displayed.gameObject.activeInHierarchy&&displayed.text==expected,
                            "operator stimulus changed the participant's task");
                        if(!s.CurrentTrial.Direction.HasValue)
                            Require(displayed.color==StimulusPalette(s.CurrentTrial.Stimulus.Ink),"ink mismatch");
                        Render(view,"operator-"+task);
                        break;
                    }
                }
                view.SetPilotOperatorState(null,PilotReadiness.Ready,true);
                Require(!root.gameObject.activeInHierarchy,"stale task survived a delayed update");
                view.SetPilotOperatorState(frame,PilotReadiness.Ready);
                view.SetPilotNotice("Please wait","Test notice");
                Require(!root.gameObject.activeInHierarchy,"status notice did not cover the prompt");
                view.SetPilotNotice(null,null);
                frame.Phase="Questionnaire";view.SetPilotOperatorState(frame,PilotReadiness.Ready);
                Require(!root.gameObject.activeInHierarchy,"questionnaire retained the last stimulus");
            }
            Require(seen.Count==2,"fixture needs both visual search difficulties");
            camera.transform.rotation=facing;
        }

        static Color SearchPalette(Colour colour)
        {
            return (Color)typeof(WorldSpaceExperimentView).GetMethod("SearchColour",BindingFlags.Static|BindingFlags.NonPublic)
                .Invoke(null,new object[]{colour});
        }

        static Color StimulusPalette(Colour colour)
        {
            return (Color)typeof(WorldSpaceExperimentView).GetMethod("Ink",BindingFlags.Static|BindingFlags.NonPublic)
                .Invoke(null,new object[]{colour});
        }

        static void PilotNavigation()
        {
            var view=View();
            for(int i=0;i<2;i++)
            {
                view.ShowPilotRecordingChoice(i);
                view.ApplyPilotAvatar(new Vec3(.75,1.55,1.9),Rotation.Identity,new Vec3(0,0,1),true,true,true);
                Require(!view.AvatarRoot.gameObject.activeInHierarchy&&!view.PilotAvatarGazeValid,
                    "recording choice exposed a head, body or shadow");
                Render(view,"recording-choice-"+(i+1));
                string choice=VisibleText(view).Replace("\n"," ");
                Require(choice.Contains("Choice "+(i+1)+" of 2")&&choice.Contains("Trigger: agree")&&
                    choice.Contains("Menu: decline"),"ambiguous recording response");
                Require(choice.Contains(i==0?"Save your anonymous task responses locally?":
                    "Record formal gaze and share head, gaze and the current task with the observer during Live?"),"recording scope changed");
                Readable(view,"phaseText",19);Readable(view,"messageText",19);Readable(view,"previewInputText",17);
            }
            view.SetPilotNotice(null,null);
            var clock=new Clock();
            var config=Enumerable.Range(0,12).Select(slot=>new PilotConfiguration("P999",slot,
                new[]{PilotTask.OppositeDirection},blockSeconds:2)).First(c=>c.Conditions(PilotTask.OppositeDirection)[0]==PilotCondition.NoAvatar);
            var session=new PilotSession(config,clock);
            session.BeginTutorial();
            for(int attempt=0;attempt<2;attempt++)
            {
                Answer(session,clock);session.RequestExam();view.ApplyPilotSession(session,3,0);
                Require(VisibleText(view).Contains("Practice exam")&&!VisibleText(view).Contains("Correct answer"),"exam ready shows tutorial feedback");
                if(attempt==0)Render(view,"exam-ready");
                session.BeginExam();clock.Now+=5;session.Tick();
                for(int i=0;i<10;i++)
                {
                    view.ApplyPilotSession(session,3,0);
                    Require(view.PilotTrialVisible&&!VisibleText(view).Contains("Correct answer"),"exam leaked feedback or hid a trial");
                    Answer(session,clock,i<7+attempt);
                }
                view.ApplyPilotSession(session,3,0);
                Require(VisibleText(view).Contains((7+attempt)+" of 10 correct"),"exam score is missing");
                if(attempt==0)Render(view,"exam-retry");
                session.Continue();
                Require(session.Phase==(attempt==0?PilotPhase.Tutorial:PilotPhase.BlockReady),"exam retry boundary changed");
            }
            view.ApplyPilotSession(session,3,0);Render(view,"block-ready");
            string ready=VisibleText(view).Replace("\n"," ");
            Require(ready.Contains("Release all buttons.")&&ready.Contains("Look ahead.")&&
                ready.Contains("countdown starts when both are ready.")&&!ready.Contains("Pull the trigger")&&
                !ready.Contains("Wait for the researcher"),"participant lacks hands-free start guidance");
            Readable(view,"previewInputText",17);
            session.BeginBlock();clock.Now+=1;view.ApplyPilotSession(session,3,0);
            session.CancelBlockCountdown("operator_not_ready");view.ApplyPilotSession(session,3,0);
            Require(VisibleText(view).Replace("\n"," ")==ready&&!Named(view,"PhaseRemainingSeconds").gameObject.activeInHierarchy,
                "cancelled countdown is still visible");
            clock.Now=Math.Ceiling(clock.Now);
            session.BeginBlock();view.ApplyPilotSession(session,3,0);Render(view,"block-countdown");
            Require(VisibleText(view).Contains("Block starts in"),"formal countdown mistaken for practice");
            for(int seconds=5;seconds>0;seconds--)
            {
                view.ApplyPilotSession(session,3,0);
                Require(Named(view,"PhaseRemainingSeconds").GetComponent<TextMesh>().text==seconds.ToString(),
                    "participant countdown missed "+seconds);
                clock.Now++;session.Tick();
            }
            clock.Now+=2;session.Tick();clock.Now+=6;session.Tick();
            int ordinal=0;
            while(session.Phase==PilotPhase.Questionnaire)
            {
                ordinal++;view.ApplyPilotSession(session,3,0);
                Require(VisibleText(view).Contains("Item "+ordinal)&&!VisibleText(view).Contains("cannot judge"),
                    "skipped item exposed or counted");
                session.SubmitRating(3);
            }
            Require(ordinal==5&&session.Phase==PilotPhase.Rest,"no-avatar questionnaire length changed");
            view.ApplyPilotSession(session,3,0);Render(view,"rest-locked");
            Require(!VisibleText(view).Contains("Pull the trigger")&&!Named(view,"PilotRatingScale").gameObject.activeInHierarchy,
                "rest opened early or retained rating controls");
            clock.Now+=config.MinimumRestSeconds;view.ApplyPilotSession(session,3,0);Render(view,"rest-ready");
            Require(VisibleText(view).Contains("Pull the trigger"),"rest release cue missing");
        }
#if STROOP_XR_PREVIEW
        static void Set(object owner,string name,object value)
        {owner.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(owner,value);}
        static void Invoke(object owner,string name,params object[] args)
        {owner.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(owner,args);}
        static void PilotPreparation()
        {
            // Use the packaged classroom's actual serialized wiring, rather
            // than View(), which already creates a pilot presentation and
            // previously bypassed PreparePilot's duplicate-mapping path.
            const string path="Assets/Stroop/Generated/ViveClassroomPreview.unity";
            Require(File.Exists(path),"generated player scene is missing");
            var scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Single);
            var view=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<WorldSpaceExperimentView>(true)).Single();
            var rig=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<ViveStroopPreviewRig>(true)).Single();
            var owner=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<ViveStroopDevelopmentBootstrap>(true)).Single();
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            Require(ReferenceEquals(typeof(ViveStroopDevelopmentBootstrap).GetField("view",flags).GetValue(owner),view)&&
                ReferenceEquals(typeof(ViveStroopDevelopmentBootstrap).GetField("rig",flags).GetValue(owner),rig),"saved pilot owner wiring is incomplete");
            Require(ReferenceEquals(typeof(ViveStroopPreviewRig).GetField("development",flags).GetValue(rig),owner),"saved rig has no pilot owner");
            Require(!rig.ViewRunning&&typeof(ViveStroopDevelopmentBootstrap).GetField("device",flags).GetValue(owner)==null,
                "saved scene started an input adapter or XR automatically");
            var clock=new MonotonicClock("synthetic-pilot-preparation");
            typeof(ViveStroopDevelopmentBootstrap).GetProperty("PilotSelected",flags).SetValue(owner,true);
            Set(owner,"sharedClock",clock);
            foreach(bool observer in new[]{false,true,false})
            {
                typeof(ViveStroopDevelopmentBootstrap).GetProperty("PilotOperator",flags).SetValue(owner,observer);
                Invoke(owner,"PreparePilotView");
                Require(!view.AvatarRoot.gameObject.activeSelf,"saved-scene preview exposed a disassembled avatar");
                var before=view.PilotCamera.transform;
                before.position=new Vector3(.61f,1.972f,2.476f);
                var looking=before.rotation;
                Invoke(rig,"AlignPilotPosition",observer);
                var expected=observer?view.PilotObserverEyePosition:WorldSpaceExperimentView.PilotParticipantEyePosition;
                Require(Vector3.Distance(before.position,expected)<.0001f&&Mathf.Abs(before.position.y-1.55f)<.0001f&&
                    Quaternion.Angle(before.rotation,looking)<.01f,"standing or seated headset changed eye level or rotation");
                Require(view.Role==(observer?Actor.Operator:Actor.Participant),"pilot preparation kept the wrong display role");
                Require(view.GetComponentsInChildren<Transform>(true).Count(x=>x.name=="ViveControllerLegend")==1,
                    "pilot preparation duplicated or omitted the fixed controller legend");
                Require(ReferenceEquals(owner.SharedClock,clock)&&typeof(ViveStroopDevelopmentBootstrap).GetField("device",flags).GetValue(owner)==null,
                    "view preparation replaced the clock or registered inputs before explicit XR start");
                Require(typeof(ViveStroopDevelopmentBootstrap).GetField("pilotLink",flags).GetValue(owner)==null&&
                    typeof(ViveStroopDevelopmentBootstrap).GetField("pilotRecorder",flags).GetValue(owner)==null,
                    "network-free view preparation opened a room or recorder");
            }
            // Global legacy mapping protection must stay strict. The repair is
            // removal of a duplicate caller, not making all configurations no-op.
            bool duplicateRejected=false;
            try{view.ConfigureViveDevelopmentPreview(ViveFixedTrackpadMapping.Create(),ViveFixedTrackpadMapping.SectorThreshold);}
            catch(InvalidOperationException e){duplicateRejected=e.Message=="A VIVE mapping is already configured.";}
            Require(duplicateRejected,"legacy duplicate mapping guard was weakened");
            var manager=XRGeneralSettings.Instance==null?null:XRGeneralSettings.Instance.Manager;
            Require(manager!=null&&manager.activeLoader==null&&!manager.isInitializationComplete,"fixture requires the saved, unstarted XR manager");
            // Register and release InputActionMaps only. Do not initialize the
            // loader, poll hardware or open an installed eye client.
            foreach(bool observer in new[]{false,true})
            {
                typeof(ViveStroopDevelopmentBootstrap).GetProperty("PilotOperator",flags).SetValue(owner,observer);
                Invoke(owner,"PreparePilotView");
                Require(!view.AvatarRoot.gameObject.activeSelf,"saved-scene preview exposed a disassembled avatar");
                var before=view.PilotCamera.transform;
                before.position=new Vector3(.61f,1.972f,2.476f);
                var looking=before.rotation;
                Invoke(rig,"AlignPilotPosition",observer);
                var expected=observer?view.PilotObserverEyePosition:WorldSpaceExperimentView.PilotParticipantEyePosition;
                Require(Vector3.Distance(before.position,expected)<.0001f&&Mathf.Abs(before.position.y-1.55f)<.0001f&&
                    Quaternion.Angle(before.rotation,looking)<.01f,"standing or seated headset changed eye level or rotation");
                try
                {
                    owner.PrepareInputBeforeXr();
                    Require((bool)typeof(ViveStroopDevelopmentBootstrap).GetProperty("StartupControllerConfigured",flags).GetValue(owner),
                        "pilot role did not register startup controller input");
                    var device=typeof(ViveStroopDevelopmentBootstrap).GetField("device",flags).GetValue(owner);
                    Require((VivePreviewControllerHand)device.GetType().GetProperty("Hand").GetValue(device)==VivePreviewControllerHand.Automatic,
                        "pilot role lost automatic single-controller selection");
                    bool secondRejected=false;
                    try{owner.PrepareInputBeforeXr();}catch(InvalidOperationException){secondRejected=true;}
                    Require(secondRejected,"duplicate input registration was permitted");
                    Require(manager.activeLoader==null&&!rig.ViewRunning&&ReferenceEquals(owner.SharedClock,clock),
                        "input registration started XR or changed the pilot clock");
                }
                finally{owner.AfterXrStop();}
                Require(typeof(ViveStroopDevelopmentBootstrap).GetField("device",flags).GetValue(owner)==null,"input adapter cleanup failed");
            }
        }
        static void PilotLifecycle()
        {
            var view=View();
            var rig=new GameObject("SyntheticPilotRigLifecycle").AddComponent<ViveStroopPreviewRig>();
            var bootstrap=new GameObject("SyntheticPilotBootstrapLifecycle").AddComponent<ViveStroopDevelopmentBootstrap>();
            // Wire the ordinary scene-owned view without constructing an input
            // adapter or starting its XR loader. No native client is available.
            Set(rig,"view",view);Set(rig,"previewCamera",view.PilotCamera);
            rig.ConfigureDevelopment(bootstrap);bootstrap.Configure(rig,view);
            typeof(ViveStroopDevelopmentBootstrap).GetProperty("PilotSelected",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(bootstrap,true);
            Set(bootstrap,"sharedClock",new MonotonicClock("synthetic-lifecycle"));
            Require((bool)typeof(ViveStroopDevelopmentBootstrap).GetProperty("PilotSelected",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(bootstrap)&&bootstrap.SharedClock!=null,"pilot selection has no shared clock");
            var clock=new Clock();var session=Session(clock,PilotTask.InkColour);session.BeginTutorial();
            Set(bootstrap,"pilotSession",session);view.ApplyPilotSession(session,3,0);
            Require(view.PilotTrialVisible,"lifecycle fixture has no initial task mesh");
            Invoke(rig,"SetStatus","Synthetic eye status changes while a pilot task is active.");
            Require(rig.Status.StartsWith("Synthetic eye status",StringComparison.Ordinal),"pilot rig diagnostic was not retained");
            Require(view.PilotTrialVisible&&!VisibleText(view).Contains("VIVE input unavailable"),"status returned pilot presentation to legacy unconfigured view");
            var p=view.PilotObserverEyePosition;var q=view.PilotObserverFacing;
            view.ApplyPilotAvatar(new Vec3(p.x,p.y,p.z),new Rotation(q.x,q.y,q.z,q.w),new Vec3(0,0,-1),true,true,true);
            Require(view.AvatarRoot.gameObject.activeInHierarchy,"failure fixture avatar was not initially shown");
            bool logs=Debug.unityLogger.logEnabled;
            try{Debug.unityLogger.logEnabled=false;Invoke(bootstrap,"FailPilot","Synthetic expected lifecycle fault");}
            finally{Debug.unityLogger.logEnabled=logs;}
            Require(session.Phase==PilotPhase.Ended&&session.EndReason=="TechnicalEnd","pilot fault did not terminate the session");
            Require(!view.PilotTrialVisible&&!Named(view,"Stimulus").gameObject.activeInHierarchy,"closed pilot left an old stimulus visible");
            Require(!view.AvatarRoot.gameObject.activeInHierarchy&&VisibleText(view).Contains("Session stopped"),"fault did not hide avatar and display the stop notice");
            Invoke(rig,"SetStatus","Synthetic cleanup status after failure.");
            Require(VisibleText(view).Contains("Session stopped"),"cleanup status erased the pilot stop notice");
            Render(view,"pilot-fault-notice");
            // Unity ignores Application.Quit in Edit Mode. A cleared owner is a
            // deliberate sentinel: the completed quit path must return before
            // PollPilot or any apparatus read, just as the legacy rig does.
            Set(rig,"quitRequested",true);rig.ConfigureDevelopment(null);
            Invoke(rig,"UpdatePilotRig");
            Require(!rig.ViewRunning&&typeof(ViveStroopPreviewRig).GetProperty("PilotWorker",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(rig)==null,"completed quit restarted an apparatus source");
            Set(rig,"quitRequested",false);rig.ConfigureDevelopment(bootstrap);
        }
#endif
        public static void Run()
        {
            if(!Application.isBatchMode||Application.isPlaying)throw new InvalidOperationException("Run the fixture in isolated batch Edit Mode.");
            output=Environment.GetEnvironmentVariable("STROOP_PILOT_EVIDENCE");
            if(String.IsNullOrWhiteSpace(output)||!Path.IsPathRooted(output))throw new ArgumentException("Set STROOP_PILOT_EVIDENCE to an absolute output folder.");
            if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null||GraphicsSettings.currentRenderPipeline!=null)
                throw new InvalidOperationException("Use the built-in graphics pipeline without -nographics.");
            Directory.CreateDirectory(output);checks=0;
            PilotNavigation();
#if STROOP_XR_PREVIEW
            PilotPreparation();
#endif
            foreach(PilotTask task in Enum.GetValues(typeof(PilotTask)))
            {
                var view=View();var clock=new Clock();var session=Session(clock,task);session.BeginTutorial();
                view.ApplyPilotSession(session,3,0);
                if(task==PilotTask.VisualSearch)
                {
                    for(int pass=0;pass<4;pass++)view.ApplyPilotSession(session,3,0);
                    Require(view.PilotTargetVisible&&!view.PilotTrialVisible,"target preview was marked as an answerable array");Render(view,"visual-search-cue");
                    for(int i=0;i<4;i++)
                    {
                        clock.Now+=2;session.Tick();view.ApplyPilotSession(session,3,0);
                        for(int pass=0;pass<4;pass++)view.ApplyPilotSession(session,3,0);
                        Require(view.PilotTrialVisible&&!view.PilotTargetVisible,"search array remained held after its preview");
                        int size=session.CurrentTrial.Stimulus.VisualSearch.SetSize;
                        int visible=view.GetComponentsInChildren<Transform>(true).Count(x=>x.name.StartsWith("SearchSlot",StringComparison.Ordinal)&&x.gameObject.activeInHierarchy);
                        Require(visible==size,"search backpack count mismatch");Render(view,"visual-search-"+size);
                        Answer(session,clock);session.Continue();view.ApplyPilotSession(session,3,0);
                    }
                }
                else
                {
                    Require(view.PilotTrialVisible,"tutorial stimulus is hidden");
                    var word=Named(view,"Stimulus").GetComponent<TextMesh>();
                    if(task==PilotTask.SameDirection||task==PilotTask.OppositeDirection)
                    {
                        string arrow=word.text;
                        for(int pass=0;pass<4;pass++)view.ApplyPilotSession(session,3,0);
                        Require(word.text==arrow&&new[]{"↑","→","↓","←"}.Contains(word.text),"direction task did not draw a stable arrow");
                        Require(word.color==Color.white,"direction arrow inherited a colour cue");
                        var legend=Named(view,"ViveControllerLegend");Require(legend==null||!legend.gameObject.activeInHierarchy,"direction task shows colour mapping");
                    }
                    Render(view,task.ToString().ToLowerInvariant());
                }
                Require(!VisibleText(view).Contains("Yoked")&&!VisibleText(view).Contains("Live WoZ"),"participant display exposes the manipulation");
                Answer(session,clock,false);view.ApplyPilotSession(session,3,0);
                Require(VisibleText(view).Replace("\n"," ").Contains("Correct answer: "+session.CurrentTrial.ExpectedAnswer),
                    task+" tutorial answer differs from scored response");
                Require(!Named(view,"ViveControllerLegend").gameObject.activeInHierarchy,"tutorial feedback retained colour legend");
                Readable(view,"messageText",17);
            }
            {
                var view=View();var clock=new Clock();var session=Session(clock,PilotTask.InkColour,false);session.BeginTutorial();
                Answer(session,clock,false);view.ApplyPilotSession(session,3,0);
                Require(Named(view,"TutorialAnswerMark").gameObject.activeInHierarchy,"incorrect feedback mark missing");
                Require(VisibleText(view).Contains("Correct answer"),"incorrect response omits the correct answer");Render(view,"tutorial-incorrect");
                Require(VisibleText(view).Contains("> Continue tutorial"),"tutorial selection missing");
                Readable(view,"messageText",17);Readable(view,"previewInputText",17);Readable(view,"provisionalText",17);Readable(view,"previewStatusText",17);
                session.Continue();Answer(session,clock,true);view.ApplyPilotSession(session,3,1);Render(view,"tutorial-correct");
                Require(VisibleText(view).Contains("> Start practice exam"),"practice exam selection missing");
                session.RequestExam();session.BeginExam();view.ApplyPilotSession(session,3,0);Render(view,"exam-countdown");
                Require(Named(view,"PhaseRemainingSeconds").GetComponent<TextMesh>().text=="5","exam countdown is not five seconds");
                clock.Now+=5;session.Tick();for(int i=0;i<10;i++)Answer(session,clock);
                Require(session.ExamPassed,"synthetic exam did not pass");view.ApplyPilotSession(session,3,0);Render(view,"exam-passed");
                Readable(view,"phaseText",20);Readable(view,"messageText",20);Readable(view,"previewInputText",17);
                session.Continue();session.SetLiveEyeAvailability(true);session.BeginBlock();clock.Now+=5;session.Tick();view.ApplyPilotSession(session,3,0);
                var legend=Named(view,"ViveControllerLegend");Require(legend==null||!legend.gameObject.activeInHierarchy,"showHints=false did not hide the formal legend");
                var p=view.PilotObserverEyePosition;var q=view.PilotObserverFacing;var gaze=(WorldSpaceExperimentView.PilotParticipantEyePosition-p).normalized;
                view.ApplyPilotAvatar(new Vec3(p.x,p.y,p.z),new Rotation(q.x,q.y,q.z,q.w),new Vec3(gaze.x,gaze.y,gaze.z),true,true,true);
                Require(view.AvatarRoot.gameObject.activeInHierarchy&&!view.HeadHeld&&!view.EyesHeld,"valid avatar pose failed");
                if(session.Task==PilotTask.InkColour) StudioChecks(view);
                if(session.TargetPreviewActive)
                {
                    var preview=PilotPrompt.Capture(session,view.PilotTargetVisible,view.PilotTrialVisible);
                    Require(preview!=null&&preview.IsTarget&&!view.PilotTrialVisible,"visible target was not shared as a cue");
                    clock.Now+=VisualSearchTrial.TargetPreviewSeconds+.001;session.Tick();view.ApplyPilotSession(session,3,0);
                }
                Require(!view.PilotTargetVisible&&view.PilotTrialVisible,"missing participant stimulus for "+session.Task);
                Require(PilotPrompt.Capture(session,view.PilotTargetVisible,view.PilotTrialVisible)==null,
                    "unacknowledged trial was shared with the operator");
#if STROOP_XR_PREVIEW
                // Simulated post-render passes on the existing classroom view.
                // No headset, file writer, acquisition or network session.
                var gate=new PilotRenderGate();
                int frame=Time.frameCount;
                Require(!gate.Begin(frame,view.PilotAoiRenderMatches,"Left"),"unmatched initial pass spent the frame");
                Invoke(view,"ObserveViveEyeAoiCameraRender",view.PilotCamera);
                Require(gate.Begin(frame,view.PilotAoiRenderMatches,"Right"),"matching classroom callback did not reach AOI capture");
                var aoi=view.PilotGazeAoi(view.PilotCamera.transform.position,Vector3.forward,false);
                Require(aoi["aoi_reason"]=="invalid_ray"&&aoi["render_frame"]==frame.ToString(),
                    "invalid direction must remain an observation on its original frame");
                var origin=view.PilotCamera.transform.position;
                foreach(var name in new[]{"LeftEye","RightEye"})
                {
                    var fix=view.PilotGazeAoi(origin,(Named(view,name).position-origin).normalized,true);
                    Require(fix["aoi_category"]=="eyes",name+" centre classified as "+fix["aoi_category"]);
                    Require(fix["tracking_frame"]==PilotConfiguration.TrackingFrame &&
                        fix["geometry_version"]==PilotConfiguration.PresentationVersion,"AOI attribution used an older layout");
                }
                var cheek=view.AvatarHead.TransformPoint(new Vector3(.029f,-.046f,0));
                Require(view.PilotGazeAoi(origin,(cheek-origin).normalized,true)["aoi_category"]=="remaining_face",
                    "cheek ray missed the avatar face");
                Require(view.PilotGazeAoi(origin,(WorldSpaceExperimentView.TaskDisplayPosition-origin).normalized,true)["aoi_category"]=="task",
                    "stimulus centre missed the board");
                gate.Commit(frame,true);
                Invoke(view,"ObserveViveEyeAoiCameraRender",view.PilotCamera);
                Require(!gate.Begin(frame,view.PilotAoiRenderMatches,"Left")&&gate.Summary()["duplicate_skipped"]=="1",
                    "additional camera pass would duplicate the same analysis view");
                Require(!session.CurrentTrial.Onset.HasValue,"synthetic AOI callbacks acknowledged an unseen trial");
#endif
                view.ApplyPilotAvatar(new Vec3(p.x,p.y,p.z),new Rotation(q.x,q.y,q.z,q.w),new Vec3(0,0,0),true,false,true);
#if STROOP_XR_PREVIEW
                Require(!view.PilotAoiRenderMatches,"avatar update reused a completed render from an earlier revision");
#endif
                Require(view.AvatarRoot.gameObject.activeInHierarchy&&!view.HeadHeld&&view.EyesHeld,"eye loss hides valid head");
                Require(!view.PilotAvatarGazeValid&&Vector3.Dot(view.PilotAvatarGazeDirection,view.PilotAvatarHeadForward)>.9999f,
                    "missing gaze should use the head axis without claiming measured gaze");
                clock.Now+=2;session.Tick();view.ApplyPilotSession(session,3,0);Render(view,"block-fireworks");
                Require(Named(view,"GentleCompletionFireworks").gameObject.activeInHierarchy,"block fireworks are hidden");
                clock.Now+=6;session.Tick();view.ApplyPilotSession(session,3,0);Render(view,"questionnaire");
                while(session.Phase==PilotPhase.Questionnaire)
                {
                    int rating=1+session.QuestionIndex%5;
                    view.ApplyPilotSession(session,rating,0);Render(view,"questionnaire-"+(session.QuestionIndex+1));
                    var shown=VisibleText(view);
                    Require(shown.Replace("\n"," ").Contains(session.QuestionText),"questionnaire item changed or truncated");
                    Require(shown.Contains("Pad up +1 / down -1")&&shown.Contains("1 = strongly disagree")&&shown.Contains("5 = strongly agree"),
                        "questionnaire scale or step direction changed");
                    for(int digit=1;digit<=5;digit++)
                    {
                        var label=Named(view,"PilotRating"+digit).GetComponent<TextMesh>();
                        Require(label.text==(digit==rating?"["+digit+"]":digit.ToString()),"wrong highlighted rating");
                        Readable(view,label,17);
                    }
                    Require(VisibleText(view).Contains("Menu: cannot judge")== (session.QuestionIndex==3),"cannot-judge action visibility mismatches the item");
                    Readable(view,"messageText",20);Readable(view,"previewStatusText",17);Readable(view,"previewInputText",17);
                    session.SubmitRating(3);
                }
                Require(session.Phase==PilotPhase.Ended,"source fixture failed to finish");view.ApplyPilotSession(session,3,0);Render(view,"final-fireworks");
                Require(Named(view,"GentleCompletionFireworks").gameObject.activeInHierarchy,"final fireworks missing");
                Require(!VisibleText(view).Contains("You may remove the headset."),"remove-headset prompt appears before final celebration finishes");
                typeof(WorldSpaceExperimentView).GetField("pilotPhaseChangedAt",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(view,Time.realtimeSinceStartupAsDouble-6.1);
                view.ApplyPilotSession(session,3,0);Render(view,"final-thank-you");
                Require(VisibleText(view).Replace("\n"," ").Contains("Thank you for participating!"),"final thanks missing");
                Require(VisibleText(view).Replace("\n"," ").Contains("You may remove the headset."),"final remove-headset prompt missing");
                Require(!Named(view,"GentleCompletionFireworks").gameObject.activeInHierarchy,"fireworks did not finish after six seconds");
                view.SetPilotNotice("Please wait","The researcher is checking the connection.");
                Require(!view.PilotTrialVisible,"notice left a trial answerable");Render(view,"connection-notice");
            }
            {
                var view=View();var originalEye=view.PilotObserverEyePosition;var originalFacing=view.PilotObserverFacing;
                view.ConfigurePilotObserver(true);view.PilotCamera.transform.SetPositionAndRotation(originalEye,originalFacing);
                Require(view.Role==Actor.Operator,"same participant scene cannot switch to observer role");
                var ready = new PilotPeerFrame { Phase = "BlockReady", Task = "InkColour", Condition = "Live",
                    SharePose = true, HeadValid = true, ParticipantReadiness = PilotReadiness.CheckGaze };
                view.SetPilotOperatorState(ready, PilotReadinessRules.Operator(ready, PilotReadiness.Ready, false));
                var labels = VisibleText(view);
                Require(labels.Contains("Participant") && labels.Contains("Operator") &&
                    labels.Split(new[] { "Check gaze" }, StringSplitOptions.None).Length == 3, "missing two gaze checks");
                foreach (string field in new[] { "phaseText", "messageText", "previewInputText", "previewStatusText", "provisionalText" })
                    Readable(view, field, 17);
                view.SetPilotOperatorState(ready, PilotReadiness.Ready);
                Require(VisibleText(view).Contains("Check gaze") && VisibleText(view).Contains("Ready"), "independent local and remote status");
                ready.EyeValid = true;
                ready.ParticipantReadiness = PilotReadiness.ReleaseButtons;
                view.SetPilotOperatorState(ready, PilotReadiness.CheckGaze);
                Require(VisibleText(view).Contains("Release buttons") && VisibleText(view).Contains("Check gaze"), "two independent instructions");
                Render(view,"observer-readiness-action");
                foreach (PilotReadiness state in Enum.GetValues(typeof(PilotReadiness)))
                {
                    ready.ParticipantReadiness = state;
                    view.SetPilotOperatorState(ready, state);
                    Require(VisibleText(view).Contains(PilotReadinessRules.Caption(state)), "missing status " + state);
                    Readable(view, "previewStatusText", 17);
                    Readable(view, "provisionalText", 17);
                    CheckWall(view);
                }
                ready.ParticipantReadiness = PilotReadiness.Ready;
                view.SetPilotOperatorState(ready, PilotReadiness.Ready);
                Require(VisibleText(view).Contains("Starts when both are ready."),"operator missing hands-free start cue");
                Render(view,"observer-block-ready");
                view.SetPilotOperatorState(null, PilotReadiness.Ready, true);
                Require(VisibleText(view).Contains("Signal delayed") && !VisibleText(view).Contains("Block starts in"), "lost participant status");
                Render(view,"observer-signal-delayed");
                foreach(bool share in new[]{true,false})
                {
                    for(byte seconds=5;seconds>0;seconds--)
                    {
                        view.SetPilotOperatorState(new PilotPeerFrame{Phase="Countdown",Task="InkColour",
                            Condition=share?"Live":"NoAvatar",SharePose=share,CountdownSeconds=seconds,
                            ParticipantReadiness=PilotReadiness.Ready}, PilotReadiness.Ready);
                        var shown=VisibleText(view);
                        Require(shown.Contains("Block starts in "+seconds+" s")&&!shown.Contains("InkColour")&&
                            !shown.Contains("NoAvatar")&&(share||shown.Contains("Status only.")),"operator lost countdown or leaked task data");
                        if(seconds==5)Render(view,share?"observer-countdown":"observer-countdown-status");
                    }
                    Readable(view,"phaseText",17);Readable(view,"messageText",17);
                    view.SetPilotOperatorState(new PilotPeerFrame{Phase="BlockReady",SharePose=share});
                    Require(!VisibleText(view).Contains("Block starts in"),"operator retained a cancelled countdown");
                }
                view.SetPilotOperatorState(new PilotPeerFrame{Phase="Countdown"});
                Require(!VisibleText(view).Contains("Block starts in"),"exam labelled as a formal block");
                view.SetPilotOperatorState(new PilotPeerFrame{Phase="Formal",Task="InkColour",SharePose=true,
                    BlockSecondsRemaining=94,HeadValid=true,ParticipantReadiness=PilotReadiness.Ready},PilotReadiness.Ready);
                view.ApplyPilotAvatar(new Vec3(-.5,1.55,0),Rotation.Identity,new Vec3(0,0,1),true,true,true);
                Require(!Named(view,"Stimulus").gameObject.activeInHierarchy,"observer can see stimulus");
                Require(!view.PilotTrialVisible,"observer is allowed to respond");Render(view,"observer-participant");
                Require(VisibleText(view).Contains("Block in progress")&&VisibleText(view).Contains("1:34 left")&&!VisibleText(view).Contains("InkColour"),"operator status leaked a task or omitted the phase");
                Readable(view,"phaseText",17);Readable(view,"messageText",17);
                CheckWall(view);
                CheckObserverMotion(view);
                CheckLiveBoard(view);
                view.SetPilotOperatorState(new PilotPeerFrame{Phase="Formal",Task="VisualSearch",SharePose=false,
                    ParticipantReadiness=PilotReadiness.Ready},PilotReadiness.Ready);
                view.ApplyPilotAvatar(new Vec3(),Rotation.Identity,new Vec3(),false,false,false);
                Require(!view.AvatarRoot.gameObject.activeInHierarchy,"no-avatar monitor shows live participant");Render(view,"observer-status-only");
                Require(VisibleText(view).Contains("Status only.")&&!VisibleText(view).Contains("VisualSearch"),"operator cannot distinguish status-only view");
                view.SetPilotOperatorState(new PilotPeerFrame{Phase="Rest",InterruptedRest=true});
                Require(VisibleText(view).Contains("Block interrupted")&&!VisibleText(view).Contains("1:34"),"operator missed interruption");
                CheckWall(view);
                Render(view,"observer-interrupted");
                view.SetPilotOperatorState(new PilotPeerFrame{Phase="PrivatePayload",Condition="Yoked"});
                Require(!VisibleText(view).Contains("PrivatePayload")&&VisibleText(view).Contains("Waiting for status"),"unknown network phase printed verbatim");
                view.SetPilotOperatorState(null);
                Require(!VisibleText(view).Contains("Observe naturally."),"expired observer prompt remained live");
                view.SetPilotOperatorState(new PilotPeerFrame { Phase = "Ended" });
                Require(!VisibleText(view).Contains("Ready") && VisibleText(view).Contains("Session ended"), "stale readiness after session end");
                CheckWall(view);
                view.SetPilotNotice("Session stopped","Please speak with the researcher.");
                CheckWall(view);
                view.ConfigurePilotObserver(false);
                view.ShowPilotRecordingChoice(0);
                var backing=Named(view,"FixedWorldMenuBacking");
                Require(!Named(view,"Observer wall display").gameObject.activeInHierarchy &&
                    (backing.parent.position-WorldSpaceExperimentView.FixedMenuPosition).sqrMagnitude<.000001f &&
                    backing.GetComponent<Renderer>().sharedMaterial.GetInt("_DepthTest")== (int)UnityEngine.Rendering.CompareFunction.Always &&
                    !VisibleText(view).Contains("Session stopped"),"return to participant retained operator UI or depth state");
            }
#if STROOP_XR_PREVIEW
            PilotLifecycle();
#endif
            File.WriteAllText(Path.Combine(output,"pilot-fixture-result.txt"),"checks="+checks+"\nsynthetic_editor_only=true\nheadset_acceptance=false\n");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            Debug.Log("PILOT_PRESENTATION_FIXTURE_PASSED checks="+checks+" output="+output);
        }
    }
}
#endif
