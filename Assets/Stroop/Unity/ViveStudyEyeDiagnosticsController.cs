#if STROOP_XR_PREVIEW
using System;
using System.Collections;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace AvatarStroop.Unity
{
    // Optional local researcher page. It cannot construct a participant session,
    // write eye files, change calibration, or forward samples to a WoZ peer.
    public sealed class ViveStudyEyeDiagnosticsController : MonoBehaviour
    {
        public const string SceneName="ViveStudyEyeDiagnostics";
        [SerializeField] ViveStudyEyeDiagnosticsView presentation;
        readonly ViveResearchEyeDiagnostics metrics=new ViveResearchEyeDiagnostics();
        MonotonicClock clock;
        ViveGazeValidationCapture capture;
        ViveResearchEyeSnapshot snapshot;
        XRManagerSettings manager;
        XRDisplaySubsystem display;
        XRInputSubsystem input;
        VivePreviewStartAlignment alignment;
        TrackingOriginModeFlags alignedMode;
        InputDevice alignedDevice;
        bool starting,running,stopping,ownsLoader,headReady,referenceChanged,cleanupUncertain;
        bool quitRequested,backRequested,hasPresenceEpoch,hasHeadReference;
        uint presenceEpoch;
        int alignedFrame=-1,visibleMask;
        Quaternion headReference;
        GUIStyle label,button,title;
        Vector2 scroll;
        string status="Start a live check before configuring the participant task.";
        string failureReason;
        public void Configure(ViveStudyEyeDiagnosticsView view)
        {if(Application.isPlaying||view==null)throw new InvalidOperationException("Author diagnostics outside Play Mode.");presentation=view;}
        public ViveStudyEyeDiagnosticsView Presentation {get{return presentation;}}
        internal static bool CanLeave(bool initializing,bool captureExited,bool emptyQueue,bool nativeCleanup,bool xrCleanup)
        {return !initializing&&captureExited&&emptyQueue&&nativeCleanup&&xrCleanup;}
        void Awake()
        {
            Application.runInBackground=true;Application.wantsToQuit+=WantsToQuit;
            clock=new MonotonicClock("vive-research-eye-check-"+Guid.NewGuid().ToString("N"));
            if(presentation==null){cleanupUncertain=true;status="Diagnostic scene is incomplete. Close the application.";return;}
            presentation.BaseView.Initialize(clock);presentation.Initialize();
            visibleMask=presentation.BaseView.PresentationCamera.cullingMask;
            presentation.BaseView.PresentationCamera.cullingMask=0;
            presentation.BaseView.SetInstruction("Eye tracking check\nThe researcher will start the live view.");
        }
        void OnGUI()
        {
            using(var desktop=ViveOwnerDesktopLayout.Begin())DrawDesktop(desktop.Width,desktop.Height);
        }
        void DrawDesktop(float width,float height)
        {
            if(label==null)
            {
                label=new GUIStyle(GUI.skin.label){fontSize=18,wordWrap=true};
                button=new GUIStyle(GUI.skin.button){fontSize=18,wordWrap=true};
                title=new GUIStyle(label){fontSize=24,fontStyle=FontStyle.Bold};
            }
            var old=GUI.color;GUI.color=new Color(.035f,.05f,.065f,1);GUI.DrawTexture(new Rect(0,0,width,height),Texture2D.whiteTexture);GUI.color=old;
            bool narrow=width<900;float left=narrow?width-24:Mathf.Min(540,width*.45f);
            GUILayout.BeginArea(new Rect(12,12,left,height-24));scroll=GUILayout.BeginScrollView(scroll);
            GUILayout.Label("RESEARCHER | Eye diagnostics",title);
            GUILayout.Label("Live check only. No experiment starts and no eye files are saved.",label);
            GUILayout.Label(status,label);GUILayout.Space(8);
            GUI.enabled=!starting&&!running&&!stopping&&!cleanupUncertain&&!quitRequested&&!backRequested;
            if(GUILayout.Button("Start live check",button,GUILayout.Height(44)))BeginCheck();
            GUI.enabled=(starting||running)&&!stopping;
            if(GUILayout.Button("Stop live check",button,GUILayout.Height(44)))StopCheck();
            GUI.enabled=!cleanupUncertain&&!quitRequested&&!backRequested;
            if(GUILayout.Button("Return to participant task setup",button,GUILayout.Height(44))){backRequested=true;StopCheck();}
            GUI.enabled=true;
            if(GUILayout.Button("Close application",button,GUILayout.Height(40))){quitRequested=true;StopCheck();}
            GUILayout.Space(8);
            GUILayout.Label("Headset: "+(headReady?"tracked and focused":referenceChanged?"tracking reference changed; stop and start the check":"not ready / focus unavailable"),label);
            if(snapshot!=null)
            {
                GUILayout.Label("HTC runtime: "+snapshot.Runtime+" | Calibration report: "+snapshot.Calibration,label);
                GUILayout.Label("Eye device: "+(snapshot.EyeDeviceConnected?"connected":"unavailable"),label);
                GUILayout.Label("Eye frame: "+(snapshot.FrameSequence.HasValue?snapshot.FrameSequence.Value.ToString():"unavailable")+
                    " | Age: "+(snapshot.EyeAgeSeconds.HasValue?(snapshot.EyeAgeSeconds.Value*1000).ToString("F0")+" ms":"unavailable"),label);
                GUILayout.Label("Received acquisitions: "+snapshot.AcquisitionCount+" | Host arrival rate: "+
                    (snapshot.AcquisitionRateHz.HasValue?snapshot.AcquisitionRateHz.Value.ToString("F1")+" Hz":"collecting..."),label);
                EyeLine("Left (cyan)",snapshot.Left,presentation.LeftAoi);
                EyeLine("Right (magenta)",snapshot.Right,presentation.RightAoi);
                EyeLine("Combined (green)",snapshot.Combined,presentation.CombinedAoi);
                GUILayout.Label("Status: "+snapshot.Status,label);
            }
            if(capture!=null)GUILayout.Label("Native sequence gaps: "+capture.NativeSequenceGapCount+" | Duplicates: "+capture.DuplicatePolls,label);
            GUILayout.Label("Rate uses host receipt time. SDK readiness and a target hit are not proof of eye-tracking accuracy.",label);
            GUILayout.Space(8);DrawGridControls();
            if(narrow&&presentation!=null&&presentation.DesktopPreview!=null)
                GUILayout.Label(presentation.DesktopPreview,GUILayout.Width(Mathf.Max(100,left-30)),GUILayout.Height(Mathf.Max(100,(left-30)*.625f)));
            GUILayout.EndScrollView();GUILayout.EndArea();
            if(!narrow&&presentation!=null)
            {
                var area=new Rect(left+32,22,Mathf.Max(100,width-left-48),height-44);
                if(presentation.DesktopPreview!=null)GUI.DrawTexture(area,presentation.DesktopPreview,ScaleMode.ScaleToFit,false);
            }
        }
        void EyeLine(string name,ViveResearchEyeRay ray,string aoi)
        {
            GUILayout.Label(name+": "+(ray.Usable?"valid ray | "+aoi:ray.Reason)+" | mask 0x"+ray.ValidityMask.ToString("X"),label);
        }
        void DrawGridControls()
        {
            if(presentation==null)return;
            bool old=GUI.enabled;GUI.enabled=running&&!stopping&&headReady;
            bool grid=GUILayout.Toggle(presentation.GridVisible," Show 3 x 3 target grid",button,GUILayout.Height(42));
            if(grid!=presentation.GridVisible)
            {
                presentation.SetGridVisible(grid);
                if(grid){headReference=presentation.BaseView.PresentationCamera.transform.rotation;hasHeadReference=true;}
            }
            if(presentation.GridVisible)
            {
                GUILayout.Label("Ask the wearer to look at the yellow target. Green outline = current combined gaze hit.",label);
                for(int row=0;row<3;row++)
                {
                    GUILayout.BeginHorizontal();
                    for(int column=0;column<3;column++)
                    {int i=row*3+column;if(GUILayout.Button((presentation.SelectedTargetIndex==i?"[ ":"")+(i+1)+(presentation.SelectedTargetIndex==i?" ]":""),button,GUILayout.Height(42)))presentation.SelectTarget(i);}
                    GUILayout.EndHorizontal();
                }
                if(GUILayout.Button("Set current head direction as reference",button,GUILayout.Height(42)))
                {headReference=presentation.BaseView.PresentationCamera.transform.rotation;hasHeadReference=true;}
                if(hasHeadReference&&headReady)GUILayout.Label("Head turn from reference: "+Quaternion.Angle(headReference,presentation.BaseView.PresentationCamera.transform.rotation).ToString("F1")+" degrees",label);
                GUILayout.Label("Selected target: "+(presentation.SelectedTargetIndex<0?"none":(presentation.SelectedTargetIndex+1).ToString())+" | Gaze hit: "+(presentation.HitTargetIndex<0?"none":(presentation.HitTargetIndex+1).ToString()),label);
                if(presentation.SelectedTargetAngularError.HasValue)GUILayout.Label("Angle from selected target: "+presentation.SelectedTargetAngularError.Value.ToString("F1")+" degrees (live check)",label);
            }
            GUI.enabled=old;
        }
        public void BeginCheck()
        {
            if(starting||running||stopping||capture!=null||cleanupUncertain||quitRequested||backRequested||presentation==null)return;
            if(!VivePreviewLaunchPlan.IsExpectedChildEnvironment(Environment.GetEnvironmentVariable(VivePreviewLaunchPlan.MarkerVariable),Environment.GetEnvironmentVariable(VivePreviewLaunchPlan.RuntimeVariable)))
            {status="Open AvatarStroopViveEyePreview.exe from the complete Participant package.";return;}
            metrics.Reset();snapshot=null;failureReason=null;headReady=referenceChanged=hasPresenceEpoch=hasHeadReference=false;alignedFrame=-1;
            presentation.ClearLive();presentation.SetGridVisible(false);starting=true;
            status="Starting SteamVR and the installed HTC eye client...";StartCoroutine(InitializeView());
        }
        IEnumerator InitializeView()
        {
            manager=XRGeneralSettings.Instance==null?null:XRGeneralSettings.Instance.Manager;
            if(manager==null||manager.activeLoader!=null){Fail("Expected the previous headset view to be stopped.");yield break;}
            ownsLoader=true;IEnumerator operation;
            try{operation=manager.InitializeLoader();}catch(Exception e){Fail("OpenXR startup: "+e.Message);yield break;}
            while(true)
            {
                bool more;object current=null;
                try{more=operation.MoveNext();if(more)current=operation.Current;}catch(Exception e){Fail("OpenXR startup: "+e.Message);yield break;}
                if(!more)break;yield return current;
            }
            if(!CompleteInitialization())yield break;
            try
            {
                if(manager.activeLoader==null||String.IsNullOrEmpty(OpenXRRuntime.name)||!OpenXRRuntime.name.StartsWith("SteamVR",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("SteamVR OpenXR is unavailable.");
                display=manager.activeLoader.GetLoadedSubsystem<XRDisplaySubsystem>();input=manager.activeLoader.GetLoadedSubsystem<XRInputSubsystem>();
                if(display==null||input==null)throw new InvalidOperationException("Headset display/input is unavailable.");
                manager.StartSubsystems();alignment=new VivePreviewStartAlignment();input.trackingOriginUpdated+=ReferenceChanged;
                var basis=presentation.BaseView;
                basis.TrackingOrigin.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
                basis.CameraOffset.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                basis.PresentationCamera.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                capture=new ViveGazeValidationCapture(clock);
                if(!capture.Start())throw new InvalidOperationException(capture.Diagnostic);
                running=true;status="Live check. Enable the grid when the wearer is ready.";
                basis.SetInstruction("Eye tracking check\nLook around naturally. The researcher can show a target grid.");
                Debug.Log("VIVE_RESEARCH_EYE_CHECK_STARTED: memory-only; no task or file output.");
            }
            catch(Exception e){Fail("Live check unavailable: "+e.Message);}
        }
        void Update()
        {
            if(presentation==null)return;
            Drain();
            if(stopping){if(!starting)FinishStop();return;}
            if(!running)return;
            try
            {
                UpdateHead();
                snapshot=metrics.Observe(capture.Latest,clock.Now,capture.AcquisitionCount);
                presentation.Present(snapshot,headReady);
                if(capture.HasExited||!String.IsNullOrEmpty(capture.Fault))Fail("Eye client stopped: "+(capture.Fault??capture.Diagnostic)+". "+capture.LastNativeDiagnostic);
            }
            catch(Exception e){Fail("Live check stopped: "+e.Message);}
        }
        void LateUpdate(){if(presentation!=null)presentation.RenderDesktopPreview();}
        internal bool CompleteInitialization()
        {
            starting=false;
            if(stopping||quitRequested||backRequested){stopping=true;FinishStop();return false;}
            return true;
        }
        void Drain(){if(capture==null)return;ViveRawEyeAcquisition value;for(int i=0;i<4096&&capture.TryDequeue(out value);i++){} }
        void ReferenceChanged(XRInputSubsystem subsystem){if(alignment!=null&&alignment.Applied)referenceChanged=true;}
        void UpdateHead()
        {
            var device=InputDevices.GetDeviceAtXRNode(XRNode.Head);
            bool tracked;InputTrackingState flags;Vector3 position;Quaternion rotation;
            bool pose=device.isValid&&device.TryGetFeatureValue(CommonUsages.isTracked,out tracked)&&tracked&&device.TryGetFeatureValue(CommonUsages.trackingState,out flags)&&
                (flags&(InputTrackingState.Position|InputTrackingState.Rotation))==(InputTrackingState.Position|InputTrackingState.Rotation);
            pose=device.TryGetFeatureValue(CommonUsages.devicePosition,out position)&&Finite(position)&&pose;
            pose=device.TryGetFeatureValue(CommonUsages.deviceRotation,out rotation)&&Finite(rotation)&&pose;
            var mode=input!=null&&input.running?input.GetTrackingOriginMode():TrackingOriginModeFlags.Unknown;
            bool supported=mode==TrackingOriginModeFlags.Device||mode==TrackingOriginModeFlags.Floor;
            var presence=OpenXRSettings.Instance==null?null:OpenXRSettings.Instance.GetFeature<ViveVerifiedPresenceFeature>();
            bool present=presence==null||!presence.enabled||!presence.CapabilityVerified||OpenXRUtility.IsUserPresent;
            if(presence!=null){if(hasPresenceEpoch&&presence.SessionEpoch!=presenceEpoch&&alignment.Applied)referenceChanged=true;presenceEpoch=presence.SessionEpoch;hasPresenceEpoch=true;}
            pose=pose&&supported&&present&&OpenXRUtility.IsSessionFocused&&display!=null&&display.running&&input!=null&&input.running;
            if(alignment.Applied&&(mode!=alignedMode||!device.Equals(alignedDevice)))referenceChanged=true;
            var basis=presentation.BaseView;
            if(!alignment.Applied&&alignment.TryApply(pose,mode,Time.frameCount,Time.realtimeSinceStartupAsDouble,basis.TrackingOrigin,basis.CameraOffset,position,rotation,
                new Vector3(WorldSpaceExperimentView.BoardPosition.x,WorldSpaceExperimentView.TaskDisplayPosition.y,WorldSpaceExperimentView.CenteredParticipantReference.z)))
            {alignedMode=mode;alignedDevice=device;alignedFrame=Time.frameCount;}
            headReady=pose&&alignment.Applied&&!referenceChanged&&Time.frameCount>alignedFrame;
            basis.PresentationCamera.cullingMask=headReady?visibleMask:0;
            if(headReady)basis.PresentationCamera.transform.SetLocalPositionAndRotation(position,rotation);
        }
        public void StopCheck()
        {
            if(presentation!=null){presentation.ClearLive();presentation.SetGridVisible(false);presentation.BaseView.PresentationCamera.cullingMask=0;}
            headReady=running=false;snapshot=null;stopping=true;if(capture!=null)capture.RequestStop();
            if(!starting)FinishStop();
        }
        void FinishStop()
        {
            Drain();if(capture!=null&&!capture.HasExited)return;
            bool nativeClean=capture==null||capture.CleanupConfirmed;
            bool empty=capture==null||capture.PendingCount==0;if(!empty)return;
            if(capture!=null){capture.Dispose();capture=null;}
            if(!nativeClean)cleanupUncertain=true;
            bool xrClean=StopXr();
            stopping=false;metrics.Reset();hasHeadReference=false;
            if(!CanLeave(starting,true,empty,nativeClean,xrClean)||cleanupUncertain)
            {cleanupUncertain=true;backRequested=false;status="Cleanup could not be confirmed. Close this application before starting another session.";if(quitRequested)Application.Quit();return;}
            status=String.IsNullOrEmpty(failureReason)?"Live check stopped. No files were saved.":failureReason;
            if(quitRequested){Application.Quit();return;}
            if(backRequested){SceneManager.LoadScene("ViveClassroomPreview");return;}
        }
        bool StopXr()
        {
            headReady=false;
            if(presentation!=null){presentation.ClearLive();presentation.BaseView.PresentationCamera.cullingMask=0;}
            if(input!=null)input.trackingOriginUpdated-=ReferenceChanged;
            try
            {
                if(!ownsLoader&&manager!=null&&manager.activeLoader!=null)throw new InvalidOperationException("An external XR loader remains active.");
                if(ownsLoader&&manager!=null){manager.StopSubsystems();manager.DeinitializeLoader();if(manager.activeLoader!=null)throw new InvalidOperationException("XR loader remains active.");}
                ownsLoader=false;manager=null;display=null;input=null;return true;
            }
            catch(Exception){cleanupUncertain=true;return false;}
        }
        void Fail(string message){failureReason=message;status=message;starting=false;StopCheck();if(!cleanupUncertain)status=message;}
        bool WantsToQuit()
        {
            if(!starting&&!running&&!stopping&&capture==null){StopXr();return true;}
            quitRequested=true;StopCheck();return false;
        }
        void OnDestroy(){Application.wantsToQuit-=WantsToQuit;if(capture!=null){capture.RequestStop();capture.Dispose();}StopXr();}
        static bool F(float x){return !Single.IsNaN(x)&&!Single.IsInfinity(x);}
        static bool Finite(Vector3 v){return F(v.x)&&F(v.y)&&F(v.z);}
        static bool Finite(Quaternion v){return F(v.x)&&F(v.y)&&F(v.z)&&F(v.w)&&Mathf.Abs(v.x*v.x+v.y*v.y+v.z*v.z+v.w*v.w-1)<.00001f;}
    }
}
#endif
