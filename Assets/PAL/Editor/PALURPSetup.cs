//
// POLYGONAL AREA LIGHTS
// The MIT License (MIT)
// Copyright (c) 2016-2017 ALEXANDER PETRYAEV
//
// Switches the project from the built-in render pipeline to URP:
//  - creates Assets/PAL/Settings/PAL_URP.asset with a Forward renderer (default, index 0)
//    and a Deferred renderer (index 1), both with PALDeferredFeature,
//  - assigns it as the project's default render pipeline,
//  - upgrades built-in material shaders (Standard, Unlit, legacy) to URP shaders,
//  - makes cameras that used the built-in Deferred rendering path use the Deferred renderer.
// Runs once automatically when the project has no render pipeline asset; can be re-run from PAL > Setup URP.
//

using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.Rendering.Universal;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class PALURPSetup
{
	const string SettingsFolder = "Assets/PAL/Settings";
	const string PipelineAssetPath = SettingsFolder + "/PAL_URP.asset";
	const string ForwardRendererPath = SettingsFolder + "/PAL_ForwardRenderer.asset";
	const string DeferredRendererPath = SettingsFolder + "/PAL_DeferredRenderer.asset";
	const string DefaultPostProcessDataPath = "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset";
	const int DeferredRendererIndex = 1;

	static PALURPSetup()
	{
		EditorApplication.delayCall += AutoSetup;
	}

	static void AutoSetup()
	{
		if( EditorApplication.isCompiling || EditorApplication.isUpdating )
		{
			EditorApplication.delayCall += AutoSetup;
			return;
		}

		if( GraphicsSettings.defaultRenderPipeline == null && !File.Exists( PipelineAssetPath ) )
		{
			Run();
		}
	}

	[MenuItem("PAL/Setup URP")]
	public static void Run()
	{
		var log = new System.Text.StringBuilder( "[PALURPSetup] " );

		UniversalRenderPipelineAsset pipelineAsset = CreateOrLoadPipelineAsset( log );
		GraphicsSettings.defaultRenderPipeline = pipelineAsset;
		for( int i=0; i<QualitySettings.names.Length; i++ )
		{
			// per quality level overrides would hide the default pipeline
			RenderPipelineAsset levelPipeline = QualitySettings.GetRenderPipelineAssetAt( i );
			if( levelPipeline != null && levelPipeline != pipelineAsset )
			{
				log.Append( "quality level '" + QualitySettings.names[i] + "' keeps its own pipeline override " + levelPipeline.name + "; " );
			}
		}
		log.Append( "default render pipeline = " + PipelineAssetPath + "; " );

		UpgradeMaterials( log );
		UpgradeScenes( log );

		AssetDatabase.SaveAssets();
		Debug.Log( log.ToString() );
	}

	static UniversalRenderPipelineAsset CreateOrLoadPipelineAsset(System.Text.StringBuilder log)
	{
		var existing = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>( PipelineAssetPath );
		if( existing != null )
		{
			log.Append( "using existing " + PipelineAssetPath + "; " );
			return existing;
		}

		if( !AssetDatabase.IsValidFolder( SettingsFolder ) )
		{
			AssetDatabase.CreateFolder( "Assets/PAL", "Settings" );
		}

		UniversalRendererData forwardRenderer = CreateRendererData( ForwardRendererPath, RenderingMode.Forward );
		UniversalRendererData deferredRenderer = CreateRendererData( DeferredRendererPath, RenderingMode.Deferred );

		UniversalRenderPipelineAsset pipelineAsset = UniversalRenderPipelineAsset.Create( forwardRenderer );
		AssetDatabase.CreateAsset( pipelineAsset, PipelineAssetPath );

		var serializedAsset = new SerializedObject( pipelineAsset );
		SerializedProperty rendererList = serializedAsset.FindProperty( "m_RendererDataList" );
		rendererList.arraySize = 2;
		rendererList.GetArrayElementAtIndex( 0 ).objectReferenceValue = forwardRenderer;
		rendererList.GetArrayElementAtIndex( DeferredRendererIndex ).objectReferenceValue = deferredRenderer;
		serializedAsset.FindProperty( "m_DefaultRendererIndex" ).intValue = 0;
		serializedAsset.ApplyModifiedPropertiesWithoutUndo();
		EditorUtility.SetDirty( pipelineAsset );

		log.Append( "created " + PipelineAssetPath + " (Forward renderer 0, Deferred renderer 1); " );
		return pipelineAsset;
	}

	static UniversalRendererData CreateRendererData(string path, RenderingMode renderingMode)
	{
		var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
		rendererData.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>( DefaultPostProcessDataPath );
		rendererData.renderingMode = renderingMode;
		AssetDatabase.CreateAsset( rendererData, path );

		// add the feature the same way the renderer inspector does (sub asset + local file id map)
		var feature = ScriptableObject.CreateInstance<PALDeferredFeature>();
		feature.name = "PALDeferredFeature";
		AssetDatabase.AddObjectToAsset( feature, rendererData );
		AssetDatabase.TryGetGUIDAndLocalFileIdentifier( feature, out string _, out long localId );

		var serializedData = new SerializedObject( rendererData );
		SerializedProperty features = serializedData.FindProperty( "m_RendererFeatures" );
		SerializedProperty featureMap = serializedData.FindProperty( "m_RendererFeatureMap" );
		features.arraySize++;
		features.GetArrayElementAtIndex( features.arraySize - 1 ).objectReferenceValue = feature;
		featureMap.arraySize++;
		featureMap.GetArrayElementAtIndex( featureMap.arraySize - 1 ).longValue = localId;
		serializedData.ApplyModifiedPropertiesWithoutUndo();

		rendererData.SetDirty();
		EditorUtility.SetDirty( rendererData );
		return rendererData;
	}

	static void UpgradeMaterials(System.Text.StringBuilder log)
	{
		Shader lit = Shader.Find( "Universal Render Pipeline/Lit" );
		Shader unlit = Shader.Find( "Universal Render Pipeline/Unlit" );
		var standardUpgraders = new List<MaterialUpgrader>
		{
			new StandardUpgrader( "Standard" ),
			new StandardUpgrader( "Standard (Specular setup)" ),
		};

		int upgraded = 0;
		foreach( string guid in AssetDatabase.FindAssets( "t:Material", new[] { "Assets" } ) )
		{
			string path = AssetDatabase.GUIDToAssetPath( guid );
			var material = AssetDatabase.LoadAssetAtPath<Material>( path );
			if( material == null || material.shader == null ) continue;

			string shaderName = material.shader.name;
			bool isBuiltinShader = AssetDatabase.GetAssetPath( material.shader ) == "Resources/unity_builtin_extra";

			if( shaderName == "Standard" || shaderName == "Standard (Specular setup)" )
			{
				MaterialUpgrader.Upgrade( material, standardUpgraders, MaterialUpgrader.UpgradeFlags.None );
			}
			else if( isBuiltinShader && shaderName.StartsWith( "Unlit/" ) && unlit != null )
			{
				ReplaceShaderKeepingTextureAndColor( material, unlit );
			}
			else if( isBuiltinShader && !shaderName.StartsWith( "Hidden/" ) && !shaderName.StartsWith( "Universal Render Pipeline/" ) && lit != null )
			{
				ReplaceShaderKeepingTextureAndColor( material, lit );
			}
			else
			{
				continue;
			}

			EditorUtility.SetDirty( material );
			upgraded++;
			log.Append( path + " (" + shaderName + " -> " + material.shader.name + "), " );
		}
		log.Append( upgraded + " material(s) upgraded; " );
	}

	static void ReplaceShaderKeepingTextureAndColor(Material material, Shader shader)
	{
		Texture mainTexture = material.HasProperty( "_MainTex" ) ? material.GetTexture( "_MainTex" ) : null;
		Vector2 scale = material.HasProperty( "_MainTex" ) ? material.GetTextureScale( "_MainTex" ) : Vector2.one;
		Vector2 offset = material.HasProperty( "_MainTex" ) ? material.GetTextureOffset( "_MainTex" ) : Vector2.zero;
		Color color = material.HasProperty( "_Color" ) ? material.GetColor( "_Color" ) : Color.white;

		material.shader = shader;
		material.SetTexture( "_BaseMap", mainTexture );
		material.SetTextureScale( "_BaseMap", scale );
		material.SetTextureOffset( "_BaseMap", offset );
		material.SetColor( "_BaseColor", color );
	}

	static void UpgradeScenes(System.Text.StringBuilder log)
	{
		foreach( string guid in AssetDatabase.FindAssets( "t:Scene", new[] { "Assets/PAL" } ) )
		{
			string path = AssetDatabase.GUIDToAssetPath( guid );
			Scene scene = SceneManager.GetSceneByPath( path );
			bool wasLoaded = scene.IsValid() && scene.isLoaded;
			bool wasDirty = wasLoaded && scene.isDirty;
			if( !wasLoaded )
			{
				scene = EditorSceneManager.OpenScene( path, OpenSceneMode.Additive );
			}

			int changedCameras = 0;
			foreach( GameObject root in scene.GetRootGameObjects() )
			{
				foreach( Camera camera in root.GetComponentsInChildren<Camera>( true ) )
				{
					if( camera.renderingPath != RenderingPath.DeferredShading ) continue;

					UniversalAdditionalCameraData cameraData = camera.GetUniversalAdditionalCameraData();
					cameraData.SetRenderer( DeferredRendererIndex );
					EditorUtility.SetDirty( cameraData );
					EditorUtility.SetDirty( camera );
					changedCameras++;
				}
			}

			if( changedCameras > 0 )
			{
				EditorSceneManager.MarkSceneDirty( scene );
				if( wasDirty )
				{
					log.Append( path + ": " + changedCameras + " camera(s) set to the Deferred renderer, scene left unsaved (it had unsaved changes); " );
				}
				else
				{
					EditorSceneManager.SaveScene( scene );
					log.Append( path + ": " + changedCameras + " camera(s) set to the Deferred renderer; " );
				}
			}

			if( !wasLoaded )
			{
				EditorSceneManager.CloseScene( scene, true );
			}
		}
	}
}
