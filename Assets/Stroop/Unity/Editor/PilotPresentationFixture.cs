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
            view.Initialize(camera,Actor.Participant);view.ConfigurePilotObserver(false);
            camera.transform.SetPositionAndRotation(WorldSpaceExperimentView.CenteredParticipantReference,Quaternion.identity);
            view.SetPresentationAvailable(true);return view;
        }
        static Transform Named(WorldSpaceExperimentView view,string name)
        {return view.GetComponentsInChildren<Transform>(true).FirstOrDefault(x=>x.name==name);}
        static string VisibleText(WorldSpaceExperimentView view)
        {return String.Join("\n",view.GetComponentsInChildren<TextMesh>(true).Where(x=>x.gameObject.activeInHierarchy&&x.GetComponent<Renderer>().enabled).Select(x=>x.text));}
        static void Readable(WorldSpaceExperimentView view,string field,double minimumPixels)
        {
            var label=(TextMesh)typeof(WorldSpaceExperimentView).GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(view);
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
#if STROOP_XR_PREVIEW
            PilotPreparation();
#endif
            foreach(PilotTask task in Enum.GetValues(typeof(PilotTask)))
            {
                var view=View();var clock=new Clock();var session=Session(clock,task);session.BeginTutorial();
                view.ApplyPilotSession(session,3,0);
                if(task==PilotTask.VisualSearch)
                {
                    Require(!view.PilotTrialVisible,"target preview was marked as an answerable array");Render(view,"visual-search-cue");
                    for(int i=0;i<4;i++)
                    {
                        clock.Now+=2;session.Tick();view.ApplyPilotSession(session,3,0);
                        Require(view.PilotTrialVisible,"search array remained held after its preview");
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
                        Require(new[]{"↑","→","↓","←"}.Contains(word.text),"direction task did not draw an arrow");
                        Require(word.color==Color.white,"direction arrow inherited a colour cue");
                        var legend=Named(view,"ViveControllerLegend");Require(legend==null||!legend.gameObject.activeInHierarchy,"direction task shows colour mapping");
                    }
                    Render(view,task.ToString().ToLowerInvariant());
                }
                Require(!VisibleText(view).Contains("Yoked")&&!VisibleText(view).Contains("Live WoZ"),"participant display exposes the manipulation");
            }
            {
                var view=View();var clock=new Clock();var session=Session(clock,PilotTask.InkColour,false);session.BeginTutorial();
                Answer(session,clock,false);view.ApplyPilotSession(session,3,0);
                Require(Named(view,"TutorialAnswerMark").gameObject.activeInHierarchy,"incorrect feedback mark missing");
                Require(VisibleText(view).Contains("Correct answer"),"incorrect response omits the correct answer");Render(view,"tutorial-incorrect");
                Readable(view,"messageText",17);Readable(view,"previewInputText",17);Readable(view,"previewStatusText",17);
                session.Continue();Answer(session,clock,true);view.ApplyPilotSession(session,3,1);Render(view,"tutorial-correct");
                session.RequestExam();session.BeginExam();view.ApplyPilotSession(session,3,0);Render(view,"exam-countdown");
                Require(Named(view,"PhaseRemainingSeconds").GetComponent<TextMesh>().text=="5","exam countdown is not five seconds");
                clock.Now+=5;session.Tick();for(int i=0;i<10;i++)Answer(session,clock);
                Require(session.ExamPassed,"synthetic exam did not pass");view.ApplyPilotSession(session,3,0);Render(view,"exam-passed");
                Readable(view,"phaseText",20);Readable(view,"messageText",20);Readable(view,"previewInputText",17);
                session.Continue();session.SetLiveEyeAvailability(true);session.BeginBlock();clock.Now+=5;session.Tick();view.ApplyPilotSession(session,3,0);
                var legend=Named(view,"ViveControllerLegend");Require(legend==null||!legend.gameObject.activeInHierarchy,"showHints=false did not hide the formal legend");
                var p=view.PilotObserverEyePosition;var q=view.PilotObserverFacing;var gaze=(WorldSpaceExperimentView.CenteredParticipantReference-p).normalized;
                view.ApplyPilotAvatar(new Vec3(p.x,p.y,p.z),new Rotation(q.x,q.y,q.z,q.w),new Vec3(gaze.x,gaze.y,gaze.z),true,true,true);
                Require(view.AvatarRoot.gameObject.activeInHierarchy&&!view.HeadHeld&&!view.EyesHeld,"valid avatar pose failed");
                view.ApplyPilotAvatar(new Vec3(p.x,p.y,p.z),new Rotation(q.x,q.y,q.z,q.w),new Vec3(0,0,0),true,false,true);
                Require(view.AvatarRoot.gameObject.activeInHierarchy&&!view.HeadHeld&&view.EyesHeld,"eye loss hides valid head");
                clock.Now+=2;session.Tick();view.ApplyPilotSession(session,3,0);Render(view,"block-fireworks");
                Require(Named(view,"GentleCompletionFireworks").gameObject.activeInHierarchy,"block fireworks are hidden");
                clock.Now+=6;session.Tick();view.ApplyPilotSession(session,3,0);Render(view,"questionnaire");
                while(session.Phase==PilotPhase.Questionnaire)
                {
                    view.ApplyPilotSession(session,3,0);Render(view,"questionnaire-"+(session.QuestionIndex+1));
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
                view.SetPilotOperatorState(new PilotPeerFrame{Phase="Formal",Task="InkColour",SharePose=true});
                view.ApplyPilotAvatar(new Vec3(-.5,1.6,0),Rotation.Identity,new Vec3(0,0,1),true,true,true);
                Require(!Named(view,"Stimulus").gameObject.activeInHierarchy,"observer can see stimulus");
                Require(!view.PilotTrialVisible,"observer is allowed to respond");Render(view,"observer-blind-view");
                Readable(view,"phaseText",17);Readable(view,"messageText",17);
                view.SetPilotOperatorState(new PilotPeerFrame{Phase="Formal",Task="VisualSearch",SharePose=false});
                view.ApplyPilotAvatar(new Vec3(),Rotation.Identity,new Vec3(),false,false,false);
                Require(!view.AvatarRoot.gameObject.activeInHierarchy,"no-avatar monitor shows live participant");Render(view,"observer-status-only");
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
