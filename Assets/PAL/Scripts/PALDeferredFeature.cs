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
// On either path it also drives the screen-space specular occlusion (PALSpecularOcclusion.hlsl): it sets the
// parameters per camera and, while that is on, asks URP for the camera depth texture before the opaques are drawn
// (on the Forward path that means a depth prepass), so PAL/Opaque and the deferred reflections can march against it.
//

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public class PALDeferredFeature : ScriptableRendererFeature
{
	[Tooltip("Add area light specular reflections (Hidden/PALDeferredReflections).")]
	public bool Reflections = true;

	[Header("Specular Occlusion")]
	[Tooltip("Mask area light specular where the reflection ray, from the shaded point to the light's plane, passes behind opaque geometry in the camera depth texture. Needs the depth texture before the opaques: on the Forward path this adds a depth prepass.")]
	public bool SpecularOcclusion = false;

	[Tooltip("Ray march samples per specular polygon and pixel.")]
	[Range( 1, 32 )]
	public int SpecularOcclusionSteps = 12;

	[Tooltip("Thickness assumed behind every depth buffer fragment, in world units: the ray is occluded while it runs less than this far behind a fragment, and passes behind it beyond that.")]
	[Min( 0.0f )]
	public float SpecularOcclusionThickness = 0.5f;

	[Tooltip("The march stops this far in front of the light's plane, in units of the polygon's circumradius, so the emitter's own geometry does not occlude its light.")]
	[Range( 0.0f, 1.0f )]
	public float SpecularOcclusionLightMargin = 0.05f;

	PALDeferredPass           _pass;
	PALSpecularOcclusionPass  _occlusionPass;
	Material                  _lightingMaterial;
	Material                  _reflectionsMaterial;

	public override void Create()
	{
		Shader lightingShader = Shader.Find( "Hidden/PALDeferredLighting" );
		Shader reflectionsShader = Shader.Find( "Hidden/PALDeferredReflections" );
		_lightingMaterial = lightingShader ? CoreUtils.CreateEngineMaterial( lightingShader ) : null;
		_reflectionsMaterial = reflectionsShader ? CoreUtils.CreateEngineMaterial( reflectionsShader ) : null;
		_pass = new PALDeferredPass();
		_occlusionPass = new PALSpecularOcclusionPass();
	}

	public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
	{
		CameraType cameraType = renderingData.cameraData.cameraType;
		bool supportedCamera = cameraType != CameraType.Preview && cameraType != CameraType.Reflection;

		// enqueued for every camera, so one without occlusion clears the parameters an earlier camera left set
		_occlusionPass.Setup( SpecularOcclusion && supportedCamera, SpecularOcclusionSteps, SpecularOcclusionThickness, SpecularOcclusionLightMargin );
		renderer.EnqueuePass( _occlusionPass );

		if( _lightingMaterial == null ) return;
		if( !supportedCamera ) return;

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

	// Sets _PALSpecularOcclusionParams (x = steps, 0 = off; y = thickness; z = light margin; w = jitter frame index).
	// Scheduled after the prepasses and before the opaques: a depth input requested there makes URP produce
	// _CameraDepthTexture with the whole opaque scene before PAL/Opaque shades (a depth prepass on the Forward path).
	class PALSpecularOcclusionPass : ScriptableRenderPass
	{
		static readonly int ParamsId = Shader.PropertyToID( "_PALSpecularOcclusionParams" );

		class PassData
		{
			internal Vector4 parameters;
		}

		Vector4 _parameters;

		public PALSpecularOcclusionPass()
		{
			renderPassEvent = RenderPassEvent.AfterRenderingPrePasses;
			profilingSampler = new ProfilingSampler( "PAL Specular Occlusion Setup" );
		}

		public void Setup(bool enabled, int steps, float thickness, float lightMargin)
		{
			_parameters = enabled ? new Vector4( Mathf.Max( steps, 1 ), Mathf.Max( thickness, 0.0f ), Mathf.Max( lightMargin, 0.0f ), Time.frameCount % 64 ) : Vector4.zero;
			ConfigureInput( enabled ? ScriptableRenderPassInput.Depth : ScriptableRenderPassInput.None );
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			using( var builder = renderGraph.AddUnsafePass<PassData>( "PAL Specular Occlusion Setup", out var passData, profilingSampler ) )
			{
				passData.parameters = _parameters;

				builder.AllowPassCulling( false );
				builder.AllowGlobalStateModification( true );

				builder.SetRenderFunc( (PassData data, UnsafeGraphContext context) =>
				{
					context.cmd.SetGlobalVector( ParamsId, data.parameters );
				} );
			}
		}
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
