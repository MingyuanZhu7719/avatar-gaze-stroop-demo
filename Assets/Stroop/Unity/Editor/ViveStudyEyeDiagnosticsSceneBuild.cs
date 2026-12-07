#if STROOP_XR_PREVIEW && UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AvatarStroop.Unity.Editor
{
    public static class ViveStudyEyeDiagnosticsSceneBuild
    {
        public const string ScenePath="Assets/Stroop/Generated/ViveStudyEyeDiagnostics.unity";
        sealed class Clock:IClock
        {public double Now{get{return 10;}}public string ClockId{get{return "synthetic-research-eye-view";}}}
        static int checks;
        static void Require(bool value,string reason)
        {checks++;if(!value)throw new InvalidOperationException("Research eye view: "+reason);}

        public static Scene CreateScene()
        {
            if(Application.isPlaying)throw new InvalidOperationException("Author diagnostics outside Play Mode.");
            // Reuse the actual classroom and its existing coordinate contract.
            // Save this as a separate scene; the original validation is retained.
            var scene=ViveGazeValidationSceneBuild.CreateScene();
            var source=Find<ViveGazeValidationView>(scene).Single();
            UnityEngine.Object.DestroyImmediate(source.GetComponent<ViveGazeValidationController>());
            source.gameObject.name="ViveStudyResearchEyeDiagnostics";
            var view=source.gameObject.AddComponent<ViveStudyEyeDiagnosticsView>();view.Configure(source);
            var controller=source.gameObject.AddComponent<ViveStudyEyeDiagnosticsController>();controller.Configure(view);
            // Selected/hit materials are not initially assigned to a renderer.
            var materials=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<Renderer>(true))
                .SelectMany(x=>x.sharedMaterials).Concat(view.TargetMaterials).Where(x=>x!=null).Distinct();
            foreach(var material in materials)
                if(String.IsNullOrEmpty(AssetDatabase.GetAssetPath(material)))
                    AssetDatabase.CreateAsset(material,AssetDatabase.GenerateUniqueAssetPath("Assets/Stroop/Generated/Materials/ResearchEyeDiagnostics.mat"));
            Require(EditorSceneManager.SaveScene(scene,ScenePath),"could not save diagnostic scene");
            AssetDatabase.SaveAssets();return scene;
        }
        static T[] Find<T>(Scene scene)where T:Component
        {return scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<T>(true)).ToArray();}
        static ViveStudyEyeDiagnosticsView Open()
        {
            var scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            var view=Find<ViveStudyEyeDiagnosticsView>(scene).Single();
            view.BaseView.Initialize(new Clock());view.Initialize();
            var camera=view.BaseView.PresentationCamera;camera.cullingMask=~0;camera.enabled=true;
            camera.transform.SetPositionAndRotation(WorldSpaceExperimentView.CenteredParticipantReference,Quaternion.identity);
            return view;
        }
        static ViveEyeRay Ray(Camera camera,Vector3 target,Vector3 rawOrigin,bool valid=true)
        {
            var origin=camera.transform.TransformPoint(new Vector3(-rawOrigin.x*.001f,rawOrigin.y*.001f,rawOrigin.z*.001f));
            var local=Quaternion.Inverse(camera.transform.rotation)*(target-origin).normalized;
            return new ViveEyeRay(valid?3UL:0UL,valid,valid,new Vec3(rawOrigin.x,rawOrigin.y,rawOrigin.z),new Vec3(-local.x,local.y,local.z));
        }
        static ViveProEyePoll Poll(ViveStudyEyeDiagnosticsView view,Vector3 target,double time=10,
            Vector3? rawOrigin=null,bool left=true,bool right=true,bool combined=true)
        {
            var camera=view.BaseView.PresentationCamera;var origin=rawOrigin??Vector3.zero;
            var eye=new ViveEyeFrame(100,321,time,false,Ray(camera,target,origin,left),Ray(camera,target,origin,right),Ray(camera,target,origin,combined));
            var health=new ViveNativePollDiagnostics(100,time,time,time,time,time,null,null,0,0,false,null,true,time,time,time,0);
            return new ViveProEyePoll(null,eye,ViveEyeRuntimeState.Working,ViveEyeCalibrationState.ReportedReady,true,0,1,health);
        }
        static ViveResearchEyeSnapshot Snapshot(ViveProEyePoll poll,double now=10)
        {return new ViveResearchEyeDiagnostics().Observe(poll,now,1);}
        static void AllCleared(ViveStudyEyeDiagnosticsView view,string reason)
        {
            Require(!view.RayVisible(0)&&!view.RayVisible(1)&&!view.RayVisible(2),reason+": live ray retained");
            Require(view.LeftAoi=="invalid"&&view.RightAoi=="invalid"&&view.CombinedAoi=="invalid",reason+": AOI retained");
            Require(view.HitTargetIndex==-1&&!view.SelectedTargetAngularError.HasValue,reason+": target observation retained");
            Require(!view.GetComponentsInChildren<LineRenderer>(true).Any(x=>x.gameObject.activeInHierarchy),reason+": line renderer retained");
            Require(!view.GetComponentsInChildren<Transform>(true).Any(x=>x.name.EndsWith("ObservedSurface")&&x.gameObject.activeInHierarchy),reason+": surface marker retained");
        }
        public static void Validate()
        {
            checks=0;Require(Application.isBatchMode&&!Application.isPlaying,"fixture must not enter Play Mode or open hardware");
            try
            {
                var view=Open();var scene=view.gameObject.scene;var camera=view.BaseView.PresentationCamera;
                Require(Find<ViveStudyEyeDiagnosticsController>(scene).Length==1,"one diagnostic controller is required");
                Require(Find<ViveGazeValidationController>(scene).Length==0,"old measurement controller leaked into diagnostics");
                Require(Find<ViveStroopDevelopmentBootstrap>(scene).Length==0&&Find<ViveStroopPreviewRig>(scene).Length==0,"task or eye-worker owner leaked into diagnostic scene");
                Require(Find<DevelopmentApplicationBootstrap>(scene).Length==0,"development task owner leaked into diagnostic scene");
                Require(!view.GridVisible&&view.SelectedTargetIndex==-1&&!view.BaseView.TargetMarker.gameObject.activeSelf,"targets must start hidden");
                Require(!view.BaseView.Classroom.enabled,"formal task presentation must remain disabled");
                AllCleared(view,"initial state");
                view.BaseView.SetInstruction("Follow the researcher's instructions.");view.SetGridVisible(true);
                Require(!view.BaseView.InstructionText.gameObject.activeInHierarchy,"startup instructions obscure grid targets");
                var grid=view.transform.Find("ResearcherNineTargetGrid");
                Require(grid!=null&&grid.GetComponentsInChildren<Collider>(true).Length==0,"grid must not add a raycast/AOI surface");
                Require(grid.GetComponentsInChildren<TextMesh>().Count(x=>x.name.StartsWith("TargetNumber"))==9,"missing numbered targets");
                var board=view.BaseView.Classroom.transform.Find("WorldSpaceContent/ClassroomEnvironment/Whiteboard/WritingArea");
                camera.aspect=1.5f;
                for(int i=0;i<ViveStudyEyeDiagnosticsView.TargetCount;i++)
                {
                    var target=view.GetTargetWorld(i);var local=board.InverseTransformPoint(target);
                    Require(Mathf.Abs(local.x)<.4f&&Mathf.Abs(local.y)<.4f&&local.z<-.5f,"target is outside the original whiteboard: "+i);
                    if(i%3<2)Require(view.GetTargetWorld(i+1).x>target.x,"target order is horizontally flipped");
                    if(i<6)Require(view.GetTargetWorld(i+3).y<target.y,"target order is vertically flipped");
                    view.SelectTarget(i);view.Present(Snapshot(Poll(view,target)),true);
                    Require(view.HitTargetIndex==i&&view.CombinedAoi=="task","known target ray misses grid: "+i);
                    Require(view.RayVisible(0)&&view.RayVisible(1)&&view.RayVisible(2),"valid binocular rays hidden");
                    Require(view.SelectedTargetAngularError.HasValue&&view.SelectedTargetAngularError.Value<.05,"selected target angular error is inconsistent");
                    var ring=grid.Find("Target"+(i+1)).GetComponent<Renderer>();
                    Require(ring.sharedMaterial==view.TargetMaterials[1],"selected target is not visibly yellow");
                    var outline=grid.Find("HitOutline"+(i+1)).GetComponent<LineRenderer>();
                    Require(outline.gameObject.activeInHierarchy&&outline.sharedMaterial==view.TargetMaterials[2]&&outline.loop,
                        "hit outline must remain visible independently of the selected ring");
                    Require(grid.GetComponentsInChildren<LineRenderer>().Count(x=>x.name.StartsWith("HitOutline"))==1,"multiple targets claim a gaze hit");
                }
                // Hit acceptance is a display-only 45 mm disk on the board,
                // independent of which target the researcher selected.
                var centreOnBoard=view.GetTargetWorld(4);var boardFront=board.TransformPoint(new Vector3(0,0,-.5f));
                centreOnBoard-=board.forward*Vector3.Dot(centreOnBoard-boardFront,board.forward);
                view.SelectTarget(0);
                view.Present(Snapshot(Poll(view,centreOnBoard+board.right*.044f)),true);
                Require(view.HitTargetIndex==4&&view.SelectedTargetIndex==0,"selected target changes the observed hit or hit boundary");
                view.Present(Snapshot(Poll(view,centreOnBoard+board.right*.046f)),true);
                Require(view.HitTargetIndex==-1&&view.CombinedAoi=="task","outside-target board ray is falsely highlighted");
                foreach(var renderer in grid.GetComponentsInChildren<Renderer>())
                {
                    Require(renderer.sharedMaterial!=null&&renderer.sharedMaterial.shader!=null&&!renderer.sharedMaterial.shader.name.Contains("Error"),"target or label material unavailable");
                    foreach(var corner in Corners(renderer.bounds))
                    {
                        var p=camera.WorldToViewportPoint(corner);
                        Require(p.z>0&&p.x>.01f&&p.x<.99f&&p.y>.01f&&p.y<.99f,"target label cropped from nominal camera: "+renderer.name);
                    }
                }
                var labels=grid.GetComponentsInChildren<TextMesh>();
                Require(labels.All(x=>x.color==Color.white&&x.characterSize>0),"grid labels must remain high contrast");
                Require(!labels.Single(x=>x.name=="GridHeading").GetComponent<Renderer>().bounds.Intersects(grid.Find("Target2").GetComponent<Renderer>().bounds),"heading overlaps top target");
                Require(!labels.Single(x=>x.name=="GridLegend").GetComponent<Renderer>().bounds.Intersects(grid.Find("Target8").GetComponent<Renderer>().bounds),"legend overlaps bottom target");
                // Native mm-origin conversion, X handedness and actual rotated camera pose.
                camera.transform.rotation=Quaternion.Euler(9,26,2);var desired=view.GetTargetWorld(2);
                view.Present(Snapshot(Poll(view,desired,rawOrigin:new Vector3(30,2,5))),true);
                var expectedOrigin=camera.transform.TransformPoint(new Vector3(-.030f,.002f,.005f));
                Require(Vector3.Distance(view.RayOriginWorld(2),expectedOrigin)<.000001,"native mm origin or X reflection changed");
                Require(view.HitTargetIndex==2&&Vector3.Angle(view.RayDirectionWorld(2),desired-expectedOrigin)<.05f,"rotated camera changes target mapping");
                camera.transform.rotation=Quaternion.identity;
                // Reuse the actual avatar surface proxies without grid collider interference.
                foreach(int index in new[]{3,4,5,6,7})
                {
                    var target=view.BaseView.GetTargetPositionWorld(index);view.Present(Snapshot(Poll(view,target)),true);
                    string expected=index<5?"eyes":index<7?"remaining_face":"other";
                    Require(view.CombinedAoi==expected,"actual classroom AOI mismatch: "+index+" / "+view.CombinedAoi);
                    Require(view.HitTargetIndex==-1,"avatar/background ray incorrectly hits grid");
                }
                var centre=view.GetTargetWorld(4);var healthy=Snapshot(Poll(view,centre));
                view.SelectTarget(4);view.Present(healthy,true);
                view.Present(Snapshot(Poll(view,centre,left:false)),true);
                Require(!view.RayVisible(0)&&view.RayVisible(1)&&view.RayVisible(2),"one invalid eye hides or reuses independent rays");
                view.Present(Snapshot(Poll(view,centre,combined:false)),true);
                Require(view.RayVisible(0)&&view.RayVisible(1)&&!view.RayVisible(2)&&view.HitTargetIndex==-1&&!view.SelectedTargetAngularError.HasValue,"invalid combined ray invents a hit");
                view.Present(Snapshot(Poll(view,centre),10.101),true);AllCleared(view,"stale native sample");
                view.Present(healthy,true);view.Present(null,true);AllCleared(view,"null sample");
                view.Present(healthy,true);view.Present(healthy,false);AllCleared(view,"head loss");
                view.Present(healthy,true);camera.cullingMask=0;view.Present(healthy,true);AllCleared(view,"hidden camera");camera.cullingMask=~0;
                view.Present(healthy,true);view.SetGridVisible(false);
                Require(!grid.gameObject.activeInHierarchy&&view.HitTargetIndex==-1&&view.SelectedTargetIndex==-1&&!view.SelectedTargetAngularError.HasValue,"hidden grid retained target state");
                view.ClearLive();AllCleared(view,"explicit stop");
                Debug.Log("VIVE_STUDY_EYE_DIAGNOSTICS_SCENE_FIXTURE_PASSED: "+checks+" checks");
            }
            finally{EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);}
            ViveStudyEyeDiagnosticsLifecycleFixture.Validate();
        }
        static Vector3[] Corners(Bounds bounds)
        {
            var result=new Vector3[8];for(int i=0;i<8;i++)result[i]=bounds.center+Vector3.Scale(bounds.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));return result;
        }
        static void AssertBlack(ViveStudyEyeDiagnosticsView view)
        {
            view.RenderDesktopPreview();var image=ReadPreview(view);
            try
            {
                var pixels=image.GetPixels32();var first=pixels[0];
                Require(first.r<30&&first.g<30&&first.b<30&&pixels.All(x=>Math.Abs(x.r-first.r)<=1&&Math.Abs(x.g-first.g)<=1&&Math.Abs(x.b-first.b)<=1),"head-unavailable preview retained a previous scene");
            }
            finally{UnityEngine.Object.DestroyImmediate(image);}
        }
        static Texture2D ReadPreview(ViveStudyEyeDiagnosticsView view)
        {
            var texture=(RenderTexture)view.DesktopPreview;var previous=RenderTexture.active;
            var image=new Texture2D(texture.width,texture.height,TextureFormat.RGB24,false);
            try{RenderTexture.active=texture;image.ReadPixels(new Rect(0,0,texture.width,texture.height),0,0);image.Apply();return image;}
            finally{RenderTexture.active=previous;}
        }
        public static void RenderFixture(string output)
        {
            Require(Application.isBatchMode&&!Application.isPlaying,"render fixture requires batch mode outside Play Mode");
            if(String.IsNullOrWhiteSpace(output)||!Path.IsPathRooted(output))throw new ArgumentException("An absolute output directory is required.");
            Directory.CreateDirectory(output);
            try
            {
                var view=Open();view.SetGridVisible(true);view.SelectTarget(4);
                view.Present(Snapshot(Poll(view,view.GetTargetWorld(5))),true);view.RenderDesktopPreview();
                var camera=view.BaseView.PresentationCamera;var preview=view.transform.Find("ResearcherDesktopCamera").GetComponent<Camera>();
                Require(!preview.enabled&&preview.stereoTargetEye==StereoTargetEyeMask.None&&!preview.CompareTag("MainCamera")&&preview.GetComponent<AudioListener>()==null,"desktop preview may submit XR or audio");
                Require(view.DesktopPreview!=null&&view.DesktopPreview.width==960&&view.DesktopPreview.height==640,"bounded preview missing");
                Require(Vector3.Distance(preview.transform.position,camera.transform.position)<.00001f&&Quaternion.Angle(preview.transform.rotation,camera.transform.rotation)<.01f,"desktop preview uses a different pose");
                var image=ReadPreview(view);try{File.WriteAllBytes(Path.Combine(output,"research-eye-grid.png"),image.EncodeToPNG());}finally{UnityEngine.Object.DestroyImmediate(image);}
                view.SetGridVisible(false);view.Present(Snapshot(Poll(view,view.BaseView.GetTargetPositionWorld(3))),true);view.RenderDesktopPreview();
                image=ReadPreview(view);try{File.WriteAllBytes(Path.Combine(output,"research-eye-avatar.png"),image.EncodeToPNG());}finally{UnityEngine.Object.DestroyImmediate(image);}
                view.Present(null,false);AssertBlack(view);
                view.Present(Snapshot(Poll(view,view.GetTargetWorld(4))),true);camera.cullingMask=0;view.Present(null,false);AssertBlack(view);
                Debug.Log("VIVE_STUDY_EYE_DIAGNOSTICS_RENDER_FIXTURE_PASSED");
            }
            finally{EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);}
        }
    }
}
#endif
