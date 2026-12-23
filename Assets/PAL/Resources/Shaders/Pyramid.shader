Shader "Pyramid"
{
    Properties
    {
        _Edge0 ("Edge0", Vector) = (1.0, 0.0, 0.0, 0.0)
        _Edge1 ("Edge1", Vector) = (0.0, 1.0, 0.0, 0.0)
        _Edge2 ("Edge2", Vector) = (0.0, 0.0, 1.0, 0.0)
        _MainTex ("Base (RGB)", 2D) = "white" {}        
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Off
        LOD 100

        Pass
        {
            Name "Scalar"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {                
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            float4 _Edge0;
            float4 _Edge1;
            float4 _Edge2;

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = ComputeScreenPos (o.vertex).xy;
                UNITY_TRANSFER_FOG(o,o.vertex);
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float x = i.uv.x * 2.0;
                float y = i.uv.y * 2.0;
                
                float3 G = (_Edge0.xyz + _Edge1.xyz * x + _Edge2.xyz * y)/3;
                float3 N = cross( _Edge1.xyz * x - _Edge0.xyz, _Edge2.xyz * y - _Edge0.xyz );
                
                float3 NG = normalize( G );
                float3 NN = normalize( N );
                
                float dotNGNN = dot( NG, NN );
                
                float4 result = float4( dotNGNN, dotNGNN, dotNGNN, 1 );
                /*
                if( dotNGNN < 0.5 )
                {
                    result.rgb *= float3(0,0,1);
                }
                else if( dotNGNN < 0.707 )
                {
                    result.rgb *= float3(0,1,0);
                }
                else if( dotNGNN < 0.9 )
                {
                    result.rgb *= float3(1,1,0);
                }
                else if( dotNGNN < 0.99 )
                {
                    result.rgb *= float3(1,0,0);
                }
                */
                return result;
            }
            ENDCG
        }
        
        Pass
        {
            Name "Gradient"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {                
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            sampler2D_float _MainTex;
			float4          _MainTex_ST;
			float4          _MainTex_TexelSize; 

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = ComputeScreenPos (o.vertex).xy;
                UNITY_TRANSFER_FOG(o,o.vertex);
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float scalar = tex2D( _MainTex, i.uv );
                
                float dScalarDx = ddx(scalar);
                float dScalarDy = ddy(scalar);
                
                return float4( dScalarDx/_MainTex_TexelSize.x, dScalarDy/_MainTex_TexelSize.y, 0, 1 );
            }
            ENDCG
        }
    }
}
