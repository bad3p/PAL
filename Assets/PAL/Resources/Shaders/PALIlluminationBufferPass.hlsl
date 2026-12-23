//
// POLYGONAL AREA LIGHTS
// The MIT License (MIT)
// Copyright (c) 2016-2017 ALEXANDER PETRYAEV
//
// URP pass of Hidden/PALIlluminationBuffer: encodes the summed area light intensity into RGBA8.
// Include PAL.hlsl (or PALGL.hlsl) before this file.
//

#ifndef __PAL_ILLUMINATION_BUFFER_PASS_HLSL_INCLUDED__
#define __PAL_ILLUMINATION_BUFFER_PASS_HLSL_INCLUDED__

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

float _IlluminationScale;

struct PALIlluminationBufferAttributes 
{
	float4 positionOS : POSITION;
	float3 normalOS   : NORMAL;
};

struct PALIlluminationBufferVaryings 
{
	float4 positionCS : SV_POSITION;
	float3 positionWS : TEXCOORD0;
	float3 normalWS   : TEXCOORD1;
};

// same encoding as UnityCG.cginc EncodeFloatRGBA, decoded on the CPU by IrradianceTransfer
float4 PALEncodeFloatRGBA(float v)
{
	float4 enc = float4( 1.0, 255.0, 65025.0, 16581375.0 ) * v;
	enc = frac( enc );
	enc -= enc.yzww * ( 1.0/255.0 );
	return enc;
}

PALIlluminationBufferVaryings PALIlluminationBufferVert(PALIlluminationBufferAttributes v) 
{
	PALIlluminationBufferVaryings o;
	o.positionWS = TransformObjectToWorld( v.positionOS.xyz );
	o.positionCS = TransformWorldToHClip( o.positionWS );
	o.normalWS = TransformObjectToWorldDir( v.normalOS, false );
	return o;
}

float4 PALIlluminationBufferFrag(PALIlluminationBufferVaryings i) : SV_Target  
{
	float3 worldNormal = normalize( i.normalWS );
	float intensity = PALDiffuseIntensity( i.positionWS, worldNormal );
	return PALEncodeFloatRGBA( clamp( intensity * _IlluminationScale, 0, 0.9999999 ) );
}

#endif
