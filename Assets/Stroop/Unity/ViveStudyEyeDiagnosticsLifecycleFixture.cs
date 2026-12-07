#if UNITY_EDITOR && STROOP_XR_PREVIEW
using System;
using System.Reflection;
using System.Threading;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AvatarStroop.Unity.Editor
{
    // Exercises the real controller stop path with a synthetic native worker.
    // No XR initialization, installed SDK, participant state or file output.
    public static class ViveStudyEyeDiagnosticsLifecycleFixture
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static int assertions;
        sealed class Client : IViveProEyeClient,IViveProEyeCleanupStatus,IViveProEyeAcquisitionSeal
        {
            internal bool StartResult=true,Safe=true,Block;
            internal readonly ManualResetEvent Entered=new ManualResetEvent(false),Release=new ManualResetEvent(false);
            internal IClock Clock;
            int polls;
            bool sealedSource;
            public bool RestartSafe {get{return Safe;}}
            public string Diagnostic {get{return "Synthetic HTC client diagnostic";}}
            public bool Start(){return StartResult;}
            public ViveProEyePoll Poll()
            {
                if(polls++==0)
                {
                    var ray=new ViveEyeRay(3,true,true,new Vec3(0,0,0),new Vec3(0,0,1));
                    return new ViveProEyePoll(null,new ViveEyeFrame(1,8,Clock.Now,false,ray,ray,ray),
                        ViveEyeRuntimeState.Working,ViveEyeCalibrationState.ReportedReady,true,0,2);
                }
                Entered.Set();
                if(Block&&!Release.WaitOne(3000))throw new InvalidOperationException("Synthetic worker was not released.");
                return null;
            }
            public bool RequestAcquisitionSeal(){sealedSource=true;return true;}
            public bool AcquisitionSealDrained {get{return sealedSource;}}
            public bool HasBufferedAcquisition {get{return false;}}
            public void Dispose(){}
            internal void DisposeEvents(){Entered.Dispose();Release.Dispose();}
        }
        static void Require(bool value,string message)
        {if(!value)throw new InvalidOperationException("Eye diagnostics lifecycle: "+message);assertions++;}
        static object Get(object target,string name)
        {return target.GetType().GetField(name,Private).GetValue(target);}
        static void Set(object target,string name,object value)
        {target.GetType().GetField(name,Private).SetValue(target,value);}
        static object Call(object target,string name,params object[] arguments)
        {
            var method=target.GetType().GetMethod(name,Private);
            Require(method!=null,"missing lifecycle boundary "+name);
            return method.Invoke(target,arguments);
        }
        static void Until(Func<bool> condition,string message)
        {Require(SpinWait.SpinUntil(condition,3000),message);}
        static void WithController(Scene scene,Action<ViveStudyEyeDiagnosticsController> test)
        {
            var host=new GameObject("SyntheticEyeDiagnosticsController");
            SceneManager.MoveGameObjectToScene(host,scene);
            try{test(host.AddComponent<ViveStudyEyeDiagnosticsController>());}
            finally{UnityEngine.Object.DestroyImmediate(host);}
        }
        static void WaitForCapture(ViveGazeValidationCapture capture,Client client)
        {
            client.Release.Set();capture.RequestStop();
            Until(()=>capture.HasExited,"synthetic capture did not release");capture.Dispose();client.DisposeEvents();
        }
        public static void Validate()
        {
            Require(!Application.isPlaying,"fixture must run in Edit Mode");assertions=0;
            var previous=SceneManager.GetActiveScene();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            try
            {
                WithController(scene,controller=>{
                    Set(controller,"starting",true);controller.StopCheck();
                    Require((bool)Get(controller,"starting")&&(bool)Get(controller,"stopping"),"Stop bypassed an unfinished initializer");
                    Require(!(bool)Call(controller,"CompleteInitialization"),"cancelled initialization could start subsystems or native capture");
                    Require(!(bool)Get(controller,"starting")&&!(bool)Get(controller,"stopping")&&
                        !(bool)Get(controller,"running")&&Get(controller,"capture")==null,
                        "cancelled initialization did not finish cleanly");
                    Require(!(bool)Get(controller,"cleanupUncertain"),"cancellation with no acquired resources blocked task setup");
                });
                WithController(scene,controller=>{
                    var clock=new MonotonicClock("synthetic-eye-stop");var client=new Client{Clock=clock,Block=true};
                    var capture=new ViveGazeValidationCapture(clock,()=>client);
                    try
                    {
                        Require(capture.Start(),"synthetic capture did not start");
                        Require(client.Entered.WaitOne(3000),"synthetic native call did not block");
                        Until(()=>capture.AcquisitionCount==1,"synthetic acquisition missing");
                        Set(controller,"capture",capture);Set(controller,"running",true);
                        controller.StopCheck();
                        Require((bool)Get(controller,"stopping")&&object.ReferenceEquals(capture,Get(controller,"capture")),
                            "Stop returned before the native worker finished");
                        Require(capture.PendingCount==0&&capture.DequeuedCount==1,"Stop did not drain its in-memory queue");
                        Require(!capture.HasExited,"synthetic block ended before the wait assertion");
                        client.Release.Set();Until(()=>capture.HasExited,"synthetic worker did not exit after release");
                        Call(controller,"FinishStop");
                        Require(Get(controller,"capture")==null&&!(bool)Get(controller,"stopping")&&
                            !(bool)Get(controller,"cleanupUncertain"),"clean worker release did not permit retry or return");
                    }
                    finally{WaitForCapture(capture,client);}
                });
                WithController(scene,controller=>{
                    var clock=new MonotonicClock("synthetic-eye-start-failure");var client=new Client{Clock=clock,StartResult=false};
                    var capture=new ViveGazeValidationCapture(clock,()=>client);
                    try
                    {
                        Require(capture.Start(),"synthetic start-failure worker did not start");Until(()=>capture.HasExited,"start failure did not release");
                        Require(capture.CleanupConfirmed&&!capture.ProviderDrained,"start-failure scenario did not exercise incomplete acquisition");
                        Set(controller,"capture",capture);
                        Call(controller,"Fail","Synthetic startup failed: missing installed runtime");
                        Require(Get(controller,"capture")==null&&!(bool)Get(controller,"cleanupUncertain"),
                            "clean startup failure permanently blocked task setup");
                        Require(((string)Get(controller,"status")).Contains("missing installed runtime"),"cleanup erased the useful failure diagnosis");
                    }
                    finally{WaitForCapture(capture,client);}
                });
                WithController(scene,controller=>{
                    var clock=new MonotonicClock("synthetic-eye-unsafe-cleanup");var client=new Client{Clock=clock,Safe=false};
                    var capture=new ViveGazeValidationCapture(clock,()=>client);
                    try
                    {
                        Require(capture.Start(),"synthetic unsafe-cleanup worker did not start");
                        Until(()=>capture.AcquisitionCount>0,"unsafe-cleanup synthetic sample missing");
                        capture.RequestStop();Until(()=>capture.HasExited,"unsafe-cleanup worker did not exit");
                        Set(controller,"capture",capture);controller.StopCheck();
                        Require((bool)Get(controller,"cleanupUncertain"),"uncertain native cleanup allowed another session");
                        controller.BeginCheck();
                        Require(Get(controller,"capture")==null&&!(bool)Get(controller,"starting"),"quarantine allowed another native start");
                    }
                    finally{WaitForCapture(capture,client);}
                });
                Debug.Log("VIVE_STUDY_EYE_DIAGNOSTICS_LIFECYCLE_FIXTURE_PASSED: "+assertions+
                    " checks; synthetic native workers only, no XR initialization, installed SDK, participant or eye files.");
            }
            finally
            {
                if(previous.IsValid()&&previous.isLoaded)SceneManager.SetActiveScene(previous);
                if(scene.IsValid()&&scene.isLoaded)EditorSceneManager.CloseScene(scene,true);
            }
        }
    }
}
#endif
