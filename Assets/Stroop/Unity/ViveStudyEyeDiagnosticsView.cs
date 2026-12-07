#if STROOP_XR_PREVIEW
using System;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace AvatarStroop.Unity
{
    // A local researcher display. It has no task owner, native client, writer,
    // network channel, calibration correction or study recording authority.
    public sealed class ViveStudyEyeDiagnosticsView : MonoBehaviour
    {
        public const int TargetCount=9;
        public const float TargetHitRadiusMetres=.045f;
        [SerializeField] ViveGazeValidationView baseView;
        [SerializeField] Transform gridRoot;
        [SerializeField] Transform[] targets=new Transform[TargetCount];
        [SerializeField] Renderer[] targetRings=new Renderer[TargetCount],targetCentres=new Renderer[TargetCount];
        [SerializeField] LineRenderer[] targetHitOutlines=new LineRenderer[TargetCount];
        [SerializeField] Transform[] markers=new Transform[3];
        [SerializeField] LineRenderer[] rays=new LineRenderer[3];
        [SerializeField] Material normalTarget,selectedTarget,hitTarget,neutralCentre;
        Transform[] geometry;
        readonly string[] aoi={"invalid","invalid","invalid"};
        readonly Vector3[] rayOrigins=new Vector3[3],rayDirections=new Vector3[3];
        readonly bool[] visible=new bool[3];
        readonly Matrix4x4[] inverses=new Matrix4x4[6];
        readonly ViveEyeAoiGeometry[] surfaces=new ViveEyeAoiGeometry[6];
        bool initialized,gridVisible,headAvailable;
        int selected=-1,hit=-1;
        double? angularError;
        Camera desktopCamera;
        RenderTexture desktopTexture;

        public ViveGazeValidationView BaseView {get{return baseView;}}
        public bool GridVisible {get{return gridVisible;}}
        public int SelectedTargetIndex {get{return selected;}}
        public int HitTargetIndex {get{return hit;}}
        public string LeftAoi {get{return aoi[0];}}
        public string RightAoi {get{return aoi[1];}}
        public string CombinedAoi {get{return aoi[2];}}
        public double? SelectedTargetAngularError {get{return angularError;}}
        public Texture DesktopPreview {get{return desktopTexture;}}
        public Material[] TargetMaterials {get{return new[]{normalTarget,selectedTarget,hitTarget,neutralCentre};}}
        public Vector3 GetTargetWorld(int index){CheckIndex(index);return targets[index].position;}
        public bool RayVisible(int index){return index>=0&&index<3&&visible[index];}
        public Vector3 RayOriginWorld(int index){return rayOrigins[index];}
        public Vector3 RayDirectionWorld(int index){return rayDirections[index];}

        public void Configure(ViveGazeValidationView source)
        {
            if(Application.isPlaying||source==null)throw new InvalidOperationException("Author diagnostics outside Play Mode.");
            baseView=source;FindGeometry();
            normalTarget=Material(new Color(.85f,.92f,1));
            selectedTarget=Material(new Color(1,.78f,.08f));
            hitTarget=Material(new Color(.2f,1,.35f));
            neutralCentre=Material(new Color(.04f,.07f,.10f));
            gridRoot=new GameObject("ResearcherNineTargetGrid").transform;gridRoot.SetParent(transform,false);
            for(int i=0;i<TargetCount;i++)
            {
                Vector3 local=new Vector3((i%3-1)*.30f,(1-i/3)*.28f,-.5f);
                Vector3 position=geometry[0].TransformPoint(local)+geometry[0].rotation*new Vector3(0,0,-.018f);
                var ring=Sphere("Target"+(i+1),gridRoot,normalTarget,.058f);ring.position=position;
                targets[i]=ring;targetRings[i]=ring.GetComponent<Renderer>();
                var centre=Sphere("AimCentre",gridRoot,neutralCentre,.027f);centre.position=position+geometry[0].rotation*new Vector3(0,0,-.024f);
                targetCentres[i]=centre.GetComponent<Renderer>();
                var outlineObject=new GameObject("HitOutline"+(i+1));outlineObject.transform.SetParent(gridRoot,false);
                outlineObject.transform.SetPositionAndRotation(position-geometry[0].forward*.045f,geometry[0].rotation);
                var outline=outlineObject.AddComponent<LineRenderer>();outline.useWorldSpace=false;outline.loop=true;outline.positionCount=40;
                outline.alignment=LineAlignment.TransformZ;outline.startWidth=outline.endWidth=.0075f;
                outline.sharedMaterial=hitTarget;outline.shadowCastingMode=ShadowCastingMode.Off;outline.receiveShadows=false;
                for(int segment=0;segment<40;segment++)
                {float angle=2*Mathf.PI*segment/40;outline.SetPosition(segment,new Vector3(Mathf.Cos(angle)*.044f,Mathf.Sin(angle)*.044f,0));}
                targetHitOutlines[i]=outline;outlineObject.SetActive(false);
                var number=Text("TargetNumber"+(i+1),gridRoot,(i+1).ToString(),.0075f);
                number.transform.SetPositionAndRotation(position+geometry[0].rotation*new Vector3(-.045f,.055f,-.03f),geometry[0].rotation);
            }
            var title=Text("GridHeading",gridRoot,"EYE TRACKING CHECK",.018f);
            title.transform.SetPositionAndRotation(geometry[0].TransformPoint(new Vector3(0,.43f,-.5f))+geometry[0].rotation*new Vector3(0,0,-.04f),geometry[0].rotation);
            ViveProEyePreview.FitText(title,1.15f,.08f,.018f);
            var footer=Text("GridLegend",gridRoot,"Yellow ring: selected target    Green outline: gaze hit",.012f);
            footer.transform.SetPositionAndRotation(geometry[0].TransformPoint(new Vector3(0,-.43f,-.5f))+geometry[0].rotation*new Vector3(0,0,-.04f),geometry[0].rotation);
            ViveProEyePreview.FitText(footer,1.17f,.075f,.012f);
            Color[] colours={new Color(.1f,.9f,1),new Color(1,.2f,.8f),new Color(.2f,1,.35f)};
            string[] names={"LeftEye","RightEye","CombinedEye"};
            for(int i=0;i<3;i++)
            {
                var tint=Material(colours[i]);
                markers[i]=Sphere(names[i]+"ObservedSurface",transform,tint,i==2?.019f:.012f);
                var lineObject=new GameObject(names[i]+"DiagnosticRay");lineObject.transform.SetParent(transform,false);
                rays[i]=lineObject.AddComponent<LineRenderer>();rays[i].useWorldSpace=true;rays[i].positionCount=2;
                rays[i].startWidth=rays[i].endWidth=.0018f;rays[i].numCapVertices=2;
                rays[i].sharedMaterial=tint;rays[i].shadowCastingMode=ShadowCastingMode.Off;rays[i].receiveShadows=false;
            }
            gridRoot.gameObject.SetActive(false);ClearLive();
        }
        public void Initialize()
        {
            FindGeometry();initialized=true;SetGridVisible(false);ClearLive();
            baseView.ClearTarget();baseView.InstructionText.gameObject.SetActive(false);
            if(desktopTexture==null&&SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Null)
            {
                desktopTexture=new RenderTexture(960,640,24,RenderTextureFormat.ARGB32){name="ResearcherEyePreview",antiAliasing=1};desktopTexture.Create();
                var cameraObject=new GameObject("ResearcherDesktopCamera");cameraObject.transform.SetParent(transform,false);
                desktopCamera=cameraObject.AddComponent<Camera>();desktopCamera.enabled=false;desktopCamera.stereoTargetEye=StereoTargetEyeMask.None;
            }
            ClearPreview();
        }
        void FindGeometry()
        {
            if(baseView==null||baseView.Classroom==null||baseView.PresentationCamera==null)throw new InvalidOperationException("Diagnostic classroom is missing.");
            var content=baseView.Classroom.transform.Find("WorldSpaceContent");var head=baseView.Classroom.AvatarHead;
            if(content==null||head==null)throw new InvalidOperationException("Diagnostic classroom geometry is missing.");
            geometry=new[]{content.Find("ClassroomEnvironment/Whiteboard/WritingArea"),head.Find("HeadShape"),
                head.Find("LeftEye/White"),head.Find("RightEye/White"),head.Find("LeftEye/Pupil"),head.Find("RightEye/Pupil")};
            foreach(var item in geometry)if(item==null)throw new InvalidOperationException("Diagnostic surface is missing.");
        }
        public void SetGridVisible(bool value)
        {
            gridVisible=value;selected=-1;hit=-1;angularError=null;
            if(gridRoot!=null)gridRoot.gameObject.SetActive(value);
            if(value&&baseView!=null&&baseView.InstructionText!=null)baseView.InstructionText.gameObject.SetActive(false);
            RefreshTargets();
        }
        public void SelectTarget(int index)
        {
            if(index < -1||index>=TargetCount)throw new ArgumentOutOfRangeException("index");
            selected=gridVisible?index:-1;angularError=null;RefreshTargets();
        }
        public void ClearLive()
        {
            headAvailable=false;hit=-1;angularError=null;
            for(int i=0;i<3;i++)
            {
                visible[i]=false;aoi[i]="invalid";rayOrigins[i]=rayDirections[i]=Vector3.zero;
                if(markers[i]!=null)markers[i].gameObject.SetActive(false);
                if(rays[i]!=null)rays[i].gameObject.SetActive(false);
            }
            RefreshTargets();ClearPreview();
        }
        public void Present(ViveResearchEyeSnapshot snapshot,bool headReady)
        {
            if(!initialized)throw new InvalidOperationException("Initialize the researcher display first.");
            ClearLive();
            var camera=baseView.PresentationCamera;
            if(!headReady||camera==null||!camera.isActiveAndEnabled||camera.cullingMask==0||!Finite(camera.transform.position)||!Finite(camera.transform.rotation))return;
            headAvailable=true;
            if(snapshot==null)return;
            bool usableGeometry=true;
            string[] names={"task","head","left_eye","right_eye","left_pupil","right_pupil"};
            for(int i=0;i<geometry.Length;i++)
            {
                var item=geometry[i];var renderer=item.GetComponent<Renderer>();
                bool shown=item.gameObject.activeInHierarchy&&renderer!=null&&renderer.enabled&&(camera.cullingMask&(1<<item.gameObject.layer))!=0;
                if(!Finite(item.position)||!Finite(item.rotation)||!Finite(item.lossyScale)||item.lossyScale.x<=0||item.lossyScale.y<=0||item.lossyScale.z<=0)usableGeometry=false;
                surfaces[i]=new ViveEyeAoiGeometry(names[i],shown,ToVec(item.position),ToRotation(item.rotation),ToVec(item.lossyScale));
                inverses[i]=item.worldToLocalMatrix;
            }
            if(!usableGeometry)return;
            PresentRay(0,snapshot.Left);PresentRay(1,snapshot.Right);PresentRay(2,snapshot.Combined);
            if(gridVisible&&visible[2]&&aoi[2]=="task")
            {
                Vector3 boardHit;float distance;
                if(IntersectBoard(rayOrigins[2],rayDirections[2],out boardHit,out distance))
                {
                    float nearest=TargetHitRadiusMetres;
                    for(int i=0;i<TargetCount;i++)
                    {
                        // Compare on the board plane; the visible target sits slightly in front.
                        Vector3 delta=boardHit-targets[i].position;delta-=geometry[0].forward*Vector3.Dot(delta,geometry[0].forward);
                        if(delta.magnitude<nearest){nearest=delta.magnitude;hit=i;}
                    }
                }
            }
            if(gridVisible&&selected>=0&&visible[2])angularError=Vector3.Angle(rayDirections[2],targets[selected].position-rayOrigins[2]);
            RefreshTargets();
        }
        void PresentRay(int index,ViveResearchEyeRay sample)
        {
            if(sample==null||!sample.Usable)return;
            var camera=baseView.PresentationCamera.transform;
            Vector3 origin=camera.TransformPoint(ToUnity(sample.LocalOriginMetres));
            Vector3 direction=camera.rotation*ToUnity(sample.LocalDirection);
            if(!Finite(origin)||!Finite(direction)||direction.sqrMagnitude<.000001f)return;
            direction.Normalize();visible[index]=true;rayOrigins[index]=origin;rayDirections[index]=direction;
            aoi[index]=ViveGazeValidationView.Classify(inverses,surfaces,origin,direction);
            float nearest=Single.PositiveInfinity;
            for(int i=0;i<geometry.Length;i++)
            {
                float distance;Vector3 local;
                if(surfaces[i].Enabled&&WorldSpaceExperimentView.TryIntersectAoiMatrix(inverses[i],i==0,origin,direction,out distance,out local)&&distance<nearest)nearest=distance;
            }
            float drawnDistance=Single.IsInfinity(nearest)?3f:Mathf.Clamp(nearest,.1f,5f);
            rays[index].SetPosition(0,origin+direction*.08f);rays[index].SetPosition(1,origin+direction*drawnDistance);rays[index].gameObject.SetActive(true);
            if(!Single.IsInfinity(nearest)&&nearest<=5)
            {markers[index].position=origin+direction*Mathf.Max(.08f,nearest-.012f);markers[index].gameObject.SetActive(true);}
        }
        bool IntersectBoard(Vector3 origin,Vector3 direction,out Vector3 point,out float distance)
        {
            Vector3 local;point=Vector3.zero;
            if(!WorldSpaceExperimentView.TryIntersectAoiMatrix(inverses[0],true,origin,direction,out distance,out local)||local.z>-.4999f)return false;
            point=origin+direction*distance;return true;
        }
        void RefreshTargets()
        {
            for(int i=0;i<TargetCount;i++)
            {
                if(targetRings[i]!=null)targetRings[i].sharedMaterial=i==selected?selectedTarget:normalTarget;
                if(targetCentres[i]!=null)targetCentres[i].sharedMaterial=i==hit?hitTarget:neutralCentre;
                if(targetHitOutlines[i]!=null)targetHitOutlines[i].gameObject.SetActive(gridVisible&&i==hit);
            }
        }
        public void RenderDesktopPreview()
        {
            if(desktopCamera==null||desktopTexture==null)return;
            if(!headAvailable||baseView==null||baseView.PresentationCamera==null||baseView.PresentationCamera.cullingMask==0){ClearPreview();return;}
            desktopCamera.CopyFrom(baseView.PresentationCamera);desktopCamera.enabled=false;desktopCamera.stereoTargetEye=StereoTargetEyeMask.None;
            desktopCamera.targetTexture=desktopTexture;desktopCamera.rect=new Rect(0,0,1,1);desktopCamera.aspect=1.5f;
            desktopCamera.transform.SetPositionAndRotation(baseView.PresentationCamera.transform.position,baseView.PresentationCamera.transform.rotation);
            desktopCamera.Render();
        }
        void ClearPreview()
        {
            if(desktopTexture==null)return;
            var previous=RenderTexture.active;try{RenderTexture.active=desktopTexture;GL.Clear(true,true,new Color(.04f,.055f,.07f));}finally{RenderTexture.active=previous;}
        }
        void OnDisable(){ClearLive();SetGridVisible(false);}
        void OnDestroy()
        {
            if(desktopCamera!=null){desktopCamera.targetTexture=null;DestroyOwned(desktopCamera.gameObject);desktopCamera=null;}
            if(desktopTexture!=null){desktopTexture.Release();DestroyOwned(desktopTexture);desktopTexture=null;}
            // All geometry, meshes and materials are scene-authored assets; no
            // Renderer.material instances or runtime meshes are allocated.
        }
        static void DestroyOwned(UnityEngine.Object value){if(Application.isPlaying)Destroy(value);else DestroyImmediate(value);}
        static Material Material(Color color)
        {var shader=Shader.Find("Unlit/Color");if(shader==null)throw new InvalidOperationException("Diagnostic colour shader missing.");return new Material(shader){color=color};}
        static Transform Sphere(string name,Transform parent,Material material,float size)
        {
            var value=GameObject.CreatePrimitive(PrimitiveType.Sphere);value.name=name;value.transform.SetParent(parent,false);value.transform.localScale=Vector3.one*size;
            UnityEngine.Object.DestroyImmediate(value.GetComponent<Collider>());var renderer=value.GetComponent<Renderer>();renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;return value.transform;
        }
        static TextMesh Text(string name,Transform parent,string content,float size)
        {
            var value=new GameObject(name);value.transform.SetParent(parent,false);var text=value.AddComponent<TextMesh>();
            text.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");text.GetComponent<Renderer>().sharedMaterial=text.font.material;
            text.fontSize=90;text.characterSize=size;text.anchor=TextAnchor.MiddleCenter;text.alignment=TextAlignment.Center;text.richText=false;text.color=Color.white;text.text=content;return text;
        }
        static void CheckIndex(int index){if(index<0||index>=TargetCount)throw new ArgumentOutOfRangeException("index");}
        static Vector3 ToUnity(Vec3 value){return new Vector3((float)value.X,(float)value.Y,(float)value.Z);}
        static Vec3 ToVec(Vector3 value){return new Vec3(value.x,value.y,value.z);}
        static Rotation ToRotation(Quaternion value){return new Rotation(value.x,value.y,value.z,value.w);}
        static bool F(float value){return !Single.IsNaN(value)&&!Single.IsInfinity(value);}
        static bool Finite(Vector3 value){return F(value.x)&&F(value.y)&&F(value.z);}
        static bool Finite(Quaternion value){return F(value.x)&&F(value.y)&&F(value.z)&&F(value.w)&&Mathf.Abs(1-value.x*value.x-value.y*value.y-value.z*value.z-value.w*value.w)<.00001f;}
    }
}
#endif
