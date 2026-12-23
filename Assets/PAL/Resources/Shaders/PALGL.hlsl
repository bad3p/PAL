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

#ifndef __PAL_GL_HLSL_INCLUDED__
#define __PAL_GL_HLSL_INCLUDED__

// URP port: requires Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "PALSpecularOcclusion.hlsl"

uniform int     _PALNumPolygons;
uniform int     _PALNumVertices;
uniform float4  _PALPolygonDesc[66];
uniform float4  _PALPolygonColor[66];
uniform float4  _PALPolygonNormal[66];
uniform float4  _PALPolygonTangent[66];
uniform float4  _PALPolygonBitangent[66];
uniform float4  _PALPolygonCentroid[66];
uniform float4  _PALPolygonCircumcircle[66];
uniform float4  _PALPolygonSpecularUV[66];
uniform float4  _PALVertexBuffer[99];
uniform float   _PALPhi;
TEXTURE2D_FLOAT(_PALSpecularBuffer);
SAMPLER(sampler_PALSpecularBuffer);

float PALLocalOcclusion(float4 polygonCircumcircle, float4 fragmentPlane)
{
	float distanceToFragmentPlane = dot( polygonCircumcircle.xyz, fragmentPlane.xyz ) + fragmentPlane.w;
	return clamp( (distanceToFragmentPlane+polygonCircumcircle.w)/(2*polygonCircumcircle.w), 0, 1 );
}

float3 PALPolygonVertex(int index, float3 polygonCircumcenter, float3 polygonTangent, float3 polygonBitangent)
{
	float4 vertexBufferData = _PALVertexBuffer[index/2];
	int caseIndex = index%2;
	float2 planarVertexCoords = vertexBufferData.xy * ( 1 - caseIndex ) + vertexBufferData.zw * caseIndex;
	return polygonCircumcenter + polygonTangent * planarVertexCoords.x + polygonBitangent * planarVertexCoords.y;
}

// Projection axis for a polygon seen from worldPos: unit n such that the polygon's vertex directions v_i,
// projected onto the plane dot(n,x) = 1 (p_i = v_i / dot(n,v_i)), have their centroid exactly on the axis n.
// For a triangle this is the normal of the plane through p0,p1,p2 that passes through the triangle's centroid.
// Solved by damped Newton on the strictly convex F(m) = 0.5|m|^2 - N*sum(ln dot(v_i,m)), whose minimum is m = N*n.
// initialDir is used as the starting guess if dot(initialDir, v_i) > 0 for all vertices, otherwise fallbackDir
// (-polygonNormal, which always satisfies it for a fragment in front of the polygon).
float3 PALProjectionBasisZ(float3 worldPos, int firstVertexIndex, int lastVertexIndex, float3 polygonCircumcenter, float3 polygonTangent, float3 polygonBitangent, float3 initialDir, float3 fallbackDir)
{
	float numVertices = (float)( lastVertexIndex - firstVertexIndex );

	float minDot = 1;
	for( int k=firstVertexIndex; k<lastVertexIndex; k++ )
	{
		minDot = min( minDot, dot( normalize( PALPolygonVertex( k, polygonCircumcenter, polygonTangent, polygonBitangent ) - worldPos ), initialDir ) );
	}
	float3 m = ( minDot > 1e-3 ? initialDir : fallbackDir ) * numVertices;

	for( int iteration=0; iteration<12; iteration++ )
	{
		// gradient g = m - N*sum(v/x) and Hessian H = I + N*sum(v*vT/x^2), x = dot(v,m)
		float3 sum = 0;
		float3 h0 = float3( 1, 0, 0 );
		float3 h1 = float3( 0, 1, 0 );
		float3 h2 = float3( 0, 0, 1 );
		for( int j=firstVertexIndex; j<lastVertexIndex; j++ )
		{
			float3 v = normalize( PALPolygonVertex( j, polygonCircumcenter, polygonTangent, polygonBitangent ) - worldPos );
			float invX = 1.0 / dot( v, m );
			sum += v * invX;
			float3 w = v * ( numVertices * invX * invX );
			h0 += w * v.x;
			h1 += w * v.y;
			h2 += w * v.z;
		}
		float3 g = m - numVertices * sum;
		if( dot( g, g ) < 1e-10 * numVertices * numVertices )
		{
			break;
		}

		// solve H d = g (H symmetric, Cramer's rule)
		float3 x12 = cross( h1, h2 );
		float3 d = float3( dot( g, x12 ), dot( g, cross( h2, h0 ) ), dot( g, cross( h0, h1 ) ) ) / dot( h0, x12 );

		// damped step: never move more than halfway to dot(v_i, m) = 0
		float s = 1;
		for( int l=firstVertexIndex; l<lastVertexIndex; l++ )
		{
			float3 v = normalize( PALPolygonVertex( l, polygonCircumcenter, polygonTangent, polygonBitangent ) - worldPos );
			float vd = dot( v, d );
			if( vd > 0 )
			{
				s = min( s, 0.5 * dot( v, m ) / vd );
			}
		}
		m -= s * d;
	}

	return normalize( m );
}

// Distance range (from worldPos to pointOnPolygon, in units of the polygon circumradius) over which the projection axis
// is blended from the exact PALProjectionBasisZ solution (closer than START) to plain pointOnPolygonDir (END and beyond).
// At END and beyond the Newton solve is skipped entirely.
#ifndef PAL_PROJECTION_BLEND_START
	#define PAL_PROJECTION_BLEND_START 1.0
#endif
#ifndef PAL_PROJECTION_BLEND_END
	#define PAL_PROJECTION_BLEND_END 2.0
#endif

float3 PALBlendedProjectionBasisZ(float3 worldPos, float3 pointOnPolygon, float3 pointOnPolygonDir, float polygonCircumradius, int firstVertexIndex, int lastVertexIndex, float3 polygonCircumcenter, float3 polygonTangent, float3 polygonBitangent, float3 fallbackDir)
{
	float pointOnPolygonDist = distance( pointOnPolygon, worldPos );
	float blendStart = PAL_PROJECTION_BLEND_START * polygonCircumradius;
	float blendEnd = PAL_PROJECTION_BLEND_END * polygonCircumradius;

	if( pointOnPolygonDist >= blendEnd )
	{
		return pointOnPolygonDir;
	}

	float3 exactDir = PALProjectionBasisZ( worldPos, firstVertexIndex, lastVertexIndex, polygonCircumcenter, polygonTangent, polygonBitangent, pointOnPolygonDir, fallbackDir );
	float blendFactor = saturate( ( pointOnPolygonDist - blendStart ) / ( blendEnd - blendStart ) );
	return normalize( lerp( exactDir, pointOnPolygonDir, blendFactor ) );
}

// Energy-conserving replacement for the polygon's projected area on the z = 1 plane. The polygon is treated as a disc
// of the same area centred on the projection axis, i.e. a spherical cap of half-angle alpha with tan^2(alpha) = area / PI,
// and the result is that cap's cosine-weighted solid angle about the axis, PI * sin^2(alpha): ~area for small or distant
// lights, never more than PI (the most a hemisphere of unit radiance can deliver), instead of growing without bound.
float PALBoundedProjectedArea(float projectedArea)
{
	projectedArea = max( projectedArea, 0 );
	return projectedArea / ( 1 + projectedArea * ( 1 / PI ) );
}

float4 PALDiffuseContribution(float3 worldPos, float3 worldNormal)
{
	float4 fragmentPlane = float4( worldNormal, -dot( worldNormal, worldPos ) );

	int numPolygons = _PALNumPolygons;

	float4 diffuseColor = 0; 

	for( int i=0; i<numPolygons; i++ )
	{
		float4 polygonDesc = _PALPolygonDesc[i];
		float4 polygonColor = _PALPolygonColor[i];
		float4 polygonNormal = _PALPolygonNormal[i];
		float4 polygonTangent = _PALPolygonTangent[i];
		float4 polygonBitangent = _PALPolygonBitangent[i];
		float4 polygonCentroid = _PALPolygonCentroid[i];
		float4 polygonCircumcircle = _PALPolygonCircumcircle[i];
		float polygonCircumradius = polygonCircumcircle.w;

		int firstVertexIndex = (int)polygonDesc.x;
		int lastVertexIndex = (int)polygonDesc.y;
		float intensity = polygonDesc.z;
		float bias = polygonDesc.w;

		float3 pointOnPolygon = polygonCentroid.xyz;

		#if defined(_PAL_PROJECTION_WEIGHTED)
			float3 weightedPointOnPolygon = 0;
			float weightSum = 0;
			for( int j=firstVertexIndex; j<lastVertexIndex; j++ )
			{
				float3 polygonVertex = PALPolygonVertex( j, polygonCircumcircle.xyz, polygonTangent.xyz, polygonBitangent.xyz );
				float weight = 1.0 / distance( polygonVertex, worldPos );
				weightSum += weight;
				weightedPointOnPolygon += polygonVertex * weight;
			}
			weightedPointOnPolygon *= 1.0 / weightSum;
			pointOnPolygon = weightedPointOnPolygon;
		#endif

		float3 pointOnPolygonDir = normalize( pointOnPolygon - worldPos );
		float sideCondition = dot( pointOnPolygonDir, polygonNormal );
		float normalCondition = dot( worldNormal, polygonNormal );
		if( sideCondition < 0 && normalCondition < 0.9999 )
		{
			float3 projectionBasisZ = PALBlendedProjectionBasisZ( worldPos, pointOnPolygon, pointOnPolygonDir, polygonCircumradius, firstVertexIndex, lastVertexIndex, polygonCircumcircle.xyz, polygonTangent.xyz, polygonBitangent.xyz, -polygonNormal.xyz );

			float3 projectionBasisY = float3( projectionBasisZ.y, projectionBasisZ.z, -projectionBasisZ.x );
			float3 projectionBasisX = normalize( cross( projectionBasisY, projectionBasisZ ) );
			projectionBasisY = normalize( cross( projectionBasisZ, projectionBasisX ) );

			float3 biasOffset = projectionBasisZ * polygonCircumradius * bias;
			float3 biasedWorldPos = worldPos - biasOffset;

			float polygonArea = 0;

			float3 v0 = PALPolygonVertex( firstVertexIndex, polygonCircumcircle.xyz, polygonTangent.xyz, polygonBitangent.xyz ) - biasedWorldPos;
			v0 = float3( dot( v0, projectionBasisX ), dot( v0, projectionBasisY ), dot( v0, projectionBasisZ ) );
			v0.xy /= v0.z;

			float3 vLoop = v0;

			for( int j=firstVertexIndex+1; j<lastVertexIndex; j++ )
			{
				float3 v1 = PALPolygonVertex( j, polygonCircumcircle.xyz, polygonTangent.xyz, polygonBitangent.xyz ) - biasedWorldPos; 
				v1 = float3( dot( v1, projectionBasisX ), dot( v1, projectionBasisY ), dot( v1, projectionBasisZ ) );
				v1.xy /= v1.z;

				polygonArea += v0.x*v1.y - v1.x*v0.y; 

				v0 = v1; 
			}

			float3 v1 = vLoop;
			polygonArea += v0.x*v1.y - v1.x*v0.y;

			diffuseColor += PALBoundedProjectedArea( -0.5 * polygonArea ) * intensity * PALLocalOcclusion( polygonCircumcircle, fragmentPlane ) * polygonColor;
		}
	}

	return diffuseColor;
}

float PALDiffuseIntensity(float3 worldPos, float3 worldNormal)
{
	float4 fragmentPlane = float4( worldNormal, -dot( worldNormal, worldPos ) );

	int numPolygons = _PALNumPolygons;

	float result = 0; 

	for( int i=0; i<numPolygons; i++ )
	{
		float4 polygonDesc = _PALPolygonDesc[i];
		float4 polygonColor = _PALPolygonColor[i];
		float4 polygonNormal = _PALPolygonNormal[i];
		float4 polygonTangent = _PALPolygonTangent[i];
		float4 polygonBitangent = _PALPolygonBitangent[i];
		float4 polygonCentroid = _PALPolygonCentroid[i];
		float4 polygonCircumcircle = _PALPolygonCircumcircle[i];
		float polygonCircumradius = polygonCircumcircle.w;

		int firstVertexIndex = (int)polygonDesc.x;
		int lastVertexIndex = (int)polygonDesc.y;
		float intensity = polygonDesc.z;
		float bias = polygonDesc.w;

		float3 pointOnPolygon = polygonCentroid.xyz;

		#if defined(_PAL_PROJECTION_WEIGHTED)
			float3 weightedPointOnPolygon = 0;
			float weightSum = 0;
			for( int j=firstVertexIndex; j<lastVertexIndex; j++ )
			{
				float3 polygonVertex = PALPolygonVertex( j, polygonCircumcircle.xyz, polygonTangent.xyz, polygonBitangent.xyz );
				float weight = 1.0 / distance( polygonVertex, worldPos );
				weightSum += weight;
				weightedPointOnPolygon += polygonVertex * weight;
			}
			weightedPointOnPolygon *= 1.0 / weightSum;
			pointOnPolygon = weightedPointOnPolygon;
		#endif

		float3 pointOnPolygonDir = normalize( pointOnPolygon - worldPos );
		float sideCondition = dot( pointOnPolygonDir, polygonNormal );
		float normalCondition = dot( worldNormal, polygonNormal );
		if( sideCondition < 0 && normalCondition < 0.9999 )
		{
			float3 projectionBasisZ = PALBlendedProjectionBasisZ( worldPos, pointOnPolygon, pointOnPolygonDir, polygonCircumradius, firstVertexIndex, lastVertexIndex, polygonCircumcircle.xyz, polygonTangent.xyz, polygonBitangent.xyz, -polygonNormal.xyz );

			float3 projectionBasisY = float3( projectionBasisZ.y, projectionBasisZ.z, -projectionBasisZ.x );
			float3 projectionBasisX = normalize( cross( projectionBasisY, projectionBasisZ ) );
			projectionBasisY = normalize( cross( projectionBasisZ, projectionBasisX ) );

			float3 biasOffset = projectionBasisZ * polygonCircumradius * bias;
			float3 biasedWorldPos = worldPos - biasOffset;

			float polygonArea = 0;

			float3 v0 = PALPolygonVertex( firstVertexIndex, polygonCircumcircle.xyz, polygonTangent.xyz, polygonBitangent.xyz ) - biasedWorldPos;
			v0 = float3( dot( v0, projectionBasisX ), dot( v0, projectionBasisY ), dot( v0, projectionBasisZ ) );
			v0.xy /= v0.z;

			for( int j=firstVertexIndex+1; j<lastVertexIndex; j++ )
			{
				float3 v1 = PALPolygonVertex( j, polygonCircumcircle.xyz, polygonTangent.xyz, polygonBitangent.xyz ) - biasedWorldPos; 
				v1 = float3( dot( v1, projectionBasisX ), dot( v1, projectionBasisY ), dot( v1, projectionBasisZ ) );
				v1.xy /= v1.z;

				polygonArea += v0.x*v1.y - v1.x*v0.y; 

				v0 = v1; 
			}

			result += PALBoundedProjectedArea( -0.5 * polygonArea ) * intensity * PALLocalOcclusion( polygonCircumcircle, fragmentPlane );
		}
	}

	return result;
}

float3 RayPlaneIntersection(float4 plane, float3 pointOnPlane, float3 rayOrigin, float3 rayDirection)
{
	float3 w = rayOrigin - pointOnPlane;
	float s = -dot( plane.xyz, w ) / dot( plane.xyz, rayDirection );
	return rayOrigin + rayDirection * s;
}

// (phi^a - 1) / a, the integral of x^(a-1) over [1, phi]; series near a = 0, where it tends to log(phi), to avoid 0/0
float PALPowerIntegral(float a, float logPhi)
{
	float aLogPhi = a * logPhi;
	return abs( aLogPhi ) > 1e-2 ? ( exp( aLogPhi ) - 1 ) / a : logPhi * ( 1 + aLogPhi * ( 0.5 + aLogPhi * ( 1.0 / 6.0 ) ) );
}

// Energy normalization of the buffered specular lobe 1/(1 + t/R)^n, t being the distance outside the polygon.
// The polygon is treated as its circumcircle disc and the fadeFactor1 falloff out to _PALPhi*R is included; the lobe
// is scaled so that its total over the light plane equals that of the sharp (n -> infinity) reflection, so lower
// exponents spread the same energy wider instead of adding a halo on top of a full-strength core.
// With x = distance from the centre in units of R: sharp = integral of 2x(1 - x/phi) over [0, 1],
// halo = integral of 2x^(1-n)(1 - x/phi) over [1, phi] (both divided by PI).
float PALSpecularNormalization(float phongExponent)
{
	float phi = _PALPhi;
	float logPhi = log( phi );
	float sharp = 1 - 2 / ( 3 * phi );
	float halo = 2 * ( PALPowerIntegral( 2 - phongExponent, logPhi ) - PALPowerIntegral( 3 - phongExponent, logPhi ) / phi );
	return sharp / ( sharp + halo );
}

float4 PALBufferedSpecularContribution(float3 worldPos, float3 worldNormal, float3 worldView, float3 worldRefl, float phongExponent)
{
	int numPolygons = _PALNumPolygons;

	// make it to appear more like PBR
	float3 eyeToFragmentDir = mul( UNITY_MATRIX_MV, float4( worldPos - _WorldSpaceCameraPos, 1 ) ).xyz;
	eyeToFragmentDir = normalize( eyeToFragmentDir );
	float fragmentOffset = abs(eyeToFragmentDir.x);
	float specularIntensity = 1 - fragmentOffset;

	float specularNormalization = PALSpecularNormalization( phongExponent );

	float4 specularColor = 0;

	for( int i=0; i<numPolygons; i++ )
	{
		float4 polygonSpecularUVs = _PALPolygonSpecularUV[i];
		if( dot( polygonSpecularUVs.zw, polygonSpecularUVs.zw ) > 0 )
		{
			float4 polygonDesc = _PALPolygonDesc[i];
			float4 polygonColor = _PALPolygonColor[i];
			float4 polygonNormal = _PALPolygonNormal[i];
			float4 polygonTangent = _PALPolygonTangent[i];
			float4 polygonBitangent = _PALPolygonBitangent[i];
			float4 polygonCentroid = _PALPolygonCentroid[i];
			float4 polygonCircumcircle = _PALPolygonCircumcircle[i];
			float intensity = polygonDesc.z;

			float3 worldPosToPolygonDir = polygonCentroid.xyz - worldPos;

			if( dot( polygonNormal.xyz, worldRefl ) > 0 && dot( polygonNormal.xyz, worldPosToPolygonDir ) < 0 )
			{
				float3 intersectionPoint = RayPlaneIntersection( polygonNormal, polygonCircumcircle.xyz, worldPos, worldRefl );
				float3 intersectionOffset = intersectionPoint - polygonCircumcircle.xyz;
				float intersectionDist = length( intersectionOffset );

				if( intersectionDist < ( _PALPhi * polygonCircumcircle.w ) )
				{
					float2 localPoint = float2( dot( polygonTangent, intersectionOffset ), dot( polygonBitangent, intersectionOffset ) );
					localPoint *= 1.0 / ( _PALPhi * polygonCircumcircle.w );
					float2 specularUVs = polygonSpecularUVs.xy + polygonSpecularUVs.zw * 0.5 + localPoint * ( polygonSpecularUVs.zw * 0.5 );
					float dist = SAMPLE_TEXTURE2D_LOD( _PALSpecularBuffer, sampler_PALSpecularBuffer, specularUVs, 0 ).r;
					float normalizedDist = dist / polygonCircumcircle.w;

					float fadeFactor0 = saturate( polygonCircumcircle.w / distance( intersectionPoint, worldPos ) );
					float fadeFactor1 = 1 - intersectionDist / ( _PALPhi * polygonCircumcircle.w );
					float fadeFactor = fadeFactor0 * fadeFactor1 * specularIntensity;

					float4 polygonSpecular = polygonColor * intensity * fadeFactor * specularNormalization / pow( ( normalizedDist + 1 ), phongExponent );

					// screen-space occlusion of the reflection ray, marched only for a lobe that is not negligible here
					if( any( polygonSpecular.rgb > 1e-4 ) )
					{
						polygonSpecular *= PALSpecularOcclusion( worldPos, worldNormal, intersectionPoint, polygonNormal, polygonCircumcircle.w );
					}

					specularColor += polygonSpecular;
				}
			}
        }
	}

	return specularColor;
}

#endif