Shader "AvatarStroop/StudioPerson"
{
    Properties
    {
        _MainTex("Diffuse",2D)="white"{}
        _Color("Tint",Color)=(1,1,1,1)
        _Surface("Surface",Float)=0
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            AlphaToMask On
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            half4 _Color;
            float _Surface;
            float4x4 _TrunkInHead, _TrunkNormal;
            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float2 neck : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 p : TEXCOORD1;
                half3 normal : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                if (_Surface == 5)
                {
                    v.vertex = lerp(v.vertex,mul(_TrunkInHead,v.vertex),v.neck.x);
                    v.normal = normalize(lerp(v.normal,mul((float3x3)_TrunkNormal,v.normal),v.neck.x));
                }
                o.pos = UnityObjectToClipPos(v.vertex);
                o.p = mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                return o;
            }
            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 tex=tex2D(_MainTex,i.uv);
                half alpha=1;
                if (_Surface == 2)
                {
                    clip(tex.a-.28);
                    alpha=saturate(tex.a*2.8-.60);
                }
                #ifndef UNITY_COLORSPACE_GAMMA
                tex.rgb=LinearToGammaSpace(tex.rgb);
                #endif
                half3 n=normalize(i.normal);
                half3 v=normalize(UnityWorldSpaceViewDir(i.p));
                half3 key=normalize(float3(-.8,.75,-.23));
                half k=saturate((dot(n,key)+.34)*.74);
                half sky=saturate(n.y*.5+.5);
                half3 fill=lerp(half3(.66,.57,.49),half3(.91,.87,.84),sky);
                half3 light=fill+k*half3(.31,.34,.36)+saturate(dot(n,normalize(float3(.58,.53,.61))))*.18;
                half rim=pow(1.0-saturate(dot(n,v)),3);
                half spec=saturate(dot(n,normalize(v+key)));
                half3 c = tex.rgb * _Color.rgb;
                if (_Surface == 3)
                {
                    // Use the model's own independently tracked eyeball UVs.
                    // A small window catchlight helps make the iris legible.
                    c = saturate((c-.36)*1.07+.32);
                    c = c * (.78+.18*k) + pow(spec,100)*.38;
                }
                else
                {
                    if (_Surface == 1 || _Surface == 5)
                    {
                        light += half3(.080,.058,.043);
                        c = c*light + .062*pow(spec,18)+.055*rim;
                    }
                    else if (_Surface == 2)
                        c = c * light + .043*pow(spec,8) + .045*rim;
                    else if (_Surface == 4)
                    {
                        // Plain knit fabric leaves the observer free of logos.
                        half weave=sin(i.uv.x*880)*sin(i.uv.y*1100)*saturate(1-fwidth(i.uv.x)*310);
                        c = half3(.193,.261,.332) * light * (.98+.054*weave)
                          + .048*rim + .033*pow(spec,12);
                    }
                    else c = c * light + .043*rim + .024*pow(spec,10);
                }
                c *= lerp(.65,1,smoothstep(.005,.245,i.p.y));
                #ifndef UNITY_COLORSPACE_GAMMA
                    c = GammaToLinearSpace(saturate(c));
                #endif
                return half4(saturate(c),alpha);
            }
            ENDCG
        }
    }
}
