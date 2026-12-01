//
// POLYGONAL AREA LIGHTS
// The MIT License (MIT)
// Copyright (c) 2016-2017 ALEXANDER PETRYAEV
//
// URP replacement for the built-in deferred shader overrides (Hidden/PALDeferredLighting and
// Hidden/PALDeferredReflections). After URP's deferred lights it draws two additive full-screen
// passes that read the GBuffers and add polygonal area light diffuse and specular to the lit image.
// Add it to a Universal Renderer that uses the Deferred rendering path; on a Forward renderer it does nothing
// (PAL/Opaque materials light themselves in their forward pass).
//

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public class PALDeferredFeature : ScriptableRendererFeature
{
	[Tooltip("Add area light specular reflections (Hidden/PALDeferredReflections).")]
	public bool Reflections = true;

	PALDeferredPass _pass;
	Material        _lightingMaterial;
	Material        _reflectionsMaterial;

	public override void Create()
	{
		Shader lightingShader = Shader.Find( "Hidden/PALDeferredLighting" );
		Shader reflectionsShader = Shader.Find( "Hidden/PALDeferredReflections" );
		_lightingMaterial = lightingShader ? CoreUtils.CreateEngineMaterial( lightingShader ) : null;
		_reflectionsMaterial = reflectionsShader ? CoreUtils.CreateEngineMaterial( reflectionsShader ) : null;
		_pass = new PALDeferredPass();
	}

	public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
	{
		if( _lightingMaterial == null ) return;
		if( renderingData.cameraData.cameraType == CameraType.Preview || renderingData.cameraData.cameraType == CameraType.Reflection ) return;

		_pass.Setup( _lightingMaterial, Reflections ? _reflectionsMaterial : null );
		renderer.EnqueuePass( _pass );
	}

	protected override void Dispose(bool disposing)
	{
		CoreUtils.Destroy( _lightingMaterial );
		CoreUtils.Destroy( _reflectionsMaterial );
		_lightingMaterial = null;
		_reflectionsMaterial = null;
	}

	class PALDeferredPass : ScriptableRenderPass
	{
		static readonly int GBuffer0Id = Shader.PropertyToID( "_GBuffer0" );
		static readonly int GBuffer1Id = Shader.PropertyToID( "_GBuffer1" );
		static readonly int GBuffer2Id = Shader.PropertyToID( "_GBuffer2" );
		static readonly int CameraDepthTextureId = Shader.PropertyToID( "_CameraDepthTexture" );

		class PassData
		{
			internal Material              lightingMaterial;
			internal Material              reflectionsMaterial;
			internal TextureHandle         gBuffer0;
			internal TextureHandle         gBuffer1;
			internal TextureHandle         gBuffer2;
			internal TextureHandle         depth;
			internal MaterialPropertyBlock properties;
		}

		Material              _lightingMaterial;
		Material              _reflectionsMaterial;
		MaterialPropertyBlock _properties = new MaterialPropertyBlock();

		public PALDeferredPass()
		{
			renderPassEvent = RenderPassEvent.AfterRenderingDeferredLights;
			profilingSampler = new ProfilingSampler( "PAL Deferred Area Lights" );
		}

		public void Setup(Material lightingMaterial, Material reflectionsMaterial)
		{
			_lightingMaterial = lightingMaterial;
			_reflectionsMaterial = reflectionsMaterial;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();

			// forward path or no GBuffers: nothing to do
			TextureHandle[] gBuffer = resourceData.gBuffer;
			if( gBuffer == null || gBuffer.Length < 3 || !gBuffer[0].IsValid() || !gBuffer[1].IsValid() || !gBuffer[2].IsValid() )
			{
				return;
			}
			if( PALBatchBuilder.NumPolygons <= 0 )
			{
				return;
			}

			using( var builder = renderGraph.AddRasterRenderPass<PassData>( "PAL Deferred Area Lights", out var passData, profilingSampler ) )
			{
				passData.lightingMaterial = _lightingMaterial;
				passData.reflectionsMaterial = _reflectionsMaterial;
				passData.gBuffer0 = gBuffer[0];
				passData.gBuffer1 = gBuffer[1];
				passData.gBuffer2 = gBuffer[2];
				passData.depth = resourceData.activeDepthTexture;
				passData.properties = _properties;

				builder.UseTexture( passData.gBuffer0, AccessFlags.Read );
				builder.UseTexture( passData.gBuffer1, AccessFlags.Read );
				builder.UseTexture( passData.gBuffer2, AccessFlags.Read );
				builder.UseTexture( passData.depth, AccessFlags.Read );
				builder.SetRenderAttachment( resourceData.activeColorTexture, 0, AccessFlags.ReadWrite );

				builder.SetRenderFunc( (PassData data, RasterGraphContext context) =>
				{
					data.properties.Clear();
					data.properties.SetTexture( GBuffer0Id, (RTHandle)data.gBuffer0 );
					data.properties.SetTexture( GBuffer1Id, (RTHandle)data.gBuffer1 );
					data.properties.SetTexture( GBuffer2Id, (RTHandle)data.gBuffer2 );
					data.properties.SetTexture( CameraDepthTextureId, (RTHandle)data.depth );

					context.cmd.DrawProcedural( Matrix4x4.identity, data.lightingMaterial, 0, MeshTopology.Triangles, 3, 1, data.properties );
					if( data.reflectionsMaterial != null )
					{
						context.cmd.DrawProcedural( Matrix4x4.identity, data.reflectionsMaterial, 0, MeshTopology.Triangles, 3, 1, data.properties );
					}
				} );
			}
		}
	}
}
