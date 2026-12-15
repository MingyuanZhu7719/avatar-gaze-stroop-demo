using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace AvatarStroop.Unity
{
    public sealed partial class WorldSpaceExperimentView
    {
        // GeometryVersion names the shared tracking coordinate system. It must
        // remain stable for earlier trajectory files. The visible surfaces and
        // their AOI proxies have a separate, recorded version.
        public const string PilotSceneVersion = AvatarStroop.Core.PilotConfiguration.PresentationVersion;
        readonly List<Mesh> studioMeshes = new List<Mesh>();
        Transform studioRoot, studioBoard;

        static T StudioAsset<T>(string key) where T : UnityEngine.Object
        {
            var asset = Resources.Load<T>("Studio/" + key);
            if (asset == null) throw new InvalidOperationException("Missing studio asset " + key);
            return asset;
        }

        Material StudioMaterial(string shader, string texture = null)
        {
            var m = NewMaterial(StudioAsset<Shader>(shader), Color.white);
            if (texture != null) m.mainTexture = StudioAsset<Texture2D>(texture);
            return m;
        }

        static Vector3 ReadVector(BinaryReader input)
        {
            return new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
        }

        static BinaryReader StudioReader(string path, string signature)
        {
            var data = StudioAsset<TextAsset>(path).bytes;
            if (data.Length < 12 || System.Text.Encoding.ASCII.GetString(data,0,4) != signature)
                throw new InvalidDataException("Unrecognized studio geometry " + path);
            var input = new BinaryReader(new MemoryStream(data,false));
            input.ReadUInt32();
            return input;
        }

        Mesh ReadStudioMesh(BinaryReader input, string label, bool interior, Vector3 centre,
            bool articulated = false)
        {
            int n = input.ReadInt32(), count = input.ReadInt32();
            if (n <= 0 || n >= 65536 || count <= 0 || count > 450000 || count % 3 != 0)
                throw new InvalidDataException("Invalid vertex count for " + label);
            var pos = new Vector3[n];
            var normal = new Vector3[n];
            var uv = new Vector2[n];
            var uv2 = interior || articulated ? new Vector2[n] : null;
            var tints = interior ? new Color32[n] : null;
            var gi = interior ? new List<Vector4>(n) : null;
            for (int i=0; i<n; ++i)
            {
                pos[i] = ReadVector(input)-centre;
                normal[i] = ReadVector(input);
                uv[i] = new Vector2(input.ReadSingle(),input.ReadSingle());
                if (interior)
                {
                    uv2[i] = new Vector2(input.ReadSingle(),input.ReadSingle());
                    var c = ReadVector(input);
                    tints[i] = new Color(c.x,c.y,c.z);
                    float kind = input.ReadSingle();
                    var irradiance = ReadVector(input);
                    gi.Add(new Vector4(irradiance.x, irradiance.y, irradiance.z, kind));
                }
                else
                {
                    float headWeight = input.ReadSingle();
                    if (articulated) uv2[i].x = 1-Mathf.Clamp01(headWeight);
                }
            }
            var indices = new int[count];
            for (int k=0; k<count; ++k)
            {
                indices[k] = input.ReadUInt16();
                if (indices[k] >= n) throw new InvalidDataException("Invalid index in " + label);
            }
            var mesh = new Mesh { name=label, vertices=pos, normals=normal, uv=uv, triangles=indices };
            if (uv2 != null) mesh.uv2=uv2;
            if (interior) { mesh.colors32=tints; mesh.SetUVs(2,gi); }
            studioMeshes.Add(mesh);
            return mesh;
        }

        static void SetupStudioRenderer(Renderer r, Material m)
        {
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        static MeshRenderer StudioSurface(Transform parent, Mesh mesh, Material m)
        {
            var node = Child(mesh.name,parent,Vector3.zero);
            node.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r = node.gameObject.AddComponent<MeshRenderer>();
            SetupStudioRenderer(r,m);
            return r;
        }

        void LoadPilotStudio()
        {
            if (studioRoot != null) return;
            var room = contentRoot.Find("ClassroomEnvironment");
            var board = studioBoard = room.Find("Whiteboard");
            // Keep the existing writing surface, hit targets and witnesses.
            // The integrated millwork includes the other pieces of the stand.
            foreach (Transform part in room)
                if (part != board) part.gameObject.SetActive(false);
            foreach (Transform part in board)
                if (part.name != "WritingArea") part.gameObject.SetActive(false);
            studioRoot = Child("SeminarRoom",room,Vector3.zero);
            var m = StudioMaterial("StudioInterior");
            m.SetTexture("_Wood",StudioAsset<Texture2D>("Room/oak_veneer_01"));
            m.SetTexture("_Floor",StudioAsset<Texture2D>("Room/wood_floor"));
            m.SetTexture("_Light",StudioAsset<Texture2D>("Room/Irradiance"));
            foreach(bool stand in new[]{false,true})
            {
                using(var input = StudioReader(stand?"Room/Board":"Room/Studio","SEM1"))
                {
                    var shell = ReadStudioMesh(input,stand?"Board stand":"Room interior",true,
                        stand?BoardPosition:Vector3.zero);
                    if (input.BaseStream.Position != input.BaseStream.Length)
                        throw new InvalidDataException("Unexpected room mesh data");
                    StudioSurface(stand?board:studioRoot,shell,m);
                    shell.UploadMeshData(true);
                }
            }
            var outdoors = Primitive("Alpine daylight",PrimitiveType.Quad,studioRoot,
                new Vector3(-6.2f,1.68f,.7f),new Vector3(36,22,1),Color.white);
            outdoors.transform.localRotation = Quaternion.Euler(0,90,0);
            SetupStudioRenderer(outdoors.GetComponent<MeshRenderer>(),StudioMaterial("StudioWindow","Room/SnowPeaks"));
            LoadStudioPerson();
        }

        void ReleaseStudioMeshes()
        {
            foreach(var part in studioMeshes)
                if (part!=null)
                {
                    if (Application.isPlaying) Destroy(part);
                    else DestroyImmediate(part);
                }
            studioMeshes.Clear();
        }
    }
}
