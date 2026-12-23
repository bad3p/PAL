//
// POLYGONAL AREA LIGHTS
// The MIT License (MIT)
// Copyright (c) 2016-2017 ALEXANDER PETRYAEV
//
// URP does not support Camera.RenderWithShader, so the offscreen buffers of the irradiance
// transfer are drawn explicitly: every visible renderer is drawn from the offscreen camera's
// point of view with a replacement material, using an immediately executed command buffer.
//

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public partial class IrradianceTransfer : MonoBehaviour
{
	static readonly int ProjectionParamsId = Shader.PropertyToID( "_ProjectionParams" );
	static readonly int WorldSpaceCameraPosId = Shader.PropertyToID( "_WorldSpaceCameraPos" );

	CommandBuffer _replacementCommandBuffer = null;
	readonly Plane[] _offscreenFrustumPlanes = new Plane[6];
	readonly Dictionary<(Shader, Material), Material> _replacementMaterials = new Dictionary<(Shader, Material), Material>();

	// Equivalent of _offscreenCamera.RenderWithShader( replacementShader, replacementTag ) into target.
	// With a replacement tag, only materials whose tag value matches one of the replacement shader's
	// subshaders are drawn, and they keep their main texture; without it, everything is drawn.
	void RenderWithReplacementShader(RenderTexture target, Color backgroundColor, Shader replacementShader, string replacementTag)
	{
		if( _replacementCommandBuffer == null )
		{
			_replacementCommandBuffer = new CommandBuffer { name = "PAL Irradiance Transfer" };
		}

		CommandBuffer cmd = _replacementCommandBuffer;
		cmd.Clear();
		cmd.SetRenderTarget( target );
		cmd.ClearRenderTarget( true, true, backgroundColor );

		// projection is converted for the graphics API and render target when executed
		cmd.SetViewProjectionMatrices( _offscreenCamera.worldToCameraMatrix, _offscreenCamera.projectionMatrix );
		float near = _offscreenCamera.nearClipPlane;
		float far = _offscreenCamera.farClipPlane;
		cmd.SetGlobalVector( ProjectionParamsId, new Vector4( SystemInfo.graphicsUVStartsAtTop ? -1.0f : 1.0f, near, far, 1.0f / far ) );
		cmd.SetGlobalVector( WorldSpaceCameraPosId, _offscreenCamera.transform.position );

		GeometryUtility.CalculateFrustumPlanes( _offscreenCamera, _offscreenFrustumPlanes );
		int cullingMask = _offscreenCamera.cullingMask;

		Renderer[] renderers = FindObjectsByType<Renderer>( FindObjectsSortMode.None );
		for( int r=0; r<renderers.Length; r++ )
		{
			Renderer renderer = renderers[r];
			if( !( renderer is MeshRenderer || renderer is SkinnedMeshRenderer ) ) continue;
			if( !renderer.enabled || !renderer.gameObject.activeInHierarchy ) continue;
			if( ( cullingMask & ( 1 << renderer.gameObject.layer ) ) == 0 ) continue;
			if( !GeometryUtility.TestPlanesAABB( _offscreenFrustumPlanes, renderer.bounds ) ) continue;

			Mesh mesh = null;
			if( renderer is SkinnedMeshRenderer skinnedMeshRenderer )
			{
				mesh = skinnedMeshRenderer.sharedMesh;
			}
			else
			{
				MeshFilter meshFilter = renderer.GetComponent<MeshFilter>();
				mesh = meshFilter ? meshFilter.sharedMesh : null;
			}
			if( mesh == null || mesh.subMeshCount == 0 ) continue;

			Material[] materials = renderer.sharedMaterials;
			for( int m=0; m<materials.Length; m++ )
			{
				Material replacementMaterial = GetReplacementMaterial( replacementShader, replacementTag, materials[m] );
				if( replacementMaterial != null )
				{
					cmd.DrawRenderer( renderer, replacementMaterial, Mathf.Min( m, mesh.subMeshCount - 1 ), 0 );
				}
			}
		}

		Graphics.ExecuteCommandBuffer( cmd );
	}

	Material GetReplacementMaterial(Shader replacementShader, string replacementTag, Material sourceMaterial)
	{
		if( replacementShader == null || sourceMaterial == null )
		{
			return null;
		}

		if( string.IsNullOrEmpty( replacementTag ) )
		{
			// material properties are not used: one material per replacement shader
			return GetOrCreateReplacementMaterial( replacementShader, null );
		}

		string tagValue = sourceMaterial.GetTag( replacementTag, true, string.Empty );
		if( string.IsNullOrEmpty( tagValue ) )
		{
			return null;
		}

		bool hasMatchingSubshader = false;
		ShaderTagId tagId = new ShaderTagId( replacementTag );
		for( int subshaderIndex=0; subshaderIndex<replacementShader.subshaderCount; subshaderIndex++ )
		{
			if( replacementShader.FindSubshaderTagValue( subshaderIndex, tagId ).name == tagValue )
			{
				hasMatchingSubshader = true;
				break;
			}
		}
		if( !hasMatchingSubshader )
		{
			return null;
		}

		Material replacementMaterial = GetOrCreateReplacementMaterial( replacementShader, sourceMaterial );
		replacementMaterial.mainTexture = sourceMaterial.mainTexture;
		if( sourceMaterial.mainTexture != null )
		{
			replacementMaterial.mainTextureScale = sourceMaterial.mainTextureScale;
			replacementMaterial.mainTextureOffset = sourceMaterial.mainTextureOffset;
		}
		return replacementMaterial;
	}

	Material GetOrCreateReplacementMaterial(Shader replacementShader, Material sourceMaterial)
	{
		var key = ( replacementShader, sourceMaterial );
		if( !_replacementMaterials.TryGetValue( key, out Material replacementMaterial ) || replacementMaterial == null )
		{
			replacementMaterial = new Material( replacementShader ) { hideFlags = HideFlags.HideAndDontSave };
			_replacementMaterials[key] = replacementMaterial;
		}
		return replacementMaterial;
	}

	void ReleaseReplacementResources()
	{
		foreach( Material replacementMaterial in _replacementMaterials.Values )
		{
			if( replacementMaterial != null )
			{
				DestroyImmediate( replacementMaterial );
			}
		}
		_replacementMaterials.Clear();

		if( _replacementCommandBuffer != null )
		{
			_replacementCommandBuffer.Release();
			_replacementCommandBuffer = null;
		}
	}
}
