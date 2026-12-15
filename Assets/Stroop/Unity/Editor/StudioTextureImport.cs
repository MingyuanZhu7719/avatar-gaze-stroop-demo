#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace AvatarStroop.Unity.Editor
{
    public sealed class StudioTextureImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if(!assetPath.StartsWith("Assets/Stroop/Unity/Resources/Studio/",StringComparison.Ordinal)) return;
            var t=(TextureImporter)assetImporter;
            t.sRGBTexture=true;
            t.mipmapEnabled=true;
            t.filterMode=FilterMode.Trilinear;
            t.anisoLevel=4;
            t.maxTextureSize=4096;
            t.textureCompression=TextureImporterCompression.CompressedHQ;
            if(assetPath.EndsWith("/SnowPeaks.jpg",StringComparison.Ordinal))
                t.wrapMode=TextureWrapMode.Clamp;
            if(assetPath.EndsWith("/Irradiance.png",StringComparison.Ordinal))
            {
                t.textureCompression=TextureImporterCompression.Uncompressed;
                t.npotScale=TextureImporterNPOTScale.None;
                t.wrapMode=TextureWrapMode.Clamp;
            }
            if(assetPath.EndsWith("/Hair.png",StringComparison.Ordinal))
            {
                t.alphaIsTransparency=true;
                t.mipMapsPreserveCoverage=true;
                t.alphaTestReferenceValue=.35f;
            }
        }
    }
}
#endif
