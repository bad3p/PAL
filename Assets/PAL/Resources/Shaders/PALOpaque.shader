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

Shader "PAL/Opaque"
{
	Properties
	{
		[MainTexture] _MainTex ("Base (RGB)", 2D) = "white" {}
		[Toggle(_PAL_SPECULAR)] _Specular ("Specular", float) = 0
		_PhongExponent ("Phong Exponent", Range(1.0, 100.0)) = 2.0
		// specular reflectance at normal incidence (Schlick Fresnel F0): ~0.04 is a dielectric, 1 is a perfect mirror (no area light diffuse left)
		_SpecularScale ("Specular Scale (F0)", Range(0.0, 1.0)) = 0.04
		[Toggle(_PAL_BUMPY)] _Bumpiness ("Bumpiness", float) = 0
		[Normal] _NormalMap ("Normal map", 2D) = "bump" {}
	}

	// D3D11/12, Vulkan, Metal: polygon data in two large uniform arrays (PAL.hlsl)
	SubShader
	{
		Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
		LOD 100

		Pass
		{
			// forward-only so the pass also renders when the renderer uses the Deferred path
			Name "ForwardLit"
			Tags { "LightMode"="UniversalForwardOnly" }
			ZTest LEqual
			ZWrite On
			Cull Back
			Blend One Zero

			HLSLPROGRAM
			#pragma target 3.0
			#pragma exclude_renderers glcore gles3
			#include "PAL.hlsl"
			#include "PALOpaquePasses.hlsl"
			#pragma vertex PALOpaqueForwardVert
			#pragma fragment PALOpaqueForwardFrag
			#pragma shader_feature_local _PAL_SPECULAR
			#pragma shader_feature_local _PAL_BUMPY
			#pragma multi_compile _ _PAL_PROJECTION_WEIGHTED
			#pragma multi_compile _ _PAL_ALBEDO
			#pragma multi_compile_fog
			ENDHLSL
		}

		Pass
		{
			Name "DepthOnly"
			Tags { "LightMode"="DepthOnly" }
			ZWrite On
			ColorMask R
			Cull Back

			HLSLPROGRAM
			#pragma target 3.0
			#pragma exclude_renderers glcore gles3
			#include "PAL.hlsl"
			#include "PALOpaquePasses.hlsl"
			#pragma vertex PALOpaqueDepthOnlyVert
			#pragma fragment PALOpaqueDepthOnlyFrag
			ENDHLSL
		}

		Pass
		{
			Name "DepthNormalsOnly"
			Tags { "LightMode"="DepthNormalsOnly" }
			ZWrite On
			Cull Back

			HLSLPROGRAM
			#pragma target 3.0
			#pragma exclude_renderers glcore gles3
			#include "PAL.hlsl"
			#include "PALOpaquePasses.hlsl"
			#pragma vertex PALOpaqueDepthNormalsVert
			#pragma fragment PALOpaqueDepthNormalsFrag
			#pragma shader_feature_local _PAL_BUMPY
			#pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
			ENDHLSL
		}
	}

	// OpenGL Core / GLES3: polygon data in separate small uniform arrays (PALGL.hlsl)
	SubShader
	{
		Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
		LOD 100

		Pass
		{
			Name "ForwardLit"
			Tags { "LightMode"="UniversalForwardOnly" }
			ZTest LEqual
			ZWrite On
			Cull Back
			Blend One Zero

			HLSLPROGRAM
			#pragma target 3.0
			#pragma only_renderers glcore gles3
			#include "PALGL.hlsl"
			#include "PALOpaquePasses.hlsl"
			#pragma vertex PALOpaqueForwardVert
			#pragma fragment PALOpaqueForwardFrag
			#pragma shader_feature_local _PAL_SPECULAR
			#pragma shader_feature_local _PAL_BUMPY
			#pragma multi_compile _ _PAL_PROJECTION_WEIGHTED
			#pragma multi_compile _ _PAL_ALBEDO
			#pragma multi_compile_fog
			ENDHLSL
		}

		Pass
		{
			Name "DepthOnly"
			Tags { "LightMode"="DepthOnly" }
			ZWrite On
			ColorMask R
			Cull Back

			HLSLPROGRAM
			#pragma target 3.0
			#pragma only_renderers glcore gles3
			#include "PALGL.hlsl"
			#include "PALOpaquePasses.hlsl"
			#pragma vertex PALOpaqueDepthOnlyVert
			#pragma fragment PALOpaqueDepthOnlyFrag
			ENDHLSL
		}

		Pass
		{
			Name "DepthNormalsOnly"
			Tags { "LightMode"="DepthNormalsOnly" }
			ZWrite On
			Cull Back

			HLSLPROGRAM
			#pragma target 3.0
			#pragma only_renderers glcore gles3
			#include "PALGL.hlsl"
			#include "PALOpaquePasses.hlsl"
			#pragma vertex PALOpaqueDepthNormalsVert
			#pragma fragment PALOpaqueDepthNormalsFrag
			#pragma shader_feature_local _PAL_BUMPY
			#pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
			ENDHLSL
		}
	}

	FallBack Off
}
