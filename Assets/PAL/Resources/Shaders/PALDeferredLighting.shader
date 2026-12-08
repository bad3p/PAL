//
// POLYGONAL AREA LIGHTS
// The MIT License (MIT)
// Copyright (c) 2016-2017 ALEXANDER PETRYAEV
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is furnished
// to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
// INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
// PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
// HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
// OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
// SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
//

// Area light diffuse for the URP Deferred path (drawn by PALDeferredFeature).
Shader "Hidden/PALDeferredLighting" 
{
	SubShader 
	{
		Tags { "RenderPipeline"="UniversalPipeline" }

		Pass 
		{
			Name "PALDeferredLighting"
			ZWrite Off
			ZTest Always
			Cull Off
			Blend One One

			HLSLPROGRAM
			#pragma target 3.5
			#pragma vertex PALDeferredVert
			#pragma fragment PALDeferredLightingFrag
			#pragma exclude_renderers glcore gles3
			#pragma multi_compile _ _PAL_PROJECTION_WEIGHTED
			#pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

			// before PAL.hlsl: it declares _CameraDepthTexture, which PALSpecularOcclusion.hlsl then reuses
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferInput.hlsl"
			#include "PAL.hlsl"
			#include "PALDeferredPass.hlsl"
			ENDHLSL
		}
	}

	SubShader 
	{
		Tags { "RenderPipeline"="UniversalPipeline" }

		Pass 
		{
			Name "PALDeferredLighting"
			ZWrite Off
			ZTest Always
			Cull Off
			Blend One One

			HLSLPROGRAM
			#pragma target 3.5
			#pragma vertex PALDeferredVert
			#pragma fragment PALDeferredLightingFrag
			#pragma only_renderers glcore gles3
			#pragma multi_compile _ _PAL_PROJECTION_WEIGHTED
			#pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

			// before PALGL.hlsl: it declares _CameraDepthTexture, which PALSpecularOcclusion.hlsl then reuses
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferInput.hlsl"
			#include "PALGL.hlsl"
			#include "PALDeferredPass.hlsl"
			ENDHLSL
		}
	}

	Fallback Off
}
