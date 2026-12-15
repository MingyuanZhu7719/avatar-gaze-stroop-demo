Shader "AvatarStroop/StudioWindow"
{
    Properties
    {
        _Color("Glass",Color)=(1,1,1,1)
        _MainTex("Daylight",2D)="white"{}
        _Heading("Orientation",Float)=.5
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+1" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            half4 _Color;
            float _Heading;
            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld,v.vertex).xyz;
                return o;
            }
            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 d=normalize(i.world-_WorldSpaceCameraPos.xyz);
                float2 uv = float2(atan2(d.z,-d.x), 2*asin(clamp(d.y,-1,1)))*(.58/UNITY_PI) + float2(_Heading,.59);
                half3 c = tex2D(_MainTex,uv).rgb;
                c = lerp(c,half3(.79,.865,.90),.075);
                return half4(saturate(c*_Color.rgb),1);
            }
            ENDCG
        }
    }
}
