//
// POLYGONAL AREA LIGHTS
// The MIT License (MIT)
// Copyright (c) 2016-2017 ALEXANDER PETRYAEV
//
// URP passes of the PAL/Opaque shader.
// Include PAL.hlsl (or PALGL.hlsl) before this file.
//

#ifndef __PAL_OPAQUE_PASSES_HLSL_INCLUDED__
#define __PAL_OPAQUE_PASSES_HLSL_INCLUDED__

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

TEXTURE2D(_MainTex);    SAMPLER(sampler_MainTex);
TEXTURE2D(_NormalMap);  SAMPLER(sampler_NormalMap);

// identical in all passes to stay SRP Batcher compatible
CBUFFER_START(UnityPerMaterial)
	float4 _MainTex_ST;
	float  _PhongExponent;
	float  _SpecularScale;
CBUFFER_END

struct PALOpaqueAttributes
{
	float4 positionOS : POSITION;
	float3 normalOS   : NORMAL;
	float4 tangentOS  : TANGENT;
	float2 texcoord   : TEXCOORD0;
};

//
// UniversalForwardOnly
//

struct PALOpaqueVaryings
{
	float4 positionCS : SV_POSITION;
	float2 uv         : TEXCOORD0;
	float3 positionWS : TEXCOORD1;
	float3 normalWS   : TEXCOORD2;
	#if defined(_PAL_BUMPY)
		float3 tangentWS   : TEXCOORD3;
		float3 bitangentWS : TEXCOORD4;
	#endif
	half   fogFactor  : TEXCOORD5;
};

PALOpaqueVaryings PALOpaqueForwardVert(PALOpaqueAttributes v)
{
	PALOpaqueVaryings o = (PALOpaqueVaryings)0;

	VertexPositionInputs positionInputs = GetVertexPositionInputs( v.positionOS.xyz );
	VertexNormalInputs normalInputs = GetVertexNormalInputs( v.normalOS, v.tangentOS );

	o.positionCS = positionInputs.positionCS;
	o.positionWS = positionInputs.positionWS;
	o.uv = TRANSFORM_TEX( v.texcoord, _MainTex );
	o.normalWS = normalInputs.normalWS;
	#if defined(_PAL_BUMPY)
		o.tangentWS = normalInputs.tangentWS;
		o.bitangentWS = normalInputs.bitangentWS;
	#endif
	o.fogFactor = ComputeFogFactor( positionInputs.positionCS.z );
	return o;
}

float4 PALOpaqueForwardFrag(PALOpaqueVaryings i) : SV_Target
{
	float4 result = SAMPLE_TEXTURE2D( _MainTex, sampler_MainTex, i.uv );

	#if defined(_PAL_ALBEDO)
		return result;
	#else
		#if defined(_PAL_BUMPY)
			float3 tangentSpaceNormal = UnpackNormal( SAMPLE_TEXTURE2D( _NormalMap, sampler_NormalMap, i.uv ) );
			float3 worldNormal = normalize( TransformTangentToWorld( tangentSpaceNormal, float3x3( i.tangentWS, i.bitangentWS, i.normalWS ) ) );
		#else
			float3 worldNormal = normalize( i.normalWS );
		#endif

		float3 areaLightDiffuse = PALDiffuseContribution( i.positionWS, worldNormal ).xyz;

		#if defined(_PAL_SPECULAR)
			// Schlick Fresnel: _SpecularScale is the reflectance at normal incidence (F0)
			float NoV = saturate( dot( worldNormal, GetWorldSpaceNormalizeViewDir( i.positionWS ) ) );
			float fresnel = _SpecularScale + ( 1.0 - _SpecularScale ) * pow( 1.0 - NoV, 5.0 );
			// energy conservation: the part of the area lights' energy reflected specularly is not diffused.
			// Ambient is left alone, since there are no environment reflections to carry its reflected part.
			areaLightDiffuse *= 1.0 - fresnel;
		#endif

		// ambient (spherical harmonics, i.e. RenderSettings ambient) + polygonal area lights
		result.xyz *= ( SampleSH( worldNormal ) + areaLightDiffuse );

		#if defined(_PAL_SPECULAR)
			float3 worldViewDir = GetWorldSpaceViewDir( i.positionWS );
			float3 worldRefl = reflect( worldViewDir, worldNormal );
			result.xyz += fresnel * PALBufferedSpecularContribution( i.positionWS, worldNormal, worldViewDir, worldRefl, _PhongExponent ).xyz;
		#endif

		result.xyz = MixFog( result.xyz, i.fogFactor );
		return result;
	#endif
}

//
// DepthOnly
//

struct PALOpaqueDepthVaryings
{
	float4 positionCS : SV_POSITION;
};

PALOpaqueDepthVaryings PALOpaqueDepthOnlyVert(PALOpaqueAttributes v)
{
	PALOpaqueDepthVaryings o;
	o.positionCS = TransformObjectToHClip( v.positionOS.xyz );
	return o;
}

half PALOpaqueDepthOnlyFrag(PALOpaqueDepthVaryings i) : SV_Target
{
	return i.positionCS.z;
}

//
// DepthNormalsOnly
//

struct PALOpaqueDepthNormalsVaryings
{
	float4 positionCS : SV_POSITION;
	float2 uv         : TEXCOORD0;
	float3 normalWS   : TEXCOORD1;
	#if defined(_PAL_BUMPY)
		float3 tangentWS   : TEXCOORD2;
		float3 bitangentWS : TEXCOORD3;
	#endif
};

PALOpaqueDepthNormalsVaryings PALOpaqueDepthNormalsVert(PALOpaqueAttributes v)
{
	PALOpaqueDepthNormalsVaryings o = (PALOpaqueDepthNormalsVaryings)0;
	VertexNormalInputs normalInputs = GetVertexNormalInputs( v.normalOS, v.tangentOS );
	o.positionCS = TransformObjectToHClip( v.positionOS.xyz );
	o.uv = TRANSFORM_TEX( v.texcoord, _MainTex );
	o.normalWS = normalInputs.normalWS;
	#if defined(_PAL_BUMPY)
		o.tangentWS = normalInputs.tangentWS;
		o.bitangentWS = normalInputs.bitangentWS;
	#endif
	return o;
}

half4 PALOpaqueDepthNormalsFrag(PALOpaqueDepthNormalsVaryings i) : SV_Target
{
	#if defined(_PAL_BUMPY)
		float3 tangentSpaceNormal = UnpackNormal( SAMPLE_TEXTURE2D( _NormalMap, sampler_NormalMap, i.uv ) );
		float3 worldNormal = normalize( TransformTangentToWorld( tangentSpaceNormal, float3x3( i.tangentWS, i.bitangentWS, i.normalWS ) ) );
	#else
		float3 worldNormal = normalize( i.normalWS );
	#endif
	#if defined(_GBUFFER_NORMALS_OCT)
		float2 octNormalWS = PackNormalOctQuadEncode( worldNormal );
		float2 remappedOctNormalWS = saturate( octNormalWS * 0.5 + 0.5 );
		return half4( PackFloat2To888( remappedOctNormalWS ), 0.0 );
	#else
		return half4( NormalizeNormalPerPixel( worldNormal ), 0.0 );
	#endif
}

#endif
