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

using UnityEngine;
using System.Collections;
using System.Collections.Specialized;
using UnityEditor;
using UnityEngine.Rendering;

[ExecuteInEditMode]
public class Pyramid : MonoBehaviour 
{
	public Transform EdgeHandler0;
	public Transform EdgeHandler1;
	public Transform EdgeHandler2;
	public MeshFilter QuadFilter;
	
	[Range(0.0f,1.0f)] public float unitAlpha = 1.0f;
	[Range(0.0f,1.0f)] public float unitBeta = 1.0f;
	[Range(0.0f,1.0f)] public float unitGamma = 1.0f;
	[Range(0.0f,20.0f)] public float scaleAlphaBetaGamma = 1.0f;
	
	public float alpha
	{
		get { return unitAlpha * scaleAlphaBetaGamma; }
	}
	public float beta
	{
		get { return unitBeta * scaleAlphaBetaGamma; }
	}
	public float gamma
	{
		get { return unitGamma * scaleAlphaBetaGamma; }
	}

	public bool showManualSolution = false;
	public bool showAutoSolution = false;

	private RenderTexture _rtScalar;
	private RenderTexture _rtGrad;

	private Material _material;

	// URP has no OnPostRender: the debug texture is rebuilt with Graphics.Blit outside camera rendering
	void Update()
	{
		UpdateGradientTexture();
	}

	void OnDestroy()
	{
		if (_material) DestroyImmediate(_material);
		if (_rtScalar) RenderTexture.ReleaseTemporary(_rtScalar);
		if (_rtGrad) RenderTexture.ReleaseTemporary(_rtGrad);
	}

	void UpdateGradientTexture()
	{
		if (!QuadFilter || !EdgeHandler0 || !EdgeHandler1 || !EdgeHandler2) return;

		Material quadMaterial = QuadFilter.GetComponent<Renderer>().sharedMaterial;
		quadMaterial.mainTexture = null;
		
		if (!_material)
		{
			_material = new Material(Resources.Load<Shader>("Shaders/Pyramid")) { hideFlags = HideFlags.HideAndDontSave };
		}
		Material material = _material;
		material.SetVector("_Edge0", EdgeHandler0.transform.position.normalized);
		material.SetVector("_Edge1", EdgeHandler1.transform.position.normalized);
		material.SetVector("_Edge2", EdgeHandler2.transform.position.normalized);

		if (_rtScalar)
		{
			RenderTexture.ReleaseTemporary(_rtScalar);	
		}
		_rtScalar = RenderTexture.GetTemporary(1024, 1024, 0, RenderTextureFormat.ARGBFloat);
		
		if (_rtGrad)
		{
			RenderTexture.ReleaseTemporary(_rtGrad);	
		}
		_rtGrad = RenderTexture.GetTemporary(1024, 1024, 0, RenderTextureFormat.ARGBFloat);
		
		Graphics.SetRenderTarget(_rtScalar);
		Graphics.Blit( (Texture)null, _rtScalar, material, 0 );
		material.SetTexture( "_MainTex", _rtScalar );
		Graphics.SetRenderTarget(_rtGrad);
		Graphics.Blit( _rtScalar, _rtGrad, material, 1 );
		
		quadMaterial.mainTexture = _rtGrad;
	}

	void OnDrawGizmos() 
	{
		// PLANE-PLANE INTERSECTION
		// http://geomalgorithms.com/a05-_intersect-1.html
		
		Gizmos.color = Color.black;
		Gizmos.DrawSphere( Vector3.zero, 0.01f );

		Gizmos.color = Color.red;
		Gizmos.DrawLine( Vector3.zero, EdgeHandler0.transform.position );

		Gizmos.color = Color.green;
		Gizmos.DrawLine( Vector3.zero, EdgeHandler1.transform.position );

		Gizmos.color = Color.blue;
		Gizmos.DrawLine( Vector3.zero, EdgeHandler2.transform.position );
		
		Gizmos.color = Color.gray;
		Gizmos.DrawLine( EdgeHandler0.transform.position, EdgeHandler1.transform.position );
		Gizmos.DrawLine( EdgeHandler1.transform.position, EdgeHandler2.transform.position );
		Gizmos.DrawLine( EdgeHandler2.transform.position, EdgeHandler0.transform.position );

		float edgeLengthAvg = ( EdgeHandler0.transform.position.magnitude +
		                        EdgeHandler1.transform.position.magnitude +
		                        EdgeHandler2.transform.position.magnitude ) / 3;
		
		Vector3 edge0 = EdgeHandler0.transform.position.normalized;
		Vector3 edge1 = EdgeHandler1.transform.position.normalized;
		Vector3 edge2 = EdgeHandler2.transform.position.normalized;

		if (showManualSolution)
		{
			Vector3 centroid = (edge0 * alpha + edge1 * beta + edge2 * gamma) / 3;
			Vector3 normal = Vector3.Cross(edge1 * beta - edge0 * alpha, edge2 * gamma - edge0 * alpha);

			Gizmos.color = Color.yellow;
			Gizmos.DrawLine(edge0 * alpha, edge1 * beta);
			Gizmos.DrawLine(edge1 * beta, edge2 * gamma);
			Gizmos.DrawLine(edge2 * gamma, edge0 * alpha);
			Gizmos.DrawLine(centroid, centroid - normal);
			Gizmos.color = new Color(1.0f,1.0f,0.0f,0.25f);
			Gizmos.DrawLine(Vector3.zero, edge0 * alpha + (edge1 * beta - edge0 * alpha) / 2);
			Gizmos.DrawLine(Vector3.zero, edge1 * beta + (edge2 * gamma - edge1 * beta) / 2);
			Gizmos.DrawLine(Vector3.zero, edge2 * gamma + (edge0 * alpha - edge2 * gamma) / 2);
			
			// NORMAL COORDINATES IN BASIS E0,E1,E2
			//
			// N = nx * e0 + ny * e1 + nz * e2

			System.Func<Matrix4x4, float> Det = (m) =>
			{
				return m.m00 * m.m11 * m.m22 -
				       m.m00 * m.m12 * m.m21 -
				       m.m01 * m.m10 * m.m22 +
				       m.m01 * m.m12 * m.m20 +
				       m.m02 * m.m10 * m.m21 -
				       m.m02 * m.m11 * m.m20;
			};

			Matrix4x4 a = Matrix4x4.zero;
			a.SetColumn(0, edge0);
			a.SetColumn(1, edge1);
			a.SetColumn(2, edge2);
			
			Matrix4x4 b0 = Matrix4x4.zero;
			b0.SetColumn(0, normal);
			b0.SetColumn(1, edge1);
			b0.SetColumn(2, edge2);
			
			Matrix4x4 b1 = Matrix4x4.zero;
			b1.SetColumn(0, edge0);
			b1.SetColumn(1, normal);
			b1.SetColumn(2, edge2);
			
			Matrix4x4 b2 = Matrix4x4.zero;
			b2.SetColumn(0, edge0);
			b2.SetColumn(1, edge1);
			b2.SetColumn(2, normal);

			Vector3 edgeDots = new Vector3
			( 
				Vector3.Dot(edge1,edge0),
				Vector3.Dot(edge2,edge0),
				0.0f
			);
			
			Vector3 normalInBasis = new Vector3( Det(b0)/Det(a), Det(b1)/Det(a), Det(b2)/Det(a) );
			Debug.Log(
				"normalInBasis: " + 
				normalInBasis.normalized.x + ", " +
				normalInBasis.normalized.y + ", " +
				normalInBasis.normalized.z +
				"; alpha-beta-gamma: " + 
				new Vector3(alpha,beta,gamma).normalized.x + ", " +
				new Vector3(alpha,beta,gamma).normalized.y + ", " +
				new Vector3(alpha,beta,gamma).normalized.z +
				"; edge-dots: " +
				edgeDots.x + ", " +
				edgeDots.y + ", " +
				edgeDots.z 
			);
		}

		if (showAutoSolution)
		{
			float autoAlpha = 1.0f;
			float autoBeta = 0.9f;
			float autoGamma = 0.8f;

			System.Func<float,float,float> SampleDotNGNN = (sampleBeta,sampleGamma) =>
			{
				Vector3 G = (edge0 + edge1 * sampleBeta + edge2 * sampleGamma)/3;
				Vector3 N = Vector3.Cross( edge1 * sampleBeta - edge0, edge2 * sampleGamma - edge0 );
				Vector3 NG = G.normalized;
				Vector3 NN = N.normalized;
				return Vector3.Dot( NG, NN );
			};

			const float dBeta = 0.01f;
			const float dGamma = 0.01f;

			float dotNGNN00 = SampleDotNGNN(autoBeta, autoGamma);
			float dotNGNN01 = SampleDotNGNN(autoBeta, autoGamma + dGamma);
			float dotNGNN10 = SampleDotNGNN(autoBeta + dBeta, autoGamma);
			float dotNGNN11 = SampleDotNGNN(autoBeta + dBeta, autoGamma + dGamma);

			float dDotDBeta = (dotNGNN10 - dotNGNN00) / dBeta;
			float dDotDGamma = (dotNGNN01 - dotNGNN00) / dGamma;
			
			Debug.Log( "[0] dot: " + dotNGNN00 + "dDotDBeta: " + dDotDBeta + ", dDotDGamma: " + dDotDGamma );

			autoBeta += dBeta * (1.0f - dotNGNN00) / dDotDBeta;
			autoGamma += dGamma * (1.0f - dotNGNN00) / dDotDGamma;
			
			dotNGNN00 = SampleDotNGNN(autoBeta, autoGamma);
			dotNGNN01 = SampleDotNGNN(autoBeta, autoGamma + dGamma);
			dotNGNN10 = SampleDotNGNN(autoBeta + dBeta, autoGamma);
			dotNGNN11 = SampleDotNGNN(autoBeta + dBeta, autoGamma + dGamma);

			dDotDBeta = (dotNGNN10 - dotNGNN00) / dBeta;
			dDotDGamma = (dotNGNN01 - dotNGNN00) / dGamma;
			
			Debug.Log( "[1] dot: " + dotNGNN00 + "dDotDBeta: " + dDotDBeta + ", dDotDGamma: " + dDotDGamma );
		}
	}
} 