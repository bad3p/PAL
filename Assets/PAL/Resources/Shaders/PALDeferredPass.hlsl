//
// POLYGONAL AREA LIGHTS
// The MIT License (MIT)
// Copyright (c) 2016-2017 ALEXANDER PETRYAEV
//
// URP deferred passes: full-screen triangles drawn by PALDeferredFeature after the
// deferred lights, adding area light diffuse (PALDeferredLighting) and specular
// (PALDeferredReflections) to the lit color buffer. Reads the URP GBuffers.
// Include GBufferInput.hlsl, then PAL.hlsl (or PALGL.hlsl), before this file: GBufferInput.hlsl declares
// _CameraDepthTexture, which PALSpecularOcclusion.hlsl (included by PAL.hlsl) then reuses instead of redeclaring.
//

#ifndef __PAL_DEFERRED_PASS_HLSL_INCLUDED__
#define __PAL_DEFERRED_PASS_HLSL_INCLUDED__

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferInput.hlsl"

struct PALDeferredVaryings
{
	float4 positionCS : SV_POSITION;
	float2 uv         : TEXCOORD0;
};

PALDeferredVaryings PALDeferredVert(uint vertexID : SV_VertexID)
{
	PALDeferredVaryings o;
	o.positionCS = GetFullScreenTriangleVertexPosition( vertexID );
	o.uv = GetFullScreenTriangleTexCoord( vertexID );
	return o;
}

// false for background pixels
bool PALReadGBuffer(PALDeferredVaryings i, out GBufferData gBufferData, out float3 positionWS)
{
	gBufferData = UnpackGBuffers( uint2( i.positionCS.xy ) );
	positionWS = 0;

	float depth = gBufferData.depth;
	#if UNITY_REVERSED_Z
		if( depth <= 0.0 ) return false;
	#else
		if( depth >= 1.0 ) return false;
		depth = lerp( UNITY_NEAR_CLIP_VALUE, 1, depth );
	#endif

	positionWS = ComputeWorldSpacePosition( i.uv, depth, UNITY_MATRIX_I_VP );
	return true;
}

// diffuse: area light irradiance times the diffuse color (albedo * (1 - reflectivity))
half4 PALDeferredLightingFrag(PALDeferredVaryings i) : SV_Target
{
	GBufferData gBufferData;
	float3 positionWS;
	if( !PALReadGBuffer( i, gBufferData, positionWS ) )
	{
		discard;
	}

	BRDFData brdfData = GBufferDataToBRDFData( gBufferData );
	return half4( brdfData.diffuse * PALDiffuseContribution( positionWS, gBufferData.normalWS ).xyz, 0 );
}

// specular: buffered area light reflections, phong exponent from smoothness
half4 PALDeferredReflectionsFrag(PALDeferredVaryings i) : SV_Target
{
	GBufferData gBufferData;
	float3 positionWS;
	if( !PALReadGBuffer( i, gBufferData, positionWS ) || ( gBufferData.materialFlags & kMaterialFlagSpecularHighlightsOff ) != 0 )
	{
		discard;
	}

	BRDFData brdfData = GBufferDataToBRDFData( gBufferData );
	float3 worldNormal = gBufferData.normalWS;
	float3 eyeVec = normalize( positionWS - _WorldSpaceCameraPos );
	float3 worldRefl = reflect( -eyeVec, worldNormal );
	float3 specular = PALBufferedSpecularContribution( positionWS, worldNormal, eyeVec, worldRefl, gBufferData.smoothness * 100 ).xyz;
	return half4( brdfData.reflectivity * specular, 0 );
}

#endif
