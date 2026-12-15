using System;
using System.IO;
using UnityEngine;

namespace AvatarStroop.Unity
{
    public sealed partial class WorldSpaceExperimentView
    {
        // Both roles use the same mesh. A 65.6 mm rendered eye separation
        // keeps the pupils readable at the closer stations. Scaling the head
        // parent includes eyes, teeth, hair and all five gaze proxies.
        const float HeadScale=1.14f;
        const float BodyWidth=1.10f;
        Transform studioBody, studioContact;
        Material studioFace;
        static readonly int TrunkInHead=Shader.PropertyToID("_TrunkInHead");
        static readonly int TrunkNormal=Shader.PropertyToID("_TrunkNormal");
        Vector3 modelEyeCentre;
        Transform[] studioProxies;
        Renderer[] studioAoiRenderers;

        void LoadStudioPerson()
        {
            // Preserve the original headset, pose and eye transforms. Only the
            // pilot replaces the old visible primitives. Other modes keep the
            // original generated-scene contract and their own render witnesses.
            // The generated preflight scene deliberately shows its mannequin.
            // Never expose an unposed body, head or contact shadow on that root.
            avatarRoot.gameObject.SetActive(false);
            foreach (var part in avatarRoot.GetComponentsInChildren<Renderer>(true)) part.enabled=false;
            studioBody=Child("MetaPerson",avatarRoot,Vector3.zero);
            string[] textures={"Skin","Trousers","Shoes","Shirt","Face","Hair","Eyes","Eyes","Teeth","Teeth"};
            var parts=new Renderer[textures.Length];
            using (var input=StudioReader("Person/Observer","MPS1"))
            {
                Vector3 left=ReadVector(input),right=ReadVector(input);
                modelEyeCentre=(left+right)*.5f;
                avatarHead.localScale=Vector3.one*HeadScale;
                leftEye.localPosition=left-modelEyeCentre;
                rightEye.localPosition=right-modelEyeCentre;
                for(int i=0;i<textures.Length;i++)
                {
                    bool eyes=i==6||i==7;
                    bool face=i==4;
                    Transform parent=i<4?studioBody:i==6?leftEye:i==7?rightEye:avatarHead;
                    var relative=i<4?Vector3.zero:i==6?left:i==7?right:modelEyeCentre;
                    var mesh=ReadStudioMesh(input,face?"Head and neck":textures[i],false,relative,face);
                    var mat=StudioMaterial("StudioPerson",i==3?null:"Person/"+textures[i]);
                    mat.SetFloat("_Surface",eyes?3:i==5?2:i==3?4:face?5:i==0?1:0);
                    if(face)
                    {
                        // Anchor the face, teeth and hair to the very same head
                        // transform, including on multiple renders in one frame.
                        // Only the neck blends back towards the shoulders.
                        studioFace=mat;
                        mesh.bounds=new Bounds(Vector3.zero,Vector3.one*1.1f);
                    }
                    parts[i]=StudioSurface(parent,mesh,mat);
                    mesh.UploadMeshData(true);
                }
                if(input.BaseStream.Position!=input.BaseStream.Length)
                    throw new InvalidDataException("Unexpected person mesh data");
            }
            var contact=Primitive("Foot contact",PrimitiveType.Quad,avatarRoot,
                Vector3.zero,new Vector3(1.13f*BodyWidth,.75f*BodyWidth,1),Color.white);
            studioContact=contact.transform;
            var shadow=StudioMaterial("StudioShadow");
            shadow.color=new Color(.018f,.021f,.021f,.57f);
            SetupStudioRenderer(contact.GetComponent<MeshRenderer>(),shadow);

            // AOIs remain explicit ellipsoids, tied to real renderer visibility.
            // The old large spheres must not count as eyes on a human-scale rig.
            studioProxies=new Transform[6];
            studioAoiRenderers=new Renderer[]{null,parts[4],parts[6],parts[7],parts[6],parts[7]};
            studioProxies[1]=StudyProxy(avatarHead,"Face proxy",new Vector3(0,-.010f,-.074f),
                new Vector3(.164f,.227f,.181f));
            for (int j=0;j<2;j++)
            {
                var eye=j==0?leftEye:rightEye;
                studioProxies[j+2]=StudyProxy(eye,"Eye proxy",Vector3.zero,new Vector3(.030f,.022f,.030f));
                studioProxies[j+4]=StudyProxy(eye,"Iris proxy",new Vector3(0,0,.010f),new Vector3(.012f,.012f,.004f));
            }
            eyeAoiGeometry=null;
        }

        static Transform StudyProxy(Transform parent,string label,Vector3 position,Vector3 diameter)
        {
            var proxy=Child(label,parent,position);
            proxy.localScale=diameter;
            return proxy;
        }

        void PoseStudioPerson(Vector3 eyes)
        {
            if(studioBody==null)return;
            // Anchor to the tracked eye midpoint, not the back of the head.
            // Small glances only move the head. Let the shoulders follow large turns.
            var facing=pilotObserver ? Quaternion.LookRotation(PilotObserverFacing*Vector3.back,Vector3.up)
                                     : PilotObserverFacing;
            var heading=Vector3.ProjectOnPlane(avatarHead.forward,Vector3.up);
            if(heading.sqrMagnitude>.001f)
            {
                var target=Quaternion.LookRotation(heading,Vector3.up);
                var yaw=Quaternion.Angle(facing,target);
                facing=Quaternion.RotateTowards(facing,target,Mathf.Max(0,yaw-36f));
            }
            var height=Mathf.Clamp((eyes.y-.008f)/(modelEyeCentre.y+.026f),.68f,1.23f);
            studioBody.localScale=new Vector3(BodyWidth,height,BodyWidth);
            var refPoint=Vector3.Scale(modelEyeCentre,studioBody.localScale);
            studioBody.SetPositionAndRotation(eyes-facing*refPoint,facing);
            var trunk=avatarHead.worldToLocalMatrix*studioBody.localToWorldMatrix*Matrix4x4.Translate(modelEyeCentre);
            studioFace.SetMatrix(TrunkInHead,trunk);
            studioFace.SetMatrix(TrunkNormal,trunk.inverse.transpose);
            var feet=studioBody.TransformPoint(new Vector3(-.032f,0,.056f));
            feet.y=.009f;
            studioContact.SetPositionAndRotation(feet,facing*Quaternion.Euler(90,0,0));
        }
    }
}
