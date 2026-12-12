#if STROOP_XR_PREVIEW
using System;
using System.Collections;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace AvatarStroop.Unity
{
    // Independent VIVE development preview. Optional local recording is owned
    // by the bootstrap and consumes the same worker as the eye diagnostic.
    public sealed partial class ViveStroopPreviewRig : MonoBehaviour
    {
        public static string ScopeNotice {get{return ViveStroopDevelopmentBootstrap.ParticipantBuild?
            "Participant recording. The operator assigns an anonymous participant ID and the participant confirms task and eye recording in the headset.":
            ViveStroopRecordingScopePresentation.BuildDesignScope(ViveControlledRecordingBuildPolicy.Available,ViveStroopDevelopmentBootstrap.LegacyRecordingAvailable);}}
        const string StoppedNotice="View and eye client stopped. A configured task may remain paused. Stopping the view does not save or export task results.";
        [SerializeField] Camera previewCamera;
        [SerializeField] Transform trackingOrigin, cameraOffset;
        [SerializeField] Transform gazeMarker;
        [SerializeField] WorldSpaceExperimentView view;
        [SerializeField] ViveStroopDevelopmentBootstrap development;
        XRManagerSettings manager;
        XRDisplaySubsystem display;
        XRInputSubsystem input;
        MonotonicClock clock;
        VivePreviewStartAlignment alignment;
        TrackingOriginModeFlags alignedMode;
        ViveProEyeWorker worker;
        ViveStroopEyePump eyePump;
        ViveProEyeHeadEyeSource source;
        bool starting, running, ownsLoader, referenceChanged, headReady, stopping, restartBlocked, xrCleanupUncertain, quitRequested;
        bool sameReferenceHeadPoseLoss;
        int recordingEyeFrame=-1;
        internal bool CurrentRecordingEyeFrame {get{return recordingEyeFrame==Time.frameCount;}}
        bool rawInstallEyeStopUncertain,rawInstallFailureLatched;
        bool RawInstallFailure {get{return rawInstallFailureLatched||(development!=null&&development.NamedRawInstallFailed);}}
        internal void LatchRawInstallFailure(){rawInstallFailureLatched=true;}
        ViveStartupAlignmentGate startupGate;
        ViveStartupView startupView;
        int wozSharingPromptFrame=-1,participantAvatarFrame=-1;
        ViveRawHoldView rawHoldView;
        bool rawHoldViewUnavailable;
        bool practiceCountdownRenderPending;
        bool blockCelebrationRenderPending;
        readonly VivePracticeCountdown finalCelebrationCountdown=new VivePracticeCountdown(6);
        bool finalCelebrationRenderPending,finalCelebrationStarted,finalCelebrationFinished;
        uint presenceEpoch;
        bool hasPresenceEpoch,hasHeadDevice;
        InputDevice headDevice;
        string headStatus="Waiting for headset tracking.";
        int headDiagnosticFrame=-1;
        public string CurrentHeadDiagnostic
        {get{return headDiagnosticFrame==Time.frameCount?headStatus:"No complete headset readiness check in this frame.";}}
        string startupInputDiagnostic="Controller not configured.";
        bool startupInputReady;
        bool rawCompletionEyeStopRequested;
        bool rawEyeCleanupObserved,rawEyeCleanupSafe;
        bool hasSeenUsableEye;
        readonly VivePreviewMarkerContinuity gazeContinuity=new VivePreviewMarkerContinuity();
        double gazeObservedAt=Double.NaN;
        int alignedFrame, visibleMask=-1,headReadyFrame=-1;
        long headSequence;
        Vector3 rawPosition;
        Quaternion rawRotation;
        string status=StoppedNotice;
        string lastViewFailure;
        internal string LastViewFailure {get{return lastViewFailure;}}
        string lastEyeClientFailure;
        ViveProEyeWorker installationLoggedWorker;
        internal string LastEyeClientFailure {get{return lastEyeClientFailure;}}
        GUIStyle label,button,panel;
        GUISkin ownerSkin;
        Vector2 ownerScroll;

        public void Configure(Camera camera, Transform origin, Transform offset, WorldSpaceExperimentView classroom)
        {
            if(Application.isPlaying)throw new InvalidOperationException("Configure only outside Play Mode.");
            if(camera==null||origin==null||offset==null||classroom==null||classroom.Role!=Actor.Participant||!offset.IsChildOf(origin))
                throw new ArgumentException("A participant view and valid camera origin are required.");
            previewCamera=camera;trackingOrigin=origin;cameraOffset=offset;view=classroom;
            view.SetViveUnconfiguredPreview(status);
            view.SetFaults(new[]{"VIVE input is unavailable. No task has started."});
        }
        public bool ViewRunning {get{return starting||running||stopping;}}
        public string Status {get{return status;}}
        public bool HeadReady {get{return running&&headReady;}}
        // Focus controls interaction and render claims, not whether a real
        // physical head sample exists for the recording stream.
#if UNITY_EDITOR
        internal bool SyntheticRawTrackingForFixture;
        internal bool SyntheticOwnerFocusForFixture;
        bool SyntheticRawTrackingCurrent {get{return SyntheticRawTrackingForFixture&&Application.isBatchMode&&!Application.isPlaying&&
            development!=null&&development.SyntheticRawPumpForFixture&&previewCamera!=null&&previewCamera.isActiveAndEnabled;}}
#endif
        internal bool XrFocused {get{
#if UNITY_EDITOR
            if(SyntheticRawTrackingCurrent)return true;
            if(SyntheticOwnerFocusForFixture&&Application.isBatchMode&&!Application.isPlaying&&worker==null&&
                development!=null&&!development.NamedRawPumpAttached&&previewCamera!=null&&previewCamera.isActiveAndEnabled)return true;
#endif
            return OpenXRUtility.IsSessionFocused;}}
        internal MonotonicClock ActiveViewClock {get{return running&&!stopping?clock:null;}}
        public static Rect OwnerPanelBounds(float width,float height)
        {return new Rect(12,12,Mathf.Max(0,Mathf.Min(1050,width-24)),Mathf.Max(0,height-24));}
        public bool RecordingWorkerReady {get{return running&&headReady&&worker!=null&&eyePump!=null&&worker.Started&&!stopping&&!restartBlocked&&
            development!=null&&development.Configured&&object.ReferenceEquals(clock,development.SharedClock)&&worker.UsesClock(clock);}}
        // Diagnostic/preflight only. This does not authorize the installed
        // worker, issue a recording ticket, or create a writer.
        internal ViveProEyeWorker CurrentRawStartWorker {get{return running&&!stopping&&!restartBlocked?worker:null;}}
        internal ViveProEyeWorker.RecordingStartReadiness? RawStartReadiness
        {get{var active=CurrentRawStartWorker;return active==null?(ViveProEyeWorker.RecordingStartReadiness?)null:active.ReadRecordingStartReadiness();}}
        internal static string DescribeRawStartReadiness(ViveProEyeWorker.RecordingStartReadiness? value)
        {
            string reason=DescribeEyeReadinessReason(value);
            return value.HasValue&&value.Value.Reason!=ViveProEyeWorker.RecordingStartReadinessReason.None?
                reason+" Recording has not started.":reason;
        }
        internal static string DescribeEyeReadinessReason(ViveProEyeWorker.RecordingStartReadiness? value)
        {
            if(value==null)return "Enable eye tracking and wait for the client.";
            switch(value.Value.Reason)
            {
                case ViveProEyeWorker.RecordingStartReadinessReason.None:return "Eye status is stable; current head and controller checks are still required.";
                case ViveProEyeWorker.RecordingStartReadinessReason.CalibrationRequired:return "HTC reports calibration required. Complete eye calibration in the official HTC interface.";
                case ViveProEyeWorker.RecordingStartReadinessReason.CalibrationUnavailable:return "HTC calibration status is unavailable.";
                case ViveProEyeWorker.RecordingStartReadinessReason.DirectionUnavailable:return "Eye direction is invalid. Check headset fit and eye visibility, then wait for stable tracking.";
                case ViveProEyeWorker.RecordingStartReadinessReason.Stabilizing:return "Waiting for 0.5 seconds of continuous valid eye status and fresh distinct eye frames.";
                case ViveProEyeWorker.RecordingStartReadinessReason.Stale:
                case ViveProEyeWorker.RecordingStartReadinessReason.FrameDiscontinuity:return "Eye frames are stale or discontinuous. Waiting for fresh, advancing samples.";
                case ViveProEyeWorker.RecordingStartReadinessReason.LockBusy:return "Waiting for the current eye-client check.";
                case ViveProEyeWorker.RecordingStartReadinessReason.AwaitingObservation:return "Waiting for the first eye observation.";
                case ViveProEyeWorker.RecordingStartReadinessReason.EyeDataUnavailable:return "HTC eye data is unavailable. Check headset fit and eye visibility.";
                case ViveProEyeWorker.RecordingStartReadinessReason.InvalidTime:return "Eye observation timing is invalid. Review diagnostics.";
                case ViveProEyeWorker.RecordingStartReadinessReason.NativeStatusInvalid:return "HTC eye runtime or read status is not ready. Review diagnostics.";
                default:return "Eye client is unavailable.";
            }
        }
        // This supplies only this rig's installed worker to the scene-owned
        // recording host. It neither creates a worker nor starts recording.
        internal bool TryGetNamedRawInstalledWorker(ViveStroopDevelopmentBootstrap requester,out ViveProEyeWorker result)
        {return TryGetRawInstalledWorker(false,requester,out result);}
        internal bool TryGetLegacyRawInstalledWorker(ViveStroopDevelopmentBootstrap requester,out ViveProEyeWorker result)
        {return TryGetRawInstalledWorker(true,requester,out result);}
        bool TryGetRawInstalledWorker(bool legacy,ViveStroopDevelopmentBootstrap requester,out ViveProEyeWorker result)
        {
            result=null;
            if(requester==null||!requester.MatchesRawRecordingKind(legacy)||!requester.RawRecordingDesignAvailable||
                !object.ReferenceEquals(development,requester)||!(requester.FormalEyeRecordingOnly?TaskOnlyRecordingWorkerReady:RecordingWorkerReady)||!worker.UsesInstalledSdkPath)return false;
            result=worker;return true;
        }
        internal ViveStroopRecordingController EnableRecording(ViveDevelopmentParticipant task,IClock taskClock,string directory,bool eyeChoice,bool taskChoice)
        {
            throw new InvalidOperationException("Local VIVE recording is unavailable pending participant authorization and storage review.");
        }
        public void BlockTaskPresentation()
        {
            if(previewCamera!=null)previewCamera.cullingMask=0;
            if((RawInstallFailure||(development!=null&&development.NamedRawPumpAttached))&&view!=null)
            {view.SuppressViveRawStimulus();view.SuppressViveRawPanel();if(development!=null){development.MarkRawPanelHidden();development.ClearRawAutomaticAvatar();}}
        }
        // A per-frame software readiness check only. It is not an assertion
        // about photon delivery or the physical accuracy of head tracking.
        internal bool RawSceneTrackingCurrent()
        {return XrFocused&&RawScenePhysicalTrackingCurrent();}
        bool RawScenePhysicalTrackingCurrent()
        {
#if UNITY_EDITOR
            if(SyntheticRawTrackingCurrent)return true;
#endif
            // Same tracked device, origin, verified presence, running
            // subsystems and real current owner head witness. Focus is a
            // separate interaction/render observation, not device tracking.
            return development!=null&&development.RawRecordingDesignAvailable&&headReady&&
                headReadyFrame==Time.frameCount&&RawHoldPoseCurrent();
        }
        // Typed negative render observation: never recover identity/origin or
        // subsystem changes merely because they also hide the tracked pose.
        internal bool TryHoldRawRenderHeadLoss()
        {
            if(development==null||!development.NamedRawPumpAttached||!running||alignment==null||!alignment.Applied||
                referenceChanged||!hasHeadDevice||GraphicsSettings.currentRenderPipeline!=null||previewCamera==null||!previewCamera.isActiveAndEnabled||
                display==null||!display.running||input==null||!input.running||
                input.GetTrackingOriginMode()!=alignedMode||Time.frameCount<=alignedFrame)return false;
            var current=InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if(!current.isValid||!current.Equals(headDevice))return false;
            var settings=OpenXRSettings.Instance;
            var presence=settings==null?null:settings.GetFeature<ViveVerifiedPresenceFeature>();
            if(presence!=null&&(!hasPresenceEpoch||presence.SessionEpoch!=presenceEpoch||
                presence.enabled&&presence.CapabilityVerified&&!OpenXRUtility.IsUserPresent))return false;
            bool tracked;InputTrackingState flags;
            if(!current.TryGetFeatureValue(CommonUsages.isTracked,out tracked)||
                !current.TryGetFeatureValue(CommonUsages.trackingState,out flags))return false;
            if(tracked&&(flags&(InputTrackingState.Position|InputTrackingState.Rotation))==
                (InputTrackingState.Position|InputTrackingState.Rotation))return false;
            development.HoldRawRenderHeadTracking();return true;
        }
        static bool ValidTrackedHeadPose(InputDevice device)
        {
            bool tracked;InputTrackingState flags;Vector3 position;Quaternion rotation;
            return device.isValid&&device.TryGetFeatureValue(CommonUsages.isTracked,out tracked)&&tracked&&
                device.TryGetFeatureValue(CommonUsages.trackingState,out flags)&&
                (flags&(InputTrackingState.Position|InputTrackingState.Rotation))==(InputTrackingState.Position|InputTrackingState.Rotation)&&
                device.TryGetFeatureValue(CommonUsages.devicePosition,out position)&&Finite(position)&&
                device.TryGetFeatureValue(CommonUsages.deviceRotation,out rotation)&&Finite(rotation)&&
                Mathf.Abs(rotation.x*rotation.x+rotation.y*rotation.y+rotation.z*rotation.z+rotation.w*rotation.w-1)<.000001f;
        }
        internal bool TryRevealRawScene()
        {
            if(!RawSceneTrackingCurrent()||visibleMask==0)return false;
            previewCamera.cullingMask=visibleMask;
            return previewCamera.cullingMask==visibleMask&&RawSceneTrackingCurrent();
        }
        public void ConfigureDevelopment(ViveStroopDevelopmentBootstrap task)
        {if(Application.isPlaying)throw new InvalidOperationException("Author development wiring outside Play Mode.");development=task;}
        public void ConfigureGazeMarker(Transform marker)
        {
            if(Application.isPlaying)throw new InvalidOperationException("Author the gaze marker outside Play Mode.");
            if(marker==null||marker.GetComponent<Renderer>()==null||marker.GetComponent<Collider>()!=null)
                throw new ArgumentException("A collider-free visible marker is required.");
            gazeMarker=marker;HideGazeMarker();
        }
        public Transform GazeMarker {get{return gazeMarker;}}
        void Awake()
        {
            Application.runInBackground=true;
            Application.wantsToQuit+=WantsToQuit;
            if(view!=null)view.SetViveUnconfiguredPreview(status);
        }
        void OnEnable(){Camera.onPreCull+=GuardRawSceneBeforeCull;Camera.onPostRender+=AfterRawHoldCameraRender;}
        void OnDisable()
        {
            autoEyeForView.Suppress();
            HideTrackedWandVisual();
            Camera.onPreCull-=GuardRawSceneBeforeCull;Camera.onPostRender-=AfterRawHoldCameraRender;
            DisposeRawHoldView();HideGazeMarker();gazeContinuity.Reset();
            if(RawInstallFailure){ServiceRawInstallFailure();return;}
            if(development!=null&&development.NamedRawPumpAttached)
            {try{BlockTaskPresentation();}finally{development.FailNamedRawAfterTask();}}
        }
        void GuardRawSceneBeforeCull(Camera camera)
        {
            // Ensure an interrupted prior render cannot leave the neutral layer
            // in a later task or other-camera render pass.
            if(rawHoldView!=null)rawHoldView.EndRender();
            practiceCountdownRenderPending=false;
            blockCelebrationRenderPending=false;
            finalCelebrationRenderPending=false;
            GuardRawTaskBeforeCull(camera);
            RefreshTrackedWandVisual(camera);
            if(camera==null||camera!=previewCamera||camera.cullingMask!=0||rawHoldViewUnavailable||
                !RawInstallFailure&&(development==null||!development.NamedRawPumpAttached&&!development.TransitionVisible)||
                development!=null&&development.RawPresentationBoundaryPending)return;
            try
            {
                if(!RawHoldPoseCurrent())return;
                if(rawHoldView==null)rawHoldView=new ViveRawHoldView(camera);
                bool celebration=development!=null&&development.CompletedTaskThankYouReady;
                bool practice=development!=null&&development.PracticeCountdownVisible&&XrFocused&&!ControllerVisualUnavailable;
                if(practice){rawHoldView.SetPracticeInstruction(development.PracticeResponseInstruction);rawHoldView.SetPracticeExam(development.PracticeIsExam);}
                rawHoldView.SetFormalEyeWait(development!=null&&development.WaitingForFormalEyeActivation);
                // The last questionnaire starts the six-second celebration;
                // file conversion and native cleanup continue independently.
                // Only the isolated, input-free layer is ever revealed here.
                rawHoldView.SetTransition(celebration,finalCelebrationFinished?6:6-finalCelebrationCountdown.RemainingSeconds,
                    practice?development.PracticeCountdownRemaining:Double.NaN);
                bool block=development!=null&&development.BlockCelebrationVisible&&XrFocused;
                if(block)rawHoldView.SetBlockCompletion(development.BlockCelebrationElapsed);
                bool stopped=RawInstallFailure||development!=null&&development.RawSafetyNoticeActive&&!celebration;
                bool shown=rawHoldView.BeginRender(camera,true,stopped,ControllerVisualUnavailable);
                practiceCountdownRenderPending=shown&&!stopped&&practice;blockCelebrationRenderPending=shown&&!stopped&&block;
                finalCelebrationRenderPending=shown&&!stopped&&celebration&&!block&&!finalCelebrationFinished&&XrFocused;
            }
            catch(Exception error) when(!(error is OutOfMemoryException||error is StackOverflowException||error is AccessViolationException))
            {
                DisposeRawHoldView();rawHoldViewUnavailable=true;
                // The neutral overlay is optional; failure must never admit
                // task content or turn a storage fault into a success.
                Debug.LogWarning("VIVE_RAW_HOLD_VIEW_UNAVAILABLE: "+error.GetType().Name);
            }
        }
        void AfterRawHoldCameraRender(Camera camera)
        {
            if(camera!=previewCamera||rawHoldView==null)return;
            if(practiceCountdownRenderPending&&camera.cullingMask==ViveRawHoldView.Mask&&development!=null)
                development.ObservePracticeCountdownRender();
            if(blockCelebrationRenderPending&&camera.cullingMask==ViveRawHoldView.Mask&&development!=null)
                development.ObserveBlockCelebrationRender();
            if(finalCelebrationRenderPending&&camera.cullingMask==ViveRawHoldView.Mask&&XrFocused&&
                development!=null&&development.CompletedTaskThankYouReady)
                ObserveFinalCelebrationRender(Time.realtimeSinceStartupAsDouble,Time.frameCount);
            practiceCountdownRenderPending=false;blockCelebrationRenderPending=false;finalCelebrationRenderPending=false;rawHoldView.EndRender();
        }
        // Timing only; the camera callback above supplies the current render
        // and completed-task checks. Finishing is latched until view cleanup.
        void ObserveFinalCelebrationRender(double now,int frame)
        {
            if(finalCelebrationFinished)return;
            if(!finalCelebrationStarted)
            {
                finalCelebrationStarted=true;
                Debug.Log("VIVE_FINAL_CELEBRATION_STARTED: required_rendered_seconds=6; task_completed=True; recording_result=separate; frame="+frame);
            }
            finalCelebrationCountdown.ObserveRendered(now,frame);
            finalCelebrationFinished=finalCelebrationCountdown.RemainingSeconds<=1e-9;
            if(finalCelebrationFinished)
                Debug.Log("VIVE_FINAL_CELEBRATION_COMPLETED: rendered_seconds=6; presentation=thank_you; recording_result=separate; frame="+frame);
        }
        void DisposeRawHoldView()
        {
            if(rawHoldView!=null){rawHoldView.Dispose();rawHoldView=null;}
            finalCelebrationCountdown.Reset();finalCelebrationStarted=false;finalCelebrationFinished=false;finalCelebrationRenderPending=false;
        }
        bool RawHoldPoseCurrent()
        {
#if UNITY_EDITOR
            if(SyntheticRawTrackingCurrent)return true;
#endif
            // A live render callback can also occur while the session is
            // visible but unfocused. Optional instructions don't establish
            // visual delivery, task readiness, eye coverage or input focus.
            if(!running||alignment==null||!alignment.Applied||referenceChanged||!hasHeadDevice||
                GraphicsSettings.currentRenderPipeline!=null||display==null||!display.running||input==null||!input.running||
                input.GetTrackingOriginMode()!=alignedMode||previewCamera==null||!previewCamera.isActiveAndEnabled)return false;
            var settings=OpenXRSettings.Instance;
            var presence=settings==null?null:settings.GetFeature<ViveVerifiedPresenceFeature>();
            if(presence!=null&&(!hasPresenceEpoch||presence.SessionEpoch!=presenceEpoch||
                presence.enabled&&presence.CapabilityVerified&&!OpenXRUtility.IsUserPresent))return false;
            var device=InputDevices.GetDeviceAtXRNode(XRNode.Head);
            return device.Equals(headDevice)&&ValidTrackedHeadPose(device);
        }
        void GuardRawTaskBeforeCull(Camera camera)
        {
            GuardRawTaskBeforeCullGuarded(camera);
        }
        void GuardRawTaskBeforeCullGuarded(Camera camera)
        {
            // Any camera can render the shared marker; do not allow another
            // camera to draw it after the observation has expired.
            try{if(!GazeStillCurrent())HideGazeMarker();}catch(Exception){HideGazeMarker();}
            if(development==null||!development.NamedRawPumpAttached)return;
            try
            {
                // A second scene camera must not render an unverified raw
                // trial. Mask the mesh globally and end this interval first.
                if(camera!=previewCamera)
                {
                    if(ViveRawPanelPolicy.RejectOtherCamera(true,development.RawRecordingDesignAvailable,false,
                        development.NamedRawTrialActive,development.NamedRawPanelExposed))
                    {BlockTaskPresentation();development.NoteRawFirstFault("raw_precull_other_camera");development.FailNamedRawAfterTask();}
                    return;
                }
                if(development.HoldFormalEyeActivation())return;
                // Update deliberately masks the task on focus/tracking holds
                // and while a first capture gate is busy. A camera rendering
                // no task layers and holding no render evidence cannot show
                // a trial; don't convert that safe hold into a false fault.
                if(camera!=null&&camera.cullingMask==0&&!development.RawPresentationBoundaryPending)return;
                if(!RawScenePhysicalTrackingCurrent())
                {if(TryHoldRawRenderHeadLoss()){BlockTaskPresentation();return;}
                    string fault=camera!=null&&camera.cullingMask==0?
                    "raw_precull_masked_pending_tracking_invalid":"raw_precull_visible_tracking_invalid";
                    BlockTaskPresentation();development.NoteRawFirstFault(fault);development.FailNamedRawAfterTask();return;}
                if(!development.VerifyNamedRawDisplayAuthority())
                {BlockTaskPresentation();development.NoteRawFirstFault("raw_precull_task_or_avatar_changed");development.FailNamedRawAfterTask();return;}
                if(!XrFocused)
                {
                    // Mask before any render. An ordinary OpenXR focus exit
                    // between Update and cull must not revoke healthy I/O.
                    BlockTaskPresentation();
                    if(development.PrepareRawFocusBoundary(false))SetStatus(development.RawFocusHoldStatus);
                    return;
                }
                if(development.NamedRawTrialActive&&!development.RawAutomaticAvatarCurrent(camera))
                {BlockTaskPresentation();development.NoteRawFirstFault("raw_precull_task_or_avatar_changed");development.FailNamedRawAfterTask();}
            }
            catch(Exception)
            {
                try{if(previewCamera!=null)previewCamera.cullingMask=0;}catch(Exception){}
                development.NoteRawFirstFault("raw_precull_exception");development.FailNamedRawAfterTask();
            }
        }
        void OnGUI()
        {
            if (development != null && development.PilotSelected)
            {
                using (var frame = new PilotDesktop.Canvas(Screen.width, Screen.height))
                    development.DrawPilotConsole();
                return;
            }
            using(var desktop=ViveOwnerDesktopLayout.Begin())
                DrawOwnerDesktop(desktop.Width,desktop.Height);
        }
        internal void DrawOwnerDesktop(float width,float height)
        {
            var previousSkin=GUI.skin;var previousColor=GUI.color;
            EnsureOwnerStyles();GUI.skin=ownerSkin;
            // IMGUI overlays the desktop mirror only. A fully opaque background
            // prevents classroom TextMesh geometry from leaking through the UI;
            // it does not change headset camera visibility or stimulus gates.
            GUI.color=new Color(.055f,.07f,.09f,1);
            GUI.DrawTexture(new Rect(0,0,width,height),Texture2D.whiteTexture);
            GUI.color=Color.white;
            var bounds=OwnerPanelBounds(width,height);
            float contentWidth=Mathf.Max(80,bounds.width-panel.padding.horizontal-ownerSkin.verticalScrollbar.fixedWidth-12);
            using(var content=ViveOwnerDesktopLayout.BeginContent(contentWidth))
            {
            GUILayout.BeginArea(bounds,panel);
            ownerScroll.x=0;
            ownerScroll=GUILayout.BeginScrollView(ownerScroll,false,true,GUIStyle.none,ownerSkin.verticalScrollbar);
            GUILayout.BeginVertical(GUILayout.Width(contentWidth),GUILayout.ExpandWidth(false));
            if(ViveControlledRecordingBuildPolicy.Available&&!ViewRunning&&worker==null&&!quitRequested&&
                development!=null&&!development.Configured&&!development.RecordingBlocked)
            {
                if(GUILayout.Button("Researcher eye diagnostics (3 x 3 grid)",button,GUILayout.Height(44)))
                    UnityEngine.SceneManagement.SceneManager.LoadScene(ViveStudyEyeDiagnosticsController.SceneName);
                GUILayout.Label("Live gaze and target check before task setup. No experiment or eye file is started.",label);
                if(GUILayout.Button("Fixed-target eye validation",button,GUILayout.Height(44)))
                    UnityEngine.SceneManagement.SceneManager.LoadScene(ViveGazeValidationController.SceneName);
                GUILayout.Label("Separate gaze accuracy check with local CSV output. Start before configuring a task.",label);
                GUILayout.Space(10);
            }
            if(development!=null)development.DrawOwnerControls();
            else
            {
                GUILayout.Label("PARTICIPANT  |  Setup",label);
                GUILayout.Label("The classroom task is not configured.",label);
            }
            GUILayout.EndVertical();GUILayout.EndScrollView();
            ViveOwnerDesktopLayout.Observe("desktop-scroll",GUILayoutUtility.GetLastRect());
            GUILayout.Space(10);
            if(development!=null)development.DrawOwnerSafetyControls();
            if(GUILayout.Button("Close application",button,GUILayout.Height(40)))RequestQuit();
            ViveOwnerDesktopLayout.Observe("desktop-close",GUILayoutUtility.GetLastRect());
            GUILayout.EndArea();
            }
            GUI.skin=previousSkin;GUI.color=previousColor;
        }
        void EnsureOwnerStyles()
        {
            if(ownerSkin!=null)return;
            ownerSkin=Instantiate(GUI.skin);
            ownerSkin.label.fontSize=17;ownerSkin.label.wordWrap=true;
            ownerSkin.label.normal.textColor=new Color(.92f,.94f,.97f,1);
            ownerSkin.button.fontSize=17;ownerSkin.button.wordWrap=true;
            ownerSkin.button.padding=new RectOffset(12,12,10,10);
            ownerSkin.textField.fontSize=17;ownerSkin.textField.padding=new RectOffset(8,8,8,8);
            ownerSkin.toggle.fontSize=17;ownerSkin.toggle.wordWrap=true;
            ownerSkin.toggle.padding=new RectOffset(24,8,8,8);
            label=new GUIStyle(ownerSkin.label){fontSize=18,wordWrap=true};
            button=new GUIStyle(ownerSkin.button){fontSize=17,wordWrap=true};
            panel=new GUIStyle(){padding=new RectOffset(20,20,18,18)};
        }
        // Explicit classroom start arms eye diagnostics, not task or file
        // recording. Manual retry/stop remain owner controls.
        public void DrawSessionViewControls()
        {
            EnsureOwnerStyles();
            GUILayout.Space(6);
            GUILayout.Label("Headset and eye tracking",label);
            GUILayout.Label(stopping?"Stopping headset view...":starting?"Starting headset view...":
                !running?"Headset view is off.":!headReady?"Put on the headset and follow its prompt.":!XrFocused?"Physical head pose ready. XR focus unavailable; task interaction is held.":
                worker==null?(AutoEyeStartPending?"Headset ready. Input starts automatically.":"Headset ready. Eye tracking is off."):
                TrainingEyeSourceDormant?"Headset ready. Eye tracking is off during Tutorial and Exam.":worker.EyeClientFailed?
                "Headset ready. Eye client unavailable; the task can continue and missing eye data is marked.":worker.Starting?
                "Headset ready. Eye client is starting; the task does not wait for gaze.":"Headset ready. Eye tracking client is on.");
            if(development!=null&&development.FormalEyeRecordingOnly&&!TrainingEyeSourceDormant&&worker!=null&&!worker.EyeClientFailed)
            {
                var eye=RawStartReadiness;
                if(!eye.HasValue||!eye.Value.Ready)GUILayout.Label("Eye data quality: "+DescribeEyeReadinessReason(eye)+" Task may continue; unavailable gaze is marked in the data.",label);
            }
            if(running&&(!headReady||!XrFocused))GUILayout.Label(CurrentHeadDiagnostic,label);
            if(!String.IsNullOrEmpty(lastEyeClientFailure))GUILayout.Label("Last eye-client failure: "+lastEyeClientFailure,label);
            bool previousEnabled=GUI.enabled;
            bool stacked=ViveOwnerDesktopLayout.StackActions;
            if(stacked)GUILayout.BeginVertical();else GUILayout.BeginHorizontal();
            GUI.enabled=previousEnabled&&!starting&&!running&&!stopping&&!xrCleanupUncertain&&!quitRequested&&(development==null||(!development.RecordingBlocked&&!development.SessionDirectoryPreparationPending));
            if(GUILayout.Button("Start classroom view",button,GUILayout.Height(45)))BeginView();
            GUI.enabled=previousEnabled&&(starting||running);
            if(GUILayout.Button("Stop view",button,GUILayout.Height(45)))StopView();
            if(stacked)GUILayout.EndVertical();else GUILayout.EndHorizontal();
            if(stacked)GUILayout.BeginVertical();else GUILayout.BeginHorizontal();
            GUI.enabled=previousEnabled&&!AutoEyeStartPending&&EyeDiagnosticStartAllowed(false);
            if(GUILayout.Button("Enable eye tracking",button,GUILayout.Height(45)))BeginEye();
            GUI.enabled=previousEnabled&&!TrainingEyeSourceDormant&&(worker!=null||AutoEyeStartPending)&&!stopping&&(development==null||!development.NamedRawCompletionActive);
            if(GUILayout.Button("Stop eye tracking",button,GUILayout.Height(45)))StopEye();
            if(stacked)GUILayout.EndVertical();else GUILayout.EndHorizontal();GUI.enabled=previousEnabled;
            if(!String.IsNullOrEmpty(lastViewFailure))GUILayout.Label(lastViewFailure,label);
            if((xrCleanupUncertain||restartBlocked||RawInstallFailure||(!ViewRunning&&status!=StoppedNotice))&&status!=lastViewFailure)GUILayout.Label(status,label);
            GUILayout.Space(8);
        }
        public void BeginView()
        {
            if(development!=null&&development.SessionDirectoryPreparationPending)
            {SetStatus("Wait for the new session folder to finish preparing, then start the classroom view.");return;}
            if(starting||running||stopping||xrCleanupUncertain||quitRequested||(development!=null&&development.RecordingBlocked))return;
            if(!VivePreviewLaunchPlan.IsExpectedChildEnvironment(Environment.GetEnvironmentVariable(VivePreviewLaunchPlan.MarkerVariable),
                Environment.GetEnvironmentVariable(VivePreviewLaunchPlan.RuntimeVariable)))
            {SetStatus("SteamVR was not prepared for this process. Open the outer VIVE preview launcher.");return;}
            if(previewCamera==null||trackingOrigin==null||cameraOffset==null||view==null)
            {SetStatus("Classroom scene references are incomplete. XR was not started.");return;}
            // A new explicit start is the only point that clears the prior
            // failure. Ordinary stop/cleanup must keep the first cause visible.
            lastViewFailure=null;
            try
            {
                string manifest=Environment.GetEnvironmentVariable(VivePreviewLaunchPlan.RuntimeVariable);
                string runtimeRoot=System.IO.Path.GetDirectoryName(manifest);
                Debug.Log("VIVE_RUNTIME_SELECTION: manifest="+manifest+
                    "; vrclient="+System.IO.Path.Combine(runtimeRoot,"bin","vrclient_x64.dll")+
                    "; controller_model_library="+System.IO.Path.Combine(runtimeRoot,"bin","win64","openvr_api.dll"));
                if(development!=null){development.BeforeViewStart();development.PrepareInputBeforeXr();}
            }
            catch(Exception error){RememberViewFailure("VIVE input setup failed: "+error.GetType().Name,error);SetStatus(lastViewFailure);return;}
            autoEyeForView.BeginExplicitView();
            if(restartBlocked)autoEyeForView.Suppress();
            starting=true;visibleMask=previewCamera.cullingMask&~ViveRawHoldView.Mask;previewCamera.cullingMask=0;
            SetStatus("Starting the SteamVR classroom. Eye diagnostics will start after the headset is ready; recording is separate.");
            StartCoroutine(InitializeView());
        }
        IEnumerator InitializeView()
        {
            manager=XRGeneralSettings.Instance==null?null:XRGeneralSettings.Instance.Manager;
            if(manager==null||manager.activeLoader!=null){Fail("Expected an uninitialized OpenXR loader.");yield break;}
            ownsLoader=true;
            IEnumerator operation;
            try{operation=manager.InitializeLoader();}catch(Exception e){Fail("OpenXR startup failed: "+e.GetType().Name,e);yield break;}
            while(true)
            {
                bool more;object current=null;
                try{more=operation.MoveNext();if(more)current=operation.Current;}catch(Exception e){Fail("OpenXR startup failed: "+e.GetType().Name,e);yield break;}
                if(!more)break;yield return current;
            }
            try
            {
                if(manager.activeLoader==null||String.IsNullOrEmpty(OpenXRRuntime.name)||!OpenXRRuntime.name.StartsWith("SteamVR",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("SteamVR OpenXR is unavailable or unexpected.");
                display=manager.activeLoader.GetLoadedSubsystem<XRDisplaySubsystem>();input=manager.activeLoader.GetLoadedSubsystem<XRInputSubsystem>();
                if(display==null||input==null)throw new InvalidOperationException("OpenXR display/input is unavailable.");
                manager.StartSubsystems();alignment=new VivePreviewStartAlignment();startupGate=new ViveStartupAlignmentGate();
                if(startupView!=null)startupView.Dispose();startupView=new ViveStartupView(previewCamera);
                hasPresenceEpoch=false;hasHeadDevice=false;referenceChanged=false;headReady=false;alignedFrame=-1;
                input.trackingOriginUpdated+=OnTrackingOriginUpdated;
                trackingOrigin.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
                cameraOffset.localPosition=Vector3.zero;cameraOffset.localRotation=Quaternion.identity;
                previewCamera.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                clock=development!=null&&(development.Configured||development.PilotSelected)?development.SharedClock:
                    new MonotonicClock("vive-classroom-view-"+Guid.NewGuid().ToString("N"));
                if(clock==null)throw new InvalidOperationException("Configured task clock is unavailable.");
                headSequence=0;
                starting=false;running=true;SetStatus(AutoEyeStartPending?
                    "Put on the headset and follow the startup prompt. Head and controller input will start automatically.":
                    "Put on the headset and follow the startup prompt. Eye diagnostics are off.");
            }
            catch(Exception e){Fail("Classroom view unavailable: "+e.GetType().Name,e);}
        }
        void BeginEye()
        {
            if(!EyeDiagnosticStartAllowed(false))return;
            autoEyeForView.Suppress();
            StartEyeDiagnostic();
        }
        void StartEyeDiagnostic()
        {
            lastEyeClientFailure=null;
            try
            {
                string epoch=Guid.NewGuid().ToString("N");
                hasSeenUsableEye=false;
                HideGazeMarker();gazeContinuity.Reset();
                worker=ViveProEyeWorker.CreateInstalled(clock,ReadHead);
                taskOnlyEyeSource=development!=null&&development.DeferEyeForCurrentView;formalEyeWarmupRequested=false;
                if(!(taskOnlyEyeSource?worker.StartTaskOnly():worker.Start())){RetainEyeClientFailure(worker.Diagnostic);throw new InvalidOperationException("Input worker could not start.");}
                eyePump=new ViveStroopEyePump(worker);
                source=new ViveProEyeHeadEyeSource("vive-classroom-preview-"+epoch,0,0,"vive-pro-eye/operator/classroom-diagnostic-"+epoch,
                    clock,eyePump,new ViveProEyeRehearsalCoordinates());
                SetStatus(taskOnlyEyeSource?"Head and controller input ready. Eye tracking is off during Tutorial and Exam.":
                    "Eye diagnostic starting. This does not start task or eye recording.");
            }
            catch(Exception e){RememberViewFailure("Eye diagnostic unavailable: "+e.GetType().Name,e);StopEye();SetStatus(lastViewFailure);}
        }
        ViveHeadFrame ReadHead()
        {
            headDiagnosticFrame=-1;sameReferenceHeadPoseLoss=false;
            var device=InputDevices.GetDeviceAtXRNode(XRNode.Head);bool tracked=false;InputTrackingState flags=InputTrackingState.None;
            if(device.isValid)
            {
                if(hasHeadDevice&&!device.Equals(headDevice))
                {if(alignment.Applied)referenceChanged=true;else{startupGate.Reset();alignment.ResetPending();}}
                headDevice=device;hasHeadDevice=true;
            }
            bool gotPosition=device.TryGetFeatureValue(CommonUsages.devicePosition,out rawPosition);
            bool gotRotation=device.TryGetFeatureValue(CommonUsages.deviceRotation,out rawRotation);
            device.TryGetFeatureValue(CommonUsages.isTracked,out tracked);device.TryGetFeatureValue(CommonUsages.trackingState,out flags);
            bool validRotation=gotRotation&&Finite(rawRotation)&&Mathf.Abs(rawRotation.x*rawRotation.x+rawRotation.y*rawRotation.y+rawRotation.z*rawRotation.z+rawRotation.w*rawRotation.w-1)<.000001f;
            bool subsystems=display!=null&&display.running&&input!=null&&input.running;
            bool focused=OpenXRUtility.IsSessionFocused;
            var mode=input!=null&&input.running?input.GetTrackingOriginMode():TrackingOriginModeFlags.Unknown;
            bool supported=mode==TrackingOriginModeFlags.Device||mode==TrackingOriginModeFlags.Floor;
            bool pose=subsystems&&device.isValid&&tracked&&gotPosition&&Finite(rawPosition)&&validRotation&&
                (flags&(InputTrackingState.Position|InputTrackingState.Rotation))==(InputTrackingState.Position|InputTrackingState.Rotation);
            var presence=OpenXRSettings.Instance==null?null:OpenXRSettings.Instance.GetFeature<ViveVerifiedPresenceFeature>();
            bool capable=presence!=null&&presence.enabled&&presence.CapabilityVerified;
            bool present=capable&&OpenXRUtility.IsUserPresent;
            if(presence!=null)
            {
                if(hasPresenceEpoch&&presenceEpoch!=presence.SessionEpoch)
                {if(alignment.Applied)referenceChanged=true;else{startupGate.Reset();alignment.ResetPending();}}
                presenceEpoch=presence.SessionEpoch;hasPresenceEpoch=true;
            }
            if(alignment.Applied&&supported&&mode!=alignedMode)referenceChanged=true;
            if(!alignment.Applied)
            {
                var controls=development==null?null:development.ReadStartupAlignmentInput(pose&&supported&&focused);
                startupInputReady=controls!=null&&controls.DeviceReady;
                startupInputDiagnostic=controls==null?"VIVE controller input is not configured.":controls.Diagnostic;
                bool eligible=startupGate.Observe(Time.frameCount,subsystems,pose&&supported&&focused,capable,present,
                    startupView!=null&&startupView.WasRenderedBefore(Time.frameCount),controls!=null&&controls.DeviceReady,
                    controls!=null&&controls.DeviceChanged,controls!=null&&controls.TriggerHeld,
                    controls!=null&&controls.Trackpad.Pressed,controls!=null&&controls.MenuHeld);
                Vector3 board=view.TaskWorldPosition;
                Vector3 target=new Vector3(board.x,board.y,WorldSpaceExperimentView.CenteredParticipantReference.z);
                if(alignment.TryApply(eligible,mode,Time.frameCount,Time.realtimeSinceStartupAsDouble,
                    trackingOrigin,cameraOffset,rawPosition,rawRotation,target))
                {alignedMode=mode;alignedFrame=Time.frameCount;PlacePilotOperator();}
            }
            headReady=pose&&alignment.Applied&&!referenceChanged&&mode==alignedMode&&Time.frameCount>alignedFrame&&(!capable||present);
            headReadyFrame=headReady?Time.frameCount:-1;
            sameReferenceHeadPoseLoss=!headReady&&subsystems&&device.isValid&&hasHeadDevice&&device.Equals(headDevice)&&
                alignment.Applied&&!referenceChanged&&supported&&mode==alignedMode&&Time.frameCount>alignedFrame&&
                (!capable||present)&&(!tracked||(flags&(InputTrackingState.Position|InputTrackingState.Rotation))!=
                    (InputTrackingState.Position|InputTrackingState.Rotation));
            if(pose)previewCamera.transform.SetLocalPositionAndRotation(rawPosition,rawRotation);
            ApplyTrackedMask(headReady);
            if(!subsystems)headStatus="Waiting for OpenXR display and input.";
            else if(!focused)headStatus="XR focus unavailable. Physical pose is checked separately; task interaction is held. Close the SteamVR dashboard to restore interaction.";
            else if(!device.isValid)headStatus="Headset input device is unavailable.";
            else if(!tracked)headStatus="Headset tracking is unavailable. Check visibility to the base stations.";
            else if((flags&(InputTrackingState.Position|InputTrackingState.Rotation))!=(InputTrackingState.Position|InputTrackingState.Rotation))headStatus="Headset position or rotation is not tracked.";
            else if(!gotPosition||!Finite(rawPosition))headStatus="Headset position sample is invalid.";
            else if(!validRotation)headStatus="Headset rotation sample is invalid.";
            else if(!supported)headStatus="Unsupported tracking origin: "+mode+". View remains hidden.";
            else if(referenceChanged)headStatus="Tracking reference changed after placement. Stop view and start it again while the task is safely paused.";
            else if(capable&&!present)headStatus="Headset is not worn. Put it on to continue.";
            else if(alignment.HeightRejected)headStatus="Tracking reference needs an excessive vertical shift. Stop view and check room setup.";
            else if(headReady)headStatus="Head view ready. Eye capture is off.";
            else if(alignment.Applied)headStatus="Initial view placed. Preparing the next tracked frame.";
            else if(startupGate.AutomaticWearVerified||startupGate.ManualConfirmed)headStatus="Look naturally forward and hold still briefly. Preparing the view once.";
            else if(development==null||!development.StartupControllerConfigured)headStatus="Configure the session on the desktop, then restart the headset view.";
            else if(!startupInputReady)headStatus="Startup controller is not ready: "+startupInputDiagnostic;
            else headStatus="In the headset: release all controls, then press the trigger once to confirm you are wearing it.";
            headDiagnosticFrame=Time.frameCount;
            if(startupView!=null)
            {
                if(alignment.Applied&&development!=null&&development.ShowWozAvatarChoice(startupView,headReady&&focused))
                    wozSharingPromptFrame=Time.frameCount;
                else if(alignment.Applied)startupView.Hide();
                else
                {
                    string prompt=startupGate.KnownAbsent?"Put on the headset.":
                        alignment.HeightRejected?"View preparation paused.\nCheck the desktop status.":
                        startupGate.AutomaticWearVerified||startupGate.ManualConfirmed?"Look naturally forward.\nHold still briefly.\nPreparing your view...":
                        development==null||!development.StartupControllerConfigured?"Configure the session on the desktop,\nthen restart the view.":
                        !startupInputReady?"Controller unavailable.\nConnect exactly one VIVE controller.\nCheck controller status on the desktop.":
                        "Wearing the headset?\nRelease all controls, then press TRIGGER.\nLook naturally forward and hold still.";
                    startupView.Show(pose&&supported,prompt);
                }
            }
            return new ViveHeadFrame(headSequence++,clock.Now,device.isValid,headReady,new Rotation(rawRotation.x,rawRotation.y,rawRotation.z,rawRotation.w));
        }
        // Kept separate from XR sampling so Editor-only synthetic fixtures can
        // validate the actual camera gate without claiming a tracked headset.
        internal void ApplyTrackedMask(bool trackedHeadReady)
        {
            // No raw trial-open receipt producer exists yet. A task view can
            // activate the stimulus independently of PresentationAvailable,
            // so keep the physical camera masked for every raw-attached frame.
            bool rawOpenUnproven=development!=null&&development.NamedRawPumpAttached;
            if(rawOpenUnproven&&view!=null)view.SuppressViveRawStimulus();
            previewCamera.cullingMask=trackedHeadReady&&XrFocused&&!rawOpenUnproven&&(development==null||!development.PresentationBlocked)?visibleMask:0;
        }
        int rawBusyFrames;
        double rawBusySince=-1;
        internal void NoteBusyPreparationPanel(){HoldRawBusy();}
        internal void NotePreparationPanelRetry()
        {
            if(HoldRawBusy())SetStatus("Refreshing the initial recording snapshot. No practice trial has started.");
        }
        internal void CompletePreparationPanel(){rawBusyFrames=0;rawBusySince=-1;}
        bool HoldRawBusy()
        {
            // Native readiness can change between the explicit block start
            // and persistence activation. No formal frame or countdown
            // witness is admitted until the same run opens its eye queues.
            if(development.WaitingForFormalEyeActivation)
            {
                BlockTaskPresentation();
                SetStatus("Opening the formal recording window. Eye availability is recorded separately.");
                return true;
            }
            double now=Time.realtimeSinceStartupAsDouble;
            if(rawBusySince<0)rawBusySince=now;
            if(!development.CanWaitForNamedRawBaseline)
            {development.NoteRawFirstFault("task_authority_unavailable");development.FailNamedRawBeforeFrame();BlockTaskPresentation();return false;}
            if(++rawBusyFrames>120||now-rawBusySince>=2.0)
            {
                development.NoteRawFirstFault(development.CanWaitForNamedRawBaseline?"startup_busy_timeout":"active_busy_interval_unknown");
                development.FailNamedRawBeforeFrame();return false;
            }
            BlockTaskPresentation();
            SetStatus("Recording attached; waiting briefly for the initial capture gate. No trial input was processed.");return true;
        }
        void Update()
        {
            if(development!=null&&development.PilotSelected){UpdatePilotRig();return;}
            if(worker!=null&&worker!=installationLoggedWorker)
            {
                string installation=worker.InstallationDiagnostic;
                if(!String.IsNullOrEmpty(installation))
                {installationLoggedWorker=worker;Debug.Log("VIVE_EYE_CLIENT_INSTALLATION: "+installation);}
            }
            if(development!=null&&development.PollExplicitDesktopWithdrawal())
            {BlockTaskPresentation();SetStatus("Explicit withdrawal requested; recording and native cleanup may still be pending.");return;}
            var owner=development;bool busy;
            if(owner!=null&&!owner.EnterRawPreparationAuthority(out busy))
            {
                if(busy)HoldRawBusy();
                return;
            }
            try
            {
                // Recorded task/head authority is an exact revocable snapshot,
                // not ownership of the eye publication lock. Optional eye lock
                // contention is recorded separately and never pauses a trial.
                UpdateRecordingFrame();
                if(owner!=null&&participantAvatarFrame!=Time.frameCount&&owner.LiveParticipantAvatarEnabled)
                    owner.UpdateParticipantAvatar(null,Quaternion.identity,clock,false);
            }
            finally
            {
                if(owner!=null)owner.ExitRawPreparationAuthority();
            }
        }
        void UpdateRecordingFrame()
        {
            // No previous-frame marker may survive a skipped/blocked update.
            HideGazeMarker();recordingEyeFrame=-1;
            // A partially initialized recorder cannot fall back to an
            // unrecorded task. Keep the scene masked and request worker stop
            // without waiting; the native outcome remains unconfirmed.
            if(RawInstallFailure)
            {
                ServiceRawInstallFailure();
                SetStatus("Recording startup failed; task is blocked and cleanup is unconfirmed."+RawEyeCleanupStatus);
                return;
            }
            // Before any new input, a missing prior-frame callback is a lost
            // presentation interval. Cancel rather than leave P held.
            if(development!=null&&development.NamedRawPumpAttached&&!development.PrepareRawFocusBoundary(XrFocused))
            {BlockTaskPresentation();SetStatus("Focus-boundary reservation was inconsistent; recording safety is pending.");return;}
            if(development!=null&&development.ServicePendingRawRenderHeadTracking())
            {BlockTaskPresentation();SetStatus(development.RawTrackingHoldNotice);return;}
            if(development!=null&&development.ExpirePendingRawPresentation())
            {BlockTaskPresentation();SetStatus("Render callback did not complete in its frame; task safety is pending.");return;}
            // Completion is not a recording fault. Keep presentation masked,
            // stop ordinary polling and let the owner observe the asynchronous
            // drain without waiting for native I/O or accepting new task input.
            if(development!=null&&development.NamedRawCompletionActive)
            {
                try
                {
                    BlockTaskPresentation();
                    RefreshTerminalCameraPose();
                    bool finishing=development.PollNamedRawCompletion();
                    if(finishing&&development.NamedRawCompletionEyeMayStop&&!rawCompletionEyeStopRequested)
                        rawCompletionEyeStopRequested=TryStopEyeForRawSafety();
                    ObserveRawEyeCleanup();
                    SetStatus((finishing?"Task ended; recording I/O may still be pending.":
                        "Recording safety is active; task stop and I/O may remain unconfirmed.")+RawEyeCleanupStatus);
                }
                catch(Exception)
                {
                    // Do not retry a task mutation or claim a confirmed stop.
                    // The existing safety path attempts revocation and leaves
                    // any in-flight I/O and task interval unknown.
                    try{development.FailNamedRawAfterTask();}catch(Exception){}
                    try{if(previewCamera!=null)previewCamera.cullingMask=0;}catch(Exception){}
                    status="Completion safety is unconfirmed; recording tail and eye cleanup are unknown.";
                }
                return;
            }
            // Until raw trial-open receipts exist, hide any stale stimulus even
            // when a fault/worker-status branch returns before head polling.
            if(development!=null&&development.NamedRawPumpAttached)
            {try{development.BindRawEyeAoiClock();}finally{BlockTaskPresentation();}}
            // This branch precedes FinishStop and all ordinary input or
            // worker polling. A contested task/worker lock must not block the
            // immediate camera mask or the next safety attempt.
            if(development!=null&&development.NamedRawPumpAttached&&development.RecordingBlocked)
            {
                if(previewCamera!=null)previewCamera.cullingMask=0;
                RefreshTerminalCameraPose();
                development.PollRecordingBlockedSafety();
                ObserveRawEyeCleanup();
                SetStatus("Recording stopped; task safety may be pending. Presentation remains blocked."+RawEyeCleanupStatus);return;
            }
            if(development!=null&&development.NamedRawPumpAttached)
            {
                var run=worker==null||stopping||eyePump==null?ViveProEyeWorker.RecordingRunRead.Unavailable:
                    development.ReadRawWorkerRun(worker);
                if(run==ViveProEyeWorker.RecordingRunRead.Busy){HoldRawBusy();return;}
                if(run!=ViveProEyeWorker.RecordingRunRead.Ready)
                {
                    if(previewCamera!=null)previewCamera.cullingMask=0;
                    development.NoteRawFirstFault("eye_worker_run_unavailable");
                    development.FailNamedRawBeforeFrame();
                    SetStatus("Eye input unavailable; recording and task safety are stopped or pending.");return;
                }
                // Preserve ordered status records when available. A busy eye
                // publication lock does not revoke fresh task/head authority;
                // the optional observation is explicitly marked SnapshotBusy.
                ServiceFormalEyeWarmup();
                var preparation=development.PrepareNamedRawStatus();
                if(preparation!=ViveNamedRawRecordingPump.Preparation.Ready&&preparation!=ViveNamedRawRecordingPump.Preparation.Busy)
                {
                    if(previewCamera!=null)previewCamera.cullingMask=0;
                    if(preparation==ViveNamedRawRecordingPump.Preparation.WaitingBaseline&&
                        (development.CanWaitForNamedRawBaseline||development.WaitingForFormalEyeActivation))
                    {
                        if(view!=null)view.SetPresentationAvailable(false);
                        SetStatus(development.WaitingForFormalEyeActivation?
                            "Opening the formal recording window. The countdown has not started yet.":
                            "Waiting for initial recording status; no task input is processed.");
                    }
                    else
                    {development.NoteRawFirstFault("rig_eye_status_unavailable_"+preparation);development.FailNamedRawBeforeFrame();SetStatus("Eye status unavailable; task safety is stopped or pending.");}
                    return;
                }
            }
            FinishStop();
            if(quitRequested&&!starting&&!running&&!stopping&&worker==null){Application.Quit();return;}
            if(!running)return;
            try
            {
                if(development!=null&&development.RecordingBlocked)
                {
                    development.ObservePracticeFrame(null);
                    previewCamera.cullingMask=0;
                    RefreshTerminalCameraPose();
                    // Keep the camera culled and drain pending safety work.
                    // No controller or eye input is polled in this blocked path.
                    development.PollRecordingBlockedSafety();
                    previewCamera.cullingMask=0;
                    SetStatus("Recording stopped or faulted. Task presentation and restart are blocked; review the owner controls.");return;
                }
                if(worker==null)
                {
                    ReadHead();
                    if(wozSharingPromptFrame==Time.frameCount)return;
                    bool attemptedAutomaticEye=TryStartAutomaticEyeDiagnostic();
                    if(development!=null){development.Poll(headReady);development.ObservePracticeFrame(null);}
                    if(!attemptedAutomaticEye)SetStatus(headStatus);
                    return;
                }
                // Native cleanup may outlive the Stop action. Keep head view
                // responsive and never dereference the now-cleared eye source.
                if(stopping){ReadHead();if(development!=null)development.Poll(headReady);SetStatus("Stopping eye preview; waiting for native cleanup. No new samples are accepted.");return;}
                if((development==null||!development.NamedRawPumpAttached)&&!worker.IsTaskOnlyRecordingRun&&!worker.Starting&&!worker.Started&&!worker.Stopping){HandleUnavailableEyeClient();return;}
                if(eyePump==null)throw new InvalidOperationException("Eye pump unavailable.");
                var currentPump=eyePump;
                if(development!=null&&development.NamedRawPumpAttached)
                {
                    if(!currentPump.TryBeginRecordingFrame(worker))
                    {previewCamera.cullingMask=0;development.NoteRawFirstFault("rig_eye_snapshot_unavailable");development.FailNamedRawBeforeFrame();SetStatus("Eye snapshot unavailable; task safety is stopped or pending.");return;}
                }
                else
                {
                    if(development!=null&&development.UnrecordedWozEyeWarmup)ServiceFormalEyeWarmup();
                    currentPump.BeginFrame();
                }
                try
                {
                    if(wozSharingPromptFrame==Time.frameCount)return;
                    // Worker.Poll catches head-reader exceptions. Never leave
                    // a previous frame's ready flag or camera mask in place.
                    if(!currentPump.HeadReady)
                    {
                        if(headDiagnosticFrame!=Time.frameCount||headReady)
                        {headStatus="Head sample unavailable from the input pipeline.";headDiagnosticFrame=Time.frameCount;}
                        headReady=false;ApplyTrackedMask(false);
                        if(development!=null&&development.NamedRawPumpAttached)
                        {
                            bool holdCandidate=headDiagnosticFrame==Time.frameCount&&sameReferenceHeadPoseLoss;
                            if(holdCandidate&&development.TryHoldRawHeadTracking(currentPump.Poll()))
                            {SetStatus(development.RawTrackingHoldNotice);return;}
                            development.NoteRawFirstFault(holdCandidate?"rig_head_tracking_hold_rejected":"rig_head_readiness_unavailable");
                            Debug.LogWarning("VIVE_RAW_HEAD_REJECTED: frame="+Time.frameCount+"; sameReferencePoseLoss="+holdCandidate+
                                "; "+CurrentHeadDiagnostic);
                            development.FailNamedRawBeforeFrame();return;
                        }
                    }
                    bool waiting;
                    if(development!=null&&development.NamedRawPumpAttached&&!development.StageNamedRawFrame(currentPump.Poll(),out waiting))
                    {
                        previewCamera.cullingMask=0;
                        if(waiting){HoldRawBusy();return;}
                        SetStatus("Eye or recording input unavailable; task safety is stopped or pending.");return;
                    }
                    if(development!=null&&development.RecordingEnabled)
                    {
                        // Recording and diagnostics share this frame; the latter
                        // uses only the recorder's non-payload usability result.
                        bool recordedUsable=development.PollRecordingEye()&&headReady;
                        if(development.RecordingBlocked){development.ObservePracticeFrame(null);previewCamera.cullingMask=0;SetStatus(development.RecordingStatus);return;}
                        development.Poll(headReady);
                        if(stopping||worker==null||!object.ReferenceEquals(eyePump,currentPump))
                        {SetStatus("Eye stop requested; native cleanup may still be pending.");return;}
                        if(development.RecordingBlocked){development.ObservePracticeFrame(null);previewCamera.cullingMask=0;SetStatus(development.RecordingStatus);return;}
                        development.ObservePracticeFrame(currentPump.Poll());
                        if(recordedUsable)hasSeenUsableEye=true;
                        SetStatus("Local recording: "+development.RecordingStatus);return;
                    }
                    HeadEyeSample sample;bool emitted=source.TryRead(out sample);
                    bool usable=emitted&&sample!=null&&sample.EyeValid&&source.LastObservation.EyeUsable&&headReady;
                    if(usable&&source.LastObservation.EyeDisposition==ViveFrameDisposition.Accepted)recordingEyeFrame=Time.frameCount;
                    UpdateGazeMarker(sample,source.LastObservation,usable);
                    if(development!=null&&development.NamedRawPumpAttached&&!usable&&!development.RawTaskEpochThisFrame)
                    {previewCamera.cullingMask=0;development.NoteRawFirstFault("rig_no_usable_eye_or_task_epoch");development.FailNamedRawBeforeFrame();SetStatus("Eye input unavailable; task safety is stopped or pending.");return;}
                    if(development!=null&&development.NamedRawPumpAttached&&!development.VerifyNamedRawEpoch())
                    {previewCamera.cullingMask=0;SetStatus("Eye status changed before task input; task safety is stopped or pending.");return;}
                    if(development!=null&&development.NamedRawPumpAttached)
                    {
                        if(!development.ProcessRawFocusFrame(XrFocused))
                        {previewCamera.cullingMask=0;SetStatus("Focus metadata or task hold could not be recorded; recording safety is pending.");return;}
                        if(!XrFocused)
                        {
                            development.ObserveFocusLossDuringTracking();
                            previewCamera.cullingMask=0;SetStatus(development.RawFocusHoldStatus);return;
                        }
                    }
                    bool rawAttachedBeforePoll=development!=null&&development.NamedRawPumpAttached;
                    if(development!=null)development.Poll(headReady);
                    if(!rawAttachedBeforePoll&&development!=null&&development.NamedRawPumpAttached)
                    {
                        // This Update started as preview, without status admission
                        // or a staged raw frame. Start raw checks next Update.
                        BlockTaskPresentation();SetStatus("Recording installed; waiting for the first admitted head/eye frame.");return;
                    }
                    if(stopping||worker==null||!object.ReferenceEquals(eyePump,currentPump))
                    {if(development!=null&&development.NamedRawPumpAttached){previewCamera.cullingMask=0;development.FailNamedRawAfterTask();}SetStatus("Eye stop requested; native cleanup may still be pending.");return;}
                    if(development!=null&&development.RawTrackingMasksThisFrame&&!development.RecordingBlocked)
                    {previewCamera.cullingMask=0;SetStatus(development.RawTrackingHoldNotice);return;}
                    if(development!=null&&development.NamedRawPumpAttached&&development.PresentationBlocked)
                    {previewCamera.cullingMask=0;development.FailNamedRawAfterTask();SetStatus("Task input interval is unknown; presentation remains blocked.");return;}
                    if(development!=null&&development.NamedRawFocusHoldMasked)
                    {previewCamera.cullingMask=0;SetStatus(development.RawFocusHoldStatus);return;}
                    if(development!=null&&development.NamedRawPumpAttached&&!XrFocused)
                    {
                        development.PrepareRawFocusBoundary(false);previewCamera.cullingMask=0;
                        SetStatus("XR focus changed during input. Presentation is held; recording continues if physical samples remain valid.");return;
                    }
                    if(development!=null&&development.WaitForLegacyWozRawAcquisition())
                    {
                        if(!development.PresentationBlocked&&!development.DrainNamedRawTaskEvents())development.FailNamedRawAfterTask();
                        previewCamera.cullingMask=0;return;
                    }
                    if(development!=null&&development.TransitionVisible)
                    {
                        if(development.NamedRawPumpAttached&&!development.DrainNamedRawTaskEvents())development.FailNamedRawAfterTask();
                        BlockTaskPresentation();return;
                    }
                    if(development!=null&&development.NamedRawInputBoundaryPending)
                    {
                        // A plan receipt may start a phase during this Poll.
                        // Preserve the neutral edge boundary and keep the
                        // entire view masked until a later neutral sample.
                        if(!development.DrainNamedRawTaskEvents())development.FailNamedRawAfterTask();
                        previewCamera.cullingMask=0;return;
                    }
                    if(development!=null&&development.NamedRawTrialActive&&development.RawRecordingDesignAvailable)
                    {
                        // Preparation drains before reserving. When a fresh
                        // token holds P, no further task/status drain is
                        // allowed before this frame's render callback.
                        if(!development.PrepareRawScenePresentation())
                        {previewCamera.cullingMask=0;development.FailNamedRawAfterTask();SetStatus("Raw trial presentation was not safely prepared; interval is unknown.");}
                        else ShareParticipantAvatarFrame();
                        return;
                    }
                    if(development!=null&&development.NamedRawPumpAttached)
                    {
                        if(development.NamedRawTaskCompleted)
                        {
                            if(!development.DrainNamedRawTaskEvents()||!development.RequestNamedRawCompletionIfEnded())
                            {previewCamera.cullingMask=0;SetStatus("Recording completion is unconfirmed; presentation remains blocked.");return;}
                            previewCamera.cullingMask=0;SetStatus("Task ended; recording drain is pending.");return;
                        }
                        // A non-trial panel is revealed only for the participant
                        // camera after its exact phase/item frame is prepared.
                        // Its renderer and post-render witness are required
                        // before ordinary input on the next owner update.
                        if(!development.PrepareRawNonTrialScene())
                        {previewCamera.cullingMask=0;development.NoteRawFirstFault("raw_panel_prepare_invalid");development.FailNamedRawAfterTask();SetStatus("Panel rendering is unconfirmed; task safety is stopped or pending.");}
                        else if(!development.NamedRawPanelPending)CompletePreparationPanel();
                        return;
                    }
                    ShareParticipantAvatarFrame();
                    if(development!=null)development.ObservePracticeFrame(currentPump.Poll());
                    if(usable)hasSeenUsableEye=true;
                    SetStatus(!headReady?"Head tracking unavailable; recording is off.":TrainingEyeSourceDormant?
                        "Head and controller input ready. Eye tracking is off; no eye data is recorded in Tutorial or Exam.":hasSeenUsableEye?
                        "At least one usable eye direction received since start. Current quality is not verified. Recording is off.":
                        "Waiting for a fresh valid eye direction. Recording is off.");
                }
                finally{currentPump.EndFrame();}
            }
            catch(Exception e){Fail("View error: "+e.GetType().Name,e);}
        }
        void ShareParticipantAvatarFrame()
        {
            if(development==null||!development.LiveParticipantAvatarEnabled)return;
            participantAvatarFrame=Time.frameCount;
            bool current=headReady&&headReadyFrame==Time.frameCount&&XrFocused&&!referenceChanged&&worker!=null&&
                worker.UsesInstalledSdkPath&&cameraOffset!=null&&source!=null;
            development.UpdateParticipantAvatar(current?source.LastObservation:null,current?cameraOffset.rotation:Quaternion.identity,clock,current);
        }
        void RetainEyeClientFailure(string diagnostic)
        {
            if(!String.IsNullOrEmpty(lastEyeClientFailure))return;
            lastEyeClientFailure=String.IsNullOrWhiteSpace(diagnostic)?"The eye client stopped without a diagnostic.":diagnostic;
            // Provider exception text can include arbitrary messages or paths.
            // Keep its complete native result report in memory for the owner;
            // never copy that text, eye samples or identifiers into this log.
            Debug.LogWarning("VIVE_EYE_CLIENT_FAILURE_RETAINED: review the owner panel for the first client report.");
        }
        void HandleUnavailableEyeClient()
        {
            if(worker==null)return;
            // The asynchronous initialization failure must be copied before
            // StopAndCaptureDiagnostics or a later head-only update replaces it.
            RetainEyeClientFailure(worker.Diagnostic);
            StopEye();SetStatus(lastEyeClientFailure);
        }
        void StopEye()
        {
            autoEyeForView.Suppress();
            if(RawInstallFailure){ServiceRawInstallFailure();return;}
            // A recording owns this worker's observation and status stream.
            // Revoke that authority and mask presentation before requesting
            // worker cleanup; never synchronously wait for a busy eye worker.
            if(development!=null&&development.NamedRawPumpAttached)
            {
                development.RequestNamedRawStopForViewClose();
                SetStatus("Recording stop requested; task, eye and I/O cleanup may be pending.");
                return;
            }
            HideGazeMarker();gazeContinuity.Reset();
            if(development!=null)development.SuspendPracticeObservation();
            try{if(development!=null&&development.RecordingEnabled)development.StopRecording();}
            finally
            {
                source=null;
                try{if(eyePump!=null)eyePump.Close();}
                finally
                {
                    eyePump=null;
                    if(worker!=null){worker.StopAndCaptureDiagnostics();stopping=true;}
                }
            }
            FinishStop();
        }
        internal void StopEyeAfterWithdrawal(){StopEye();}
        // The worker request does not wait for its native call or cleanup. A
        // busy worker lock leaves the request pending for the next update.
        internal bool TryStopEyeForRawSafety()
        {
            autoEyeForView.Suppress();
            if(worker==null)return true;
            if(!worker.TryRequestStop())return false;
            source=null;var oldPump=eyePump;eyePump=null;stopping=true;
            if(oldPump!=null)oldPump.Close();return true;
        }
        void ServiceRawInstallFailure()
        {
            try{BlockTaskPresentation();}catch(Exception){if(previewCamera!=null)previewCamera.cullingMask=0;}
            // A false result means the worker lock was busy; an exception may
            // mean the request already ran and must not be repeated.
            if(!stopping&&!rawInstallEyeStopUncertain)
                try{TryStopEyeForRawSafety();}catch(Exception){rawInstallEyeStopUncertain=true;}
            // This is a nonblocking cleanup observation, not a repeated stop.
            try{ObserveRawEyeCleanup();}catch(Exception){rawInstallEyeStopUncertain=true;}
        }
        // Unlike FinishStop, this path never waits for the worker lock or for
        // native cleanup. The recording mask and safety menu retain priority.
        void ObserveRawEyeCleanup()
        {
            if(!stopping||worker==null)return;
            bool safe;if(!worker.TryFinishStopped(out safe))return;
            worker=null;stopping=false;restartBlocked|=!safe;
            rawEyeCleanupObserved=true;rawEyeCleanupSafe=safe;
        }
        internal string RawEyeCleanupStatus
        {get{return !rawEyeCleanupObserved?" Eye worker exit or cleanup is pending or unknown.":
            rawEyeCleanupSafe?" Eye worker exited; no client cleanup failure was reported.":
            " Eye worker exited; client cleanup was reported unsafe or failed.";}}
        void FinishStop()
        {
            if(stopping&&worker!=null&&worker.HasExited)
            {
                restartBlocked=!worker.CanStart;worker.Dispose();worker=null;stopping=false;
                if(restartBlocked)SetStatus("Eye cleanup is unconfirmed. Restart is blocked for this window.");
                else if(!running)SetStatus(StoppedNotice);
            }
        }
        void StopView()
        {
            if(RawInstallFailure){ServiceRawInstallFailure();SetStatus("Recording start failed; cleanup remains unconfirmed.");return;}
            if(development!=null&&development.NamedRawPumpAttached)
            {development.RequestNamedRawStopForViewClose();SetStatus("Stop requested; task, eye or recording cleanup may remain pending. Presentation is blocked.");return;}
            autoEyeForView.EndView();
            StopAllCoroutines();starting=false;running=false;headReady=false;
            DisposeRawHoldView();rawHoldViewUnavailable=false;
            if(startupView!=null){startupView.Dispose();startupView=null;}
            try{if(development!=null)development.BeforeXrStop();}catch(Exception error){RememberViewFailure("Task cleanup failed: "+error.GetType().Name,error);}
            StopEye();
            if(input!=null)input.trackingOriginUpdated-=OnTrackingOriginUpdated;
            try{if(ownsLoader&&manager!=null){manager.StopSubsystems();manager.DeinitializeLoader();}}
            catch(Exception error){xrCleanupUncertain=true;RememberViewFailure("XR cleanup uncertain: "+error.GetType().Name,error);}
            finally
            {
                ownsLoader=false;manager=null;display=null;input=null;
                try{if(development!=null)development.AfterXrStop();}catch(Exception error){RememberViewFailure("Input cleanup failed: "+error.GetType().Name,error);}
                if(previewCamera!=null)previewCamera.cullingMask=development!=null&&development.PresentationBlocked?0:visibleMask;
            }
            SetStatus(xrCleanupUncertain?"XR cleanup is unconfirmed. Close this preview; restart is blocked.":stopping?"STOPPING - waiting for native eye-client cleanup. No new samples are accepted.":
                StoppedNotice);
        }
        void RememberViewFailure(string summary,Exception error)
        {
            if(String.IsNullOrEmpty(lastViewFailure))lastViewFailure=summary;
            // Exception messages may contain task payloads or local paths.
            // Preserve the exception type and development call stack only.
            Debug.LogError("VIVE view failure: "+summary+(error==null?String.Empty:"\n"+error.StackTrace));
        }
        void Fail(string message,Exception error=null)
        {RememberViewFailure(message,error);StopView();SetStatus(lastViewFailure);}
        void RequestQuit()
        {
            quitRequested=true;
            if(RawInstallFailure){ServiceRawInstallFailure();Application.Quit();return;}
            // An explicit Exit is not held hostage by a stuck task lock or
            // native call. Any in-flight write/cleanup remains uncertain.
            if(development!=null&&development.NamedRawPumpAttached)
            {development.RequestNamedRawStopForViewClose();Application.Quit();return;}
            StopView();
        }
        bool WantsToQuit(){if(RawInstallFailure){ServiceRawInstallFailure();return true;}if(development!=null&&development.NamedRawPumpAttached){development.RequestNamedRawStopForViewClose();return true;}if(worker==null&&!starting&&!running&&!stopping)return true;RequestQuit();return false;}
        void OnDestroy()
        {
            autoEyeForView.EndView();
            DisposeTrackedWandVisual();
            if(ownerSkin!=null){Destroy(ownerSkin);ownerSkin=null;}
            DisposeRawHoldView();HideGazeMarker();gazeContinuity.Reset();
            if(startupView!=null){startupView.Dispose();startupView=null;}
            Application.wantsToQuit-=WantsToQuit;
            if(input!=null)input.trackingOriginUpdated-=OnTrackingOriginUpdated;
            if(RawInstallFailure)
            {ServiceRawInstallFailure();UnityEngine.Debug.LogWarning("Raw startup failed; eye and XR cleanup are unconfirmed.");return;}
            if(development!=null&&development.NamedRawPumpAttached)
            {
                development.RequestNamedRawStopForViewClose();if(worker!=null)worker.TryRequestStop();
                // Production attachment is closed: there is no owner that can
                // safely adopt unresolved writer/XR cleanup after scene teardown.
                UnityEngine.Debug.LogWarning("Raw safety owner destroyed; writer, eye and XR cleanup are unconfirmed.");return;
            }
            try{if(development!=null)development.BeforeXrStop();}catch(Exception){}
            if(worker!=null)worker.Stop();
            try{if(ownsLoader&&manager!=null){manager.StopSubsystems();manager.DeinitializeLoader();}}
            finally{try{if(development!=null)development.AfterXrStop();}catch(Exception){}}
        }
        void OnTrackingOriginUpdated(XRInputSubsystem subsystem)
        {if(alignment!=null){if(alignment.Applied)referenceChanged=true;else{alignment.ResetPending();if(startupGate!=null)startupGate.Reset();}}}
        // Direction feedback only: v3 has already applied the tracked head
        // rotation. The room offset is applied once; the ray starts at the HMD
        // centre, not a measured eye origin. A fixed depth covers the room and
        // is not a surface fixation estimate.
        public static bool TryProjectGazeDirection(Vector3 origin,Quaternion roomRotation,Vec3 trackingDirection,Vector3 cameraForward,out Vector3 point)
        {
            point=Vector3.zero;
            if(!Finite(origin)||!Finite(roomRotation)||!trackingDirection.IsUnit||!Finite(cameraForward))return false;
            float q=roomRotation.x*roomRotation.x+roomRotation.y*roomRotation.y+roomRotation.z*roomRotation.z+roomRotation.w*roomRotation.w;
            if(Mathf.Abs(q-1f)>.002f)return false;
            var direction=roomRotation*new Vector3((float)trackingDirection.X,(float)trackingDirection.Y,(float)trackingDirection.Z);
            if(!Finite(direction)||direction.sqrMagnitude<.99f||direction.sqrMagnitude>1.01f||Vector3.Dot(cameraForward,direction)<=0)return false;
            point=origin+direction.normalized*1.35f;return Finite(point);
        }
        void UpdateGazeMarker(HeadEyeSample sample,ViveProEyeObservation observation,bool usable)
        {
            Vec3? point=null;Vector3 projected;
            if(usable&&gazeMarker!=null&&previewCamera!=null&&cameraOffset!=null&&
                (development==null||(!development.NamedRawPumpAttached&&!development.RecordingEnabled&&!development.LiveParticipantAvatarEnabled))&&
                TryProjectGazeDirection(previewCamera.transform.position,cameraOffset.rotation,sample.RawEyeDirection,previewCamera.transform.forward,out projected))
                point=new Vec3(projected.x,projected.y,projected.z);
            var state=gazeContinuity.Update(observation,clock.Now,headReady,point);
            // A duplicate may be retained by the shared rehearsal continuity
            // helper, but is never displayed as a new cyan acquisition here.
            if(state!=VivePreviewMarkerState.Fresh||!gazeContinuity.Point.HasValue||!point.HasValue)return;
            var value=gazeContinuity.Point.Value;
            gazeMarker.position=new Vector3((float)value.X,(float)value.Y,(float)value.Z);
            gazeObservedAt=observation.RawPoll.Eye.ObservedLocalSeconds;
            if(GazeStillCurrent())gazeMarker.gameObject.SetActive(true);
        }
        bool GazeStillCurrent()
        {
            if(!running||!headReady||headReadyFrame!=Time.frameCount||stopping||worker==null||source==null||clock==null||
                display==null||!display.running||input==null||!input.running||!OpenXRUtility.IsSessionFocused||referenceChanged||gazeMarker==null||
                (development!=null&&(development.NamedRawPumpAttached||development.RecordingEnabled||development.RecordingBlocked)))return false;
            object run;if(!worker.TryGetRecordingRunIdentity(out run))return false;
            var head=InputDevices.GetDeviceAtXRNode(XRNode.Head);bool tracked;InputTrackingState flags;
            if(!head.isValid||!head.TryGetFeatureValue(CommonUsages.isTracked,out tracked)||!tracked||
                !head.TryGetFeatureValue(CommonUsages.trackingState,out flags)||
                (flags&(InputTrackingState.Position|InputTrackingState.Rotation))!=(InputTrackingState.Position|InputTrackingState.Rotation))return false;
            double now=clock.Now;
            return !Double.IsNaN(gazeObservedAt)&&!Double.IsInfinity(gazeObservedAt)&&now>=gazeObservedAt&&
                now-gazeObservedAt<=VivePreviewMarkerContinuity.MaximumAgeSeconds;
        }
        void HideGazeMarker(){if(gazeMarker!=null)gazeMarker.gameObject.SetActive(false);gazeObservedAt=Double.NaN;}
        void SetStatus(string value){if(status==value)return;status=value;if(development!=null&&development.PilotSelected)return;if(view!=null){if(development!=null&&development.PreSessionChoiceActive)development.RenderPreSessionChoice();else if(development!=null&&development.Configured)view.SetViveDevelopmentStatus(value,development.ControlsHint);else view.SetViveUnconfiguredPreview(value);}}
        static bool Finite(float v){return !Single.IsNaN(v)&&!Single.IsInfinity(v);}
        static bool Finite(Vector3 v){return Finite(v.x)&&Finite(v.y)&&Finite(v.z);}
        static bool Finite(Quaternion q){return Finite(q.x)&&Finite(q.y)&&Finite(q.z)&&Finite(q.w);}
    }
}
#endif
