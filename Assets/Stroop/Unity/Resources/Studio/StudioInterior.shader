Shader "AvatarStroop/StudioInterior"
{
    Properties
    {
        _Color("Exposure",Color)=(1,1,1,1)
        _Light("Baked diffuse",2D)="gray"{}
        _Wood("Veneer",2D)="gray"{}
        _Floor("Floor",2D)="gray"{}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _Wood, _Light, _Floor;
            half4 _Color;

            struct surface
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float2 lightUV : TEXCOORD1;
                float4 gi : TEXCOORD2;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct interpolators
            {
                float4 vertex : SV_POSITION;
                float4 uv : TEXCOORD0;
                float4 gi : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                half3 normal : TEXCOORD3;
                fixed4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            interpolators vert(surface v)
            {
                interpolators o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(interpolators,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = float4(v.uv,v.lightUV);
                o.gi = v.gi;
                o.color = v.color;
                o.positionWS = mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                return o;
            }
            half3 srgb(half3 rgb)
            {
                #ifdef UNITY_COLORSPACE_GAMMA
                return rgb;
                #else
                return LinearToGammaSpace(rgb);
                #endif
            }
            fixed4 frag(interpolators i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 c = i.color.rgb;
                float kind = i.gi.w;
                if (kind > 3.5 && kind < 4.5) return half4(c,1);
                half3 diffuse = i.gi.xyz;
                if (i.uv.z >= 0)
                {
                    half3 light = tex2D(_Light,i.uv.zw).rgb;
                    #ifdef UNITY_COLORSPACE_GAMMA
                    light = GammaToLinearSpace(light);
                    #endif
                    diffuse = light*8;
                }
                if (kind > .5 && kind < 1.5)
                {
                    half3 sampleWood = srgb(tex2D(_Wood,i.uv.xy).rgb);
                    c *= lerp(1.0, sampleWood/half3(.634,.496,.344),.78);
                }
                if (kind > 1.5 && kind < 2.5)
                {
                    half3 sampleFloor = srgb(tex2D(_Floor,i.uv.xy).rgb);
                    c *= sampleFloor/half3(.610,.503,.414);
                }
                if (kind > 2.5)
                {
                    half thread = srgb(tex2D(_Wood, i.uv.xy * float2(3.5,6.7)).rgb).g;
                    c *= 1 + (thread-.50) * (kind<3.5 ? .39 : .15);
                }
                float3 norm = normalize(i.normal);
                half3 view = normalize(UnityWorldSpaceViewDir(i.positionWS));
                half fresnel = pow(1-saturate(abs(dot(view,norm))),4);
                half3 reflection = reflect(-view,norm);
                half window = smoothstep(.57,.97,-reflection.x) * saturate(.85 + reflection.y);
                half sheen = kind < 2.5 ? (.014+.095*fresnel) * (.18+window) : .003;
                half3 lightLinear = max(0, diffuse) * .92 + half3(.037,.046,.052);
                half3 color = GammaToLinearSpace(saturate(c))*lightLinear + sheen*half3(.77,.89,1);
                // A gentle shoulder keeps the sunlit surfaces below the task white.
                color = color * (1.13/(1+.51*max(color.r,max(color.g,color.b))));
                #ifdef UNITY_COLORSPACE_GAMMA
                    color = LinearToGammaSpace(color);
                #endif
                return half4(saturate(color * _Color.rgb),1);
            }
            ENDCG
        }
    }
}
