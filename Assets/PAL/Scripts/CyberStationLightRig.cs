//
// POLYGONAL AREA LIGHTS
// The MIT License (MIT)
// Copyright (c) 2016-2017 ALEXANDER PETRYAEV
//
// One exposure knob for a whole light set of the Cyber Station scene: scales every MeshAreaLight
// and every Light below this object relative to the values the scene builder generated.
// Spot light ranges follow the square root of the scale (inverse-square falloff).
//

using UnityEngine;

[ExecuteAlways]
public class CyberStationLightRig : MonoBehaviour
{
	[Min(0.0f)]
	public float IntensityScale = 1.0f;

	[SerializeField, HideInInspector] float[] _baseIntensities = new float[0];
	[SerializeField, HideInInspector] float[] _baseRanges = new float[0];

	public int AreaLightCount { get { return GetComponentsInChildren<MeshAreaLight>( true ).Length; } }
	public int PunctualLightCount { get { return GetComponentsInChildren<Light>( true ).Length; } }

	public void CaptureBaseValues()
	{
		MeshAreaLight[] areaLights = GetComponentsInChildren<MeshAreaLight>( true );
		Light[] lights = GetComponentsInChildren<Light>( true );

		_baseIntensities = new float[areaLights.Length + lights.Length];
		_baseRanges = new float[lights.Length];
		for( int i=0; i<areaLights.Length; i++ )
		{
			_baseIntensities[i] = areaLights[i].Intensity;
		}
		for( int i=0; i<lights.Length; i++ )
		{
			_baseIntensities[areaLights.Length + i] = lights[i].intensity;
			_baseRanges[i] = lights[i].range;
		}
		IntensityScale = 1.0f;
	}

	void OnValidate()
	{
		Apply();
	}

	public void Apply()
	{
		MeshAreaLight[] areaLights = GetComponentsInChildren<MeshAreaLight>( true );
		Light[] lights = GetComponentsInChildren<Light>( true );
		if( _baseIntensities.Length != areaLights.Length + lights.Length || _baseRanges.Length != lights.Length )
		{
			return; // hierarchy changed since the builder captured it
		}

		float rangeScale = Mathf.Sqrt( IntensityScale );
		for( int i=0; i<areaLights.Length; i++ )
		{
			areaLights[i].Intensity = _baseIntensities[i] * IntensityScale;
		}
		for( int i=0; i<lights.Length; i++ )
		{
			lights[i].intensity = _baseIntensities[areaLights.Length + i] * IntensityScale;
			lights[i].range = Mathf.Max( 0.5f, _baseRanges[i] * rangeScale );
		}
	}
}
