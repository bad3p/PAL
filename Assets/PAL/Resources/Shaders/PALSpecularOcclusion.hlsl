//
// POLYGONAL AREA LIGHTS
// The MIT License (MIT)
// Copyright (c) 2016-2017 ALEXANDER PETRYAEV
//
// Screen-space occlusion of the buffered area light specular.
//
// PALBufferedSpecularContribution evaluates a polygon's specular lobe along one ray: the mirror reflection R of the
// view direction, from the shaded position P to the point Q where R meets the polygon's plane. When opaque geometry
// stands between P and Q that reflection cannot be seen, so the segment P->Q is marched in screen space against the
// camera depth texture, and the polygon's specular is masked where the ray passes behind a depth buffer fragment
// (ray depth within [fragment depth, fragment depth + thickness]).
//
// It needs the whole opaque scene in _CameraDepthTexture *before* the shading pass. PALDeferredFeature
// (SpecularOcclusion) requests that (on the Forward path it means a depth prepass) and sets
// _PALSpecularOcclusionParams; while x is 0 (never set) the march is skipped and nothing samples the depth texture.
//
// A shader that also includes GBufferInput.hlsl must include it before PAL.hlsl / PALGL.hlsl: GBufferInput.hlsl
// declares _CameraDepthTexture without the include guard DeclareDepthTexture.hlsl uses.
//

#ifndef __PAL_SPECULAR_OCCLUSION_HLSL_INCLUDED__
#define __PAL_SPECULAR_OCCLUSION_HLSL_INCLUDED__

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

#if !defined(UNIVERSAL_GBUFFERINPUT_INCLUDED) || defined(GBUFFER_FBFETCH_AVAILABLE)
	#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
#endif

// x: march samples per polygon (0 = off)
// y: thickness assumed behind every depth buffer fragment (world units)
// z: the march stops this far in front of the light's plane (units of the polygon circumradius), so the emitter's
//    own geometry, which lies in that plane and is in the depth buffer as well, does not occlude its own light
// w: frame index, varies the per-pixel jitter of the march over time (for TAA)
float4 _PALSpecularOcclusionParams;

#define PAL_SPECULAR_OCCLUSION_MAX_STEPS 32

// eye depth (positive, world units) of a raw depth buffer value
float PALSceneEyeDepth(float rawDepth)
{
	return unity_OrthoParams.w == 0 ? LinearEyeDepth( rawDepth, _ZBufferParams ) : LinearDepthToEyeDepth( rawDepth );
}

// texel of the camera depth texture covering a clip space position: the pixel the position rasterizes to in the
// current target (as its SV_Position would be), mapped to the depth texture the way URP maps SV_Position to screen UVs
float2 PALClipToDepthTexel(float4 positionCS)
{
	float2 ndc = positionCS.xy / positionCS.w;
	#if UNITY_UV_STARTS_AT_TOP
		ndc.y = -ndc.y;
	#endif
	float2 screenSize = GetScaledScreenParams().xy;
	return GetNormalizedScreenSpaceUV( ( ndc * 0.5 + 0.5 ) * screenSize ) * screenSize;
}

// Visibility (0 = occluded, 1 = visible) of an area light's specular reflection along the segment from positionWS to
// targetWS, the reflection ray's hit on the polygon's plane lightPlane (xyz normal, w offset; positionWS lies on the
// emitting side), lightCircumradius the polygon's circumradius.
float PALSpecularOcclusion(float3 positionWS, float3 normalWS, float3 targetWS, float4 lightPlane, float lightCircumradius)
{
	int numSteps = min( (int)_PALSpecularOcclusionParams.x, PAL_SPECULAR_OCCLUSION_MAX_STEPS );
	if( numSteps <= 0 )
	{
		return 1;
	}

	float thickness = _PALSpecularOcclusionParams.y;
	float lightMargin = _PALSpecularOcclusionParams.z * lightCircumradius;

	// the march ends lightMargin in front of the light's plane
	float positionToPlane = dot( lightPlane.xyz, positionWS ) + lightPlane.w;
	if( positionToPlane <= lightMargin )
	{
		return 1;
	}
	float3 endWS = lerp( positionWS, targetWS, 1 - lightMargin / positionToPlane );

	// and starts two pixel footprints off the surface, so it does not run into the shaded fragment's own depth
	float3 positionVS = TransformWorldToView( positionWS );
	float pixelFootprint = ( unity_OrthoParams.w == 0 ? -positionVS.z : 1 ) * 2 / ( abs( UNITY_MATRIX_P._m11 ) * GetScaledScreenParams().y );
	float3 startVS = TransformWorldToView( positionWS + normalWS * ( 2 * pixelFootprint ) );
	float3 endVS = TransformWorldToView( endWS );

	// eye depths; a ray heading back towards the camera is cut at the near plane
	float nearDepth = _ProjectionParams.y;
	float startDepth = -startVS.z;
	float endDepth = -endVS.z;
	if( startDepth <= nearDepth )
	{
		return 1;
	}
	if( endDepth < nearDepth )
	{
		endVS = lerp( startVS, endVS, 0.999 * ( startDepth - nearDepth ) / ( startDepth - endDepth ) );
		endDepth = -endVS.z;
	}

	// clip space and eye depth are both linear along the segment: interpolate them, divide per sample
	float4 startCS = TransformWViewToHClip( startVS );
	float4 endCS = TransformWViewToHClip( endVS );

	float2 screenSize = GetScaledScreenParams().xy;
	float jitter = InterleavedGradientNoise( PALClipToDepthTexel( startCS ), (int)_PALSpecularOcclusionParams.w );
	float stepSize = 1.0 / numSteps;
	float previousDepth = startDepth;

	[loop]
	for( int i=0; i<numSteps; i++ )
	{
		float s = ( i + jitter ) * stepSize;
		float4 sampleCS = lerp( startCS, endCS, s );
		float sampleDepth = lerp( startDepth, endDepth, s );

		float2 texel = PALClipToDepthTexel( sampleCS );
		if( any( texel < 0 ) || any( texel >= screenSize ) )
		{
			// off screen: nothing more to test against, the rest of the ray counts as unoccluded
			break;
		}

		float sceneDepth = PALSceneEyeDepth( LOAD_TEXTURE2D_X( _CameraDepthTexture, uint2( texel ) ).r );

		// this step of the ray spans [previousDepth, sampleDepth]: occluded if that overlaps the slab the fragment is
		// assumed to fill, [sceneDepth, sceneDepth + thickness]
		if( max( previousDepth, sampleDepth ) > sceneDepth * 1.001 && min( previousDepth, sampleDepth ) < sceneDepth + thickness )
		{
			return 0;
		}

		previousDepth = sampleDepth;
	}

	return 1;
}

#endif
