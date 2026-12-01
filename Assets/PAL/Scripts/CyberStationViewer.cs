//
// POLYGONAL AREA LIGHTS
// The MIT License (MIT)
// Copyright (c) 2016-2017 ALEXANDER PETRYAEV
//
// Viewer of the Cyber Station scene. The scene holds two copies of the same geometry:
// one lit by PAL polygonal area lights, the other by URP spot lights. Two cameras look at the
// copies from the same relative pose, side by side or one at a time (for a fair frame time).
//
// Controls (play mode):
//   Tab / 1 / 2 / 3   side by side / PAL only / spots only
//   Space             toggle the camera tour
//   RMB + mouse       look,  WASD + QE move,  Shift faster
//   [ ]               scale the intensity of both light sets
//

using UnityEngine;

[ExecuteAlways]
public class CyberStationViewer : MonoBehaviour
{
	public enum ViewMode
	{
		SideBySide,
		PALOnly,
		SpotsOnly
	};

	public Camera PALCamera;
	public Camera SpotCamera;
	public Transform PALSet;
	public Transform SpotSet;

	public ViewMode Mode = ViewMode.SideBySide;
	public bool Autopilot = true;
	public float TourSegmentDuration = 10.0f;
	public float MoveSpeed = 8.0f;
	public float LookSpeed = 3.0f;

	[Tooltip("Camera tour positions, in the space of the PAL set.")]
	public Vector3[] TourPositions = new Vector3[0];
	[Tooltip("Camera tour look-at targets, in the space of the PAL set.")]
	public Vector3[] TourTargets = new Vector3[0];

	float _tourTime;
	float _yaw;
	float _pitch;
	float _fps;
	float _fpsTimer;
	int   _fpsFrames;
	int   _palLightCount;
	int   _spotLightCount;
	GUIStyle _labelStyle;

	Vector3 SpotOffset
	{
		get { return ( PALSet && SpotSet ) ? ( SpotSet.position - PALSet.position ) : Vector3.zero; }
	}

	void OnEnable()
	{
		CountLights();
		ApplyMode();
		if( PALCamera )
		{
			Vector3 euler = PALCamera.transform.eulerAngles;
			_yaw = euler.y;
			_pitch = euler.x > 180.0f ? euler.x - 360.0f : euler.x;
		}
	}

	void OnValidate()
	{
		ApplyMode();
	}

	void CountLights()
	{
		_palLightCount = PALSet ? PALSet.GetComponentsInChildren<MeshAreaLight>().Length : 0;
		_spotLightCount = SpotSet ? SpotSet.GetComponentsInChildren<Light>().Length : 0;
	}

	public void ApplyMode()
	{
		if( !PALCamera || !SpotCamera ) return;

		switch( Mode )
		{
		case ViewMode.SideBySide:
			PALCamera.rect = new Rect( 0.0f, 0.0f, 0.5f, 1.0f );
			SpotCamera.rect = new Rect( 0.5f, 0.0f, 0.5f, 1.0f );
			PALCamera.enabled = true;
			SpotCamera.enabled = true;
			break;
		case ViewMode.PALOnly:
			PALCamera.rect = new Rect( 0.0f, 0.0f, 1.0f, 1.0f );
			PALCamera.enabled = true;
			SpotCamera.enabled = false;
			break;
		case ViewMode.SpotsOnly:
			SpotCamera.rect = new Rect( 0.0f, 0.0f, 1.0f, 1.0f );
			PALCamera.enabled = false;
			SpotCamera.enabled = true;
			break;
		}
	}

	void Update()
	{
		if( !PALCamera || !SpotCamera ) return;

		if( Application.isPlaying )
		{
			HandleInput();
			if( Autopilot ) UpdateTour();

			_fpsFrames++;
			_fpsTimer += Time.unscaledDeltaTime;
			if( _fpsTimer >= 0.5f )
			{
				_fps = _fpsFrames / _fpsTimer;
				_fpsFrames = 0;
				_fpsTimer = 0.0f;
			}
		}

		SpotCamera.transform.SetPositionAndRotation( PALCamera.transform.position + SpotOffset, PALCamera.transform.rotation );
	}

	void UpdateTour()
	{
		int count = Mathf.Min( TourPositions.Length, TourTargets.Length );
		if( count == 0 || !PALSet ) return;

		_tourTime += Time.deltaTime;
		float segment = _tourTime / Mathf.Max( 0.1f, TourSegmentDuration );
		int i0 = Mathf.FloorToInt( segment ) % count;
		int i1 = ( i0 + 1 ) % count;
		float t = Mathf.SmoothStep( 0.0f, 1.0f, Mathf.Clamp01( ( segment - Mathf.Floor( segment ) ) * 1.6f - 0.3f ) );

		Vector3 position = PALSet.TransformPoint( Vector3.Lerp( TourPositions[i0], TourPositions[i1], t ) );
		Vector3 target = PALSet.TransformPoint( Vector3.Lerp( TourTargets[i0], TourTargets[i1], t ) );
		PALCamera.transform.SetPositionAndRotation( position, Quaternion.LookRotation( target - position, Vector3.up ) );
	}

	void SetMode(ViewMode mode)
	{
		Mode = mode;
		ApplyMode();
	}

	void ScaleRigs(float factor)
	{
		foreach( Transform set in new Transform[] { PALSet, SpotSet } )
		{
			if( !set ) continue;
			CyberStationLightRig rig = set.GetComponent<CyberStationLightRig>();
			if( !rig ) continue;
			rig.IntensityScale = Mathf.Clamp( rig.IntensityScale * factor, 0.05f, 20.0f );
			rig.Apply();
		}
	}

	void HandleInput()
	{
		#if ENABLE_LEGACY_INPUT_MANAGER
		if( Input.GetKeyDown( KeyCode.Tab ) ) SetMode( (ViewMode)( ( (int)Mode + 1 ) % 3 ) );
		if( Input.GetKeyDown( KeyCode.Alpha1 ) ) SetMode( ViewMode.SideBySide );
		if( Input.GetKeyDown( KeyCode.Alpha2 ) ) SetMode( ViewMode.PALOnly );
		if( Input.GetKeyDown( KeyCode.Alpha3 ) ) SetMode( ViewMode.SpotsOnly );
		if( Input.GetKeyDown( KeyCode.LeftBracket ) ) ScaleRigs( 1.0f / 1.25f );
		if( Input.GetKeyDown( KeyCode.RightBracket ) ) ScaleRigs( 1.25f );
		if( Input.GetKeyDown( KeyCode.Space ) )
		{
			Autopilot = !Autopilot;
			SyncAnglesFromCamera();
		}

		Vector3 move = Vector3.zero;
		if( Input.GetKey( KeyCode.W ) ) move += Vector3.forward;
		if( Input.GetKey( KeyCode.S ) ) move += Vector3.back;
		if( Input.GetKey( KeyCode.A ) ) move += Vector3.left;
		if( Input.GetKey( KeyCode.D ) ) move += Vector3.right;
		if( Input.GetKey( KeyCode.E ) ) move += Vector3.up;
		if( Input.GetKey( KeyCode.Q ) ) move += Vector3.down;
		bool look = Input.GetMouseButton( 1 );

		if( ( look || move != Vector3.zero ) && Autopilot )
		{
			Autopilot = false;
			SyncAnglesFromCamera();
		}

		if( Autopilot ) return;

		Transform cameraTransform = PALCamera.transform;
		if( look )
		{
			_yaw += Input.GetAxis( "Mouse X" ) * LookSpeed;
			_pitch = Mathf.Clamp( _pitch - Input.GetAxis( "Mouse Y" ) * LookSpeed, -89.0f, 89.0f );
			cameraTransform.rotation = Quaternion.Euler( _pitch, _yaw, 0.0f );
		}
		float speed = MoveSpeed * ( Input.GetKey( KeyCode.LeftShift ) ? 4.0f : 1.0f );
		cameraTransform.position += cameraTransform.TransformDirection( move ) * speed * Time.deltaTime;
		#endif
	}

	void SyncAnglesFromCamera()
	{
		Vector3 euler = PALCamera.transform.eulerAngles;
		_yaw = euler.y;
		_pitch = euler.x > 180.0f ? euler.x - 360.0f : euler.x;
	}

	void OnGUI()
	{
		if( !Application.isPlaying || !PALCamera || !SpotCamera ) return;

		if( _labelStyle == null )
		{
			_labelStyle = new GUIStyle( GUI.skin.box );
			_labelStyle.alignment = TextAnchor.MiddleLeft;
			_labelStyle.fontSize = 14;
			_labelStyle.padding = new RectOffset( 10, 10, 6, 6 );
		}

		if( PALCamera.enabled )
		{
			DrawViewportLabel( PALCamera, "PAL  ·  " + _palLightCount + " polygonal area lights" );
		}
		if( SpotCamera.enabled )
		{
			DrawViewportLabel( SpotCamera, "URP Forward+  ·  " + _spotLightCount + " spot lights" );
		}

		string stats = _fps.ToString( "F0" ) + " fps  (" + ( _fps > 0 ? ( 1000.0f / _fps ).ToString( "F1" ) : "-" ) + " ms)";
		if( Mode == ViewMode.SideBySide ) stats += "  -  both views; press 2 / 3 to time one light set";
		string help = "Tab/1/2/3 view   Space tour " + ( Autopilot ? "[on]" : "[off]" ) + "   RMB+mouse look   WASD QE move   [ ] intensity";
		GUI.Label( new Rect( 12, Screen.height - 64, Screen.width - 24, 26 ), stats, _labelStyle );
		GUI.Label( new Rect( 12, Screen.height - 34, Screen.width - 24, 26 ), help, _labelStyle );
	}

	void DrawViewportLabel(Camera camera, string text)
	{
		Rect pixelRect = camera.pixelRect;
		float top = Screen.height - ( pixelRect.y + pixelRect.height );
		GUI.Label( new Rect( pixelRect.x + 12, top + 12, Mathf.Min( 420, pixelRect.width - 24 ), 28 ), text, _labelStyle );
	}
}
