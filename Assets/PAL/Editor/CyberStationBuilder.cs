//
// POLYGONAL AREA LIGHTS
// The MIT License (MIT)
// Copyright (c) 2016-2017 ALEXANDER PETRYAEV
//
// PAL > Build Cyber Station Scene
//
// Generates Assets/PAL/CyberStation.unity: an abstract cyberpunk train station (platforms, trussed arch canopy,
// a train, a footbridge) in front of a procedural city skyline. The geometry is built twice:
//
//   CyberStation_PAL    PAL/Opaque materials, lit by a few dozen MeshAreaLight polygons
//                       (strips, hexagons, triangles, octagons, parallelograms, train windows, billboards).
//   CyberStation_Spots  the same geometry with URP/Lit materials, lit by URP spot lights only (Forward+ renderer).
//                       Every PAL polygon is approximated by several spots sampled over its surface, all facing
//                       along the polygon normal; their total intensity is PAL intensity * polygon area.
//
// Neither set casts shadows (PAL has no occlusion), environment reflections are off on the URP materials, and
// both sets share the same flat ambient, fog, textures and emissive emitter meshes, so the light model is the
// only difference. Re-running the builder regenerates the scene and everything under Assets/PAL/CyberStation.
//

using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class CyberStationBuilder
{
	const string OutputFolder = "Assets/PAL/CyberStation";
	const string ScenePath = "Assets/PAL/CyberStation.unity";
	const string MeshAssetPath = OutputFolder + "/CyberStationMeshes.asset";
	const string VolumeProfilePath = OutputFolder + "/CyberStationVolume.asset";
	const string PipelineAssetPath = "Assets/PAL/Settings/PAL_URP.asset";
	const string ForwardPlusRendererPath = "Assets/PAL/Settings/PAL_ForwardPlusRenderer.asset";
	const string DefaultPostProcessDataPath = "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset";

	// the spot set is placed far beyond the far clip plane and the fog of the PAL camera (and vice versa)
	static readonly Vector3 SpotSetOffset = new Vector3( 3000.0f, 0.0f, 0.0f );

	// total spot intensity of one polygon = PAL intensity * polygon area * SpotCalibration
	// (PAL irradiance of a small polygon ~ intensity * area * cos / d^2, i.e. a point light of intensity * area)
	const float SpotCalibration = 1.0f;
	const float SpotOuterAngle = 150.0f;
	const float SpotInnerAngle = 70.0f;
	const float SpotRangeThreshold = 0.004f;

	// Fresnel F0 of the PAL/Opaque materials (_SpecularScale). PAL specular is a mirror image of each polygon
	// at full light intensity, so without it PAL surfaces reflect ~25x more than the URP/Lit dielectrics (F0 = 0.04)
	// and bloom far more. Raise it per material for a deliberately wet / chrome look.
	const float PALSpecularF0 = 0.04f;

	static readonly Color AmbientColor = new Color( 0.030f, 0.024f, 0.060f );
	static readonly Color FogColor = new Color( 0.050f, 0.028f, 0.095f );
	static readonly Color SkyColor = new Color( 0.020f, 0.012f, 0.045f );
	const float FogDensity = 0.0045f;

	// palette
	static readonly Color Cyan    = new Color( 0.10f, 0.85f, 1.00f );
	static readonly Color Magenta = new Color( 1.00f, 0.15f, 0.70f );
	static readonly Color Violet  = new Color( 0.55f, 0.25f, 1.00f );
	static readonly Color Amber   = new Color( 1.00f, 0.55f, 0.10f );
	static readonly Color Acid    = new Color( 0.45f, 1.00f, 0.25f );
	static readonly Color HotPink = new Color( 1.00f, 0.15f, 0.40f );
	static readonly Color IceWhite= new Color( 0.70f, 0.92f, 1.00f );

	#region Surfaces

	enum Surface
	{
		Floor,
		Concrete,
		Metal,
		Panel,
		Train,
		Tower,
		Ground
	};

	class SurfaceStyle
	{
		public string Name;
		public float Tile;           // meters per texture repeat
		public float PALPhong;       // 0 = no PAL specular
		public float URPSmoothness;
		public System.Func<float,float,Color> Pattern;
	}

	static SurfaceStyle[] Styles()
	{
		return new SurfaceStyle[]
		{
			new SurfaceStyle { Name = "Floor",    Tile = 4.0f,  PALPhong = 40.0f, URPSmoothness = 0.75f, Pattern = FloorPattern },
			new SurfaceStyle { Name = "Concrete", Tile = 6.0f,  PALPhong = 0.0f,  URPSmoothness = 0.15f, Pattern = ConcretePattern },
			new SurfaceStyle { Name = "Metal",    Tile = 2.0f,  PALPhong = 20.0f, URPSmoothness = 0.60f, Pattern = MetalPattern },
			new SurfaceStyle { Name = "Panel",    Tile = 3.0f,  PALPhong = 8.0f,  URPSmoothness = 0.35f, Pattern = PanelPattern },
			new SurfaceStyle { Name = "Train",    Tile = 4.0f,  PALPhong = 30.0f, URPSmoothness = 0.65f, Pattern = TrainPattern },
			new SurfaceStyle { Name = "Tower",    Tile = 8.0f,  PALPhong = 0.0f,  URPSmoothness = 0.30f, Pattern = TowerPattern },
			new SurfaceStyle { Name = "Ground",   Tile = 10.0f, PALPhong = 0.0f,  URPSmoothness = 0.10f, Pattern = GroundPattern },
		};
	}

	// decorative emissive geometry that is NOT a light source (city windows etc.)
	static readonly string[] GlowNames = { "WindowWarm", "WindowCyan", "WindowPink", "Signal" };
	static readonly Color[] GlowColors =
	{
		new Color( 1.00f, 0.70f, 0.40f ) * 1.1f,
		new Color( 0.40f, 0.90f, 1.00f ) * 1.1f,
		new Color( 1.00f, 0.35f, 0.80f ) * 1.0f,
		new Color( 1.00f, 0.10f, 0.15f ) * 3.0f,
	};
	const int GlowWarm = 0, GlowCyan = 1, GlowPink = 2, GlowSignal = 3;

	class AreaLightDef
	{
		public string Name;
		public Vector3[] Vertices;   // station space, counter-clockwise around the emission direction
		public Color Color;
		public float Intensity;
		public int Spots;
	}

	#endregion

	#region MeshBuilder

	class MeshBuilder
	{
		public readonly List<Vector3> Vertices = new List<Vector3>();
		public readonly List<Vector3> Normals = new List<Vector3>();
		public readonly List<Vector2> UVs = new List<Vector2>();
		public readonly List<int> Triangles = new List<int>();
		public float Tile = 1.0f;

		public MeshBuilder(float tile) { Tile = tile; }

		// convex polygon with a flat normal; winding is fixed up to face the normal
		public void Polygon(IList<Vector3> points, Vector3 normal)
		{
			normal.Normalize();
			Vector3 u = Mathf.Abs( normal.y ) > 0.9f ? Vector3.right : Vector3.Cross( Vector3.up, normal ).normalized;
			Vector3 v = Vector3.Cross( normal, u );
			int start = Vertices.Count;
			for( int i=0; i<points.Count; i++ )
			{
				Vertices.Add( points[i] );
				Normals.Add( normal );
				UVs.Add( new Vector2( Vector3.Dot( points[i], u ), Vector3.Dot( points[i], v ) ) / Tile );
			}
			bool flip = Vector3.Dot( Vector3.Cross( points[1] - points[0], points[2] - points[0] ), normal ) < 0.0f;
			for( int i=1; i<points.Count-1; i++ )
			{
				Triangles.Add( start );
				Triangles.Add( start + ( flip ? i + 1 : i ) );
				Triangles.Add( start + ( flip ? i : i + 1 ) );
			}
		}

		public void Quad(Vector3 center, Vector3 halfA, Vector3 halfB, Vector3 normal)
		{
			Polygon( new Vector3[] { center - halfA - halfB, center + halfA - halfB, center + halfA + halfB, center - halfA + halfB }, normal );
		}

		public void Box(Vector3 center, Quaternion rotation, Vector3 size)
		{
			Vector3 x = rotation * Vector3.right * ( size.x * 0.5f );
			Vector3 y = rotation * Vector3.up * ( size.y * 0.5f );
			Vector3 z = rotation * Vector3.forward * ( size.z * 0.5f );
			Quad( center + x, y, z, x );
			Quad( center - x, y, z, -x );
			Quad( center + y, x, z, y );
			Quad( center - y, x, z, -y );
			Quad( center + z, x, y, z );
			Quad( center - z, x, y, -z );
		}

		public void AABB(float x0, float y0, float z0, float x1, float y1, float z1)
		{
			Vector3 min = new Vector3( Mathf.Min( x0, x1 ), Mathf.Min( y0, y1 ), Mathf.Min( z0, z1 ) );
			Vector3 max = new Vector3( Mathf.Max( x0, x1 ), Mathf.Max( y0, y1 ), Mathf.Max( z0, z1 ) );
			Box( ( min + max ) * 0.5f, Quaternion.identity, max - min );
		}

		// box of cross-section width x height stretched from a to b
		public void Beam(Vector3 a, Vector3 b, float width, float height)
		{
			Vector3 direction = b - a;
			float length = direction.magnitude;
			if( length < 1e-4f ) return;
			Vector3 up = Mathf.Abs( direction.normalized.y ) > 0.99f ? Vector3.forward : Vector3.up;
			Box( ( a + b ) * 0.5f, Quaternion.LookRotation( direction, up ), new Vector3( width, height, length ) );
		}

		// thin slab spanning a..b in the XY plane and zLength along Z
		public void SlabXY(Vector3 a, Vector3 b, float zLength, float thickness)
		{
			Vector3 direction = b - a;
			Quaternion rotation = Quaternion.FromToRotation( Vector3.right, direction.normalized );
			Box( ( a + b ) * 0.5f, rotation, new Vector3( direction.magnitude, thickness, zLength ) );
		}

		public void Prism(Vector3 bottom, float height, float radius, int sides)
		{
			Vector3[] ring = new Vector3[sides];
			for( int i=0; i<sides; i++ )
			{
				float angle = ( i + 0.5f ) * Mathf.PI * 2.0f / sides;
				ring[i] = new Vector3( Mathf.Cos( angle ), 0.0f, Mathf.Sin( angle ) ) * radius;
			}
			Vector3 top = bottom + Vector3.up * height;
			Vector3[] topCap = new Vector3[sides];
			Vector3[] bottomCap = new Vector3[sides];
			for( int i=0; i<sides; i++ )
			{
				Vector3 r0 = ring[i];
				Vector3 r1 = ring[( i + 1 ) % sides];
				Vector3 outward = ( r0 + r1 ).normalized;
				Polygon( new Vector3[] { bottom + r0, bottom + r1, top + r1, top + r0 }, outward );
				topCap[i] = top + r0;
				bottomCap[i] = bottom + r0;
			}
			Polygon( topCap, Vector3.up );
			Polygon( bottomCap, Vector3.down );
		}

		public Mesh ToMesh(string name)
		{
			Mesh mesh = new Mesh();
			mesh.name = name;
			mesh.indexFormat = IndexFormat.UInt32;
			mesh.SetVertices( Vertices );
			mesh.SetNormals( Normals );
			mesh.SetUVs( 0, UVs );
			mesh.SetTriangles( Triangles, 0 );
			mesh.RecalculateBounds();
			mesh.RecalculateTangents();
			return mesh;
		}
	}

	#endregion

	#region Polygons

	// in-plane frame: B is "up" (projection of upHint), T = B x N, so (T,B,N) gives CCW polygons facing N
	static void Frame(Vector3 normal, Vector3 upHint, out Vector3 t, out Vector3 b)
	{
		t = Vector3.Cross( upHint, normal ).normalized;
		b = Vector3.Cross( normal, t ).normalized;
	}

	static Vector3[] Rect(Vector3 center, Vector3 normal, Vector3 upHint, float width, float height)
	{
		return Parallelogram( center, normal, upHint, width, height, 0.0f );
	}

	static Vector3[] Parallelogram(Vector3 center, Vector3 normal, Vector3 upHint, float width, float height, float skew)
	{
		Vector3 t, b;
		Frame( normal, upHint, out t, out b );
		float w = width * 0.5f, h = height * 0.5f, s = skew * 0.5f;
		return new Vector3[]
		{
			center + t * ( -w - s ) - b * h,
			center + t * (  w - s ) - b * h,
			center + t * (  w + s ) + b * h,
			center + t * ( -w + s ) + b * h,
		};
	}

	static Vector3[] RegularPolygon(Vector3 center, Vector3 normal, Vector3 upHint, float radius, int sides, float phaseDegrees)
	{
		Vector3 t, b;
		Frame( normal, upHint, out t, out b );
		Vector3[] points = new Vector3[sides];
		for( int i=0; i<sides; i++ )
		{
			float angle = ( phaseDegrees + 360.0f * i / sides ) * Mathf.Deg2Rad;
			points[i] = center + ( t * Mathf.Cos( angle ) + b * Mathf.Sin( angle ) ) * radius;
		}
		return points;
	}

	static Vector3 PolygonNormal(Vector3[] polygon)
	{
		// Newell's method; for the (T,B,N) construction above this equals cross(v1-v0, v2-v0) direction,
		// which is the direction MeshAreaLight emits to.
		Vector3 normal = Vector3.zero;
		for( int i=0; i<polygon.Length; i++ )
		{
			Vector3 a = polygon[i];
			Vector3 c = polygon[( i + 1 ) % polygon.Length];
			normal.x += ( a.y - c.y ) * ( a.z + c.z );
			normal.y += ( a.z - c.z ) * ( a.x + c.x );
			normal.z += ( a.x - c.x ) * ( a.y + c.y );
		}
		// Newell's formula is right-handed; Unity's Vector3.Cross uses the same formula, so match its sign
		Vector3 reference = Vector3.Cross( polygon[1] - polygon[0], polygon[2] - polygon[0] );
		normal.Normalize();
		return Vector3.Dot( normal, reference ) < 0.0f ? -normal : normal;
	}

	static Vector3 PolygonCentroid(Vector3[] polygon)
	{
		Vector3 sum = Vector3.zero;
		foreach( Vector3 p in polygon ) sum += p;
		return sum / polygon.Length;
	}

	static void PolygonBasis(Vector3[] polygon, out Vector3 normal, out Vector3 t, out Vector3 b)
	{
		normal = PolygonNormal( polygon );
		t = ( polygon[1] - polygon[0] ).normalized;
		b = Vector3.Cross( normal, t ).normalized;
	}

	static float PolygonArea(Vector3[] polygon)
	{
		Vector3 normal, t, b;
		PolygonBasis( polygon, out normal, out t, out b );
		float area = 0.0f;
		for( int i=0; i<polygon.Length; i++ )
		{
			Vector3 p0 = polygon[i], p1 = polygon[( i + 1 ) % polygon.Length];
			area += Vector3.Dot( p0, t ) * Vector3.Dot( p1, b ) - Vector3.Dot( p1, t ) * Vector3.Dot( p0, b );
		}
		return Mathf.Abs( area ) * 0.5f;
	}

	// 'count' points spread over a convex polygon (cell centers of a grid fitted to the polygon)
	static List<Vector3> SamplePolygon(Vector3[] polygon, int count)
	{
		Vector3 normal, t, b;
		PolygonBasis( polygon, out normal, out t, out b );
		Vector3 centroid = PolygonCentroid( polygon );

		Vector2[] p2 = new Vector2[polygon.Length];
		Vector2 min = new Vector2( float.MaxValue, float.MaxValue );
		Vector2 max = new Vector2( float.MinValue, float.MinValue );
		for( int i=0; i<polygon.Length; i++ )
		{
			Vector3 d = polygon[i] - centroid;
			p2[i] = new Vector2( Vector3.Dot( d, t ), Vector3.Dot( d, b ) );
			min = Vector2.Min( min, p2[i] );
			max = Vector2.Max( max, p2[i] );
		}
		Vector2 size = max - min;

		List<Vector2> inside = new List<Vector2>();
		for( float density = 1.0f; density < 32.0f; density += 0.25f )
		{
			int nx = Mathf.Max( 1, Mathf.RoundToInt( Mathf.Sqrt( count * density * size.x / Mathf.Max( size.y, 1e-3f ) ) ) );
			int ny = Mathf.Max( 1, Mathf.RoundToInt( count * density / nx ) );
			inside.Clear();
			for( int iy=0; iy<ny; iy++ )
			{
				for( int ix=0; ix<nx; ix++ )
				{
					Vector2 q = min + new Vector2( size.x * ( ix + 0.5f ) / nx, size.y * ( iy + 0.5f ) / ny );
					if( InsideConvex( p2, q ) ) inside.Add( q );
				}
			}
			if( inside.Count >= count ) break;
		}

		List<Vector3> result = new List<Vector3>();
		if( inside.Count == 0 )
		{
			result.Add( centroid );
			return result;
		}
		int taken = Mathf.Min( count, inside.Count );
		for( int i=0; i<taken; i++ )
		{
			Vector2 q = inside[Mathf.Min( inside.Count - 1, Mathf.FloorToInt( ( i + 0.5f ) * inside.Count / taken ) )];
			result.Add( centroid + t * q.x + b * q.y );
		}
		return result;
	}

	static bool InsideConvex(Vector2[] polygon, Vector2 q)
	{
		bool hasPositive = false, hasNegative = false;
		for( int i=0; i<polygon.Length; i++ )
		{
			Vector2 a = polygon[i], c = polygon[( i + 1 ) % polygon.Length];
			float cross = ( c.x - a.x ) * ( q.y - a.y ) - ( c.y - a.y ) * ( q.x - a.x );
			if( cross > 1e-5f ) hasPositive = true;
			if( cross < -1e-5f ) hasNegative = true;
		}
		return !( hasPositive && hasNegative );
	}

	// thin metal frame along the edges of a polygon, pushed back against the emission direction
	static void PolygonFrame(MeshBuilder metal, Vector3[] polygon, float thickness, float setBack)
	{
		Vector3 normal = PolygonNormal( polygon );
		Vector3 offset = -normal * setBack;
		for( int i=0; i<polygon.Length; i++ )
		{
			Vector3 a = polygon[i] + offset, c = polygon[( i + 1 ) % polygon.Length] + offset;
			Vector3 dir = ( c - a ).normalized;
			metal.Beam( a - dir * thickness * 0.5f, c + dir * thickness * 0.5f, thickness, thickness );
		}
	}

	#endregion

	#region Station

	static float ArchTop(float x)   { return 10.0f + 3.5f * Mathf.Cos( Mathf.PI * x / 34.0f ); }
	static float ArchLower(float x) { return ArchTop( x ) - 1.3f; }

	static void AddLight(List<AreaLightDef> lights, string name, Vector3[] vertices, Color color, float intensity, int spots)
	{
		lights.Add( new AreaLightDef { Name = name, Vertices = vertices, Color = color, Intensity = intensity, Spots = spots } );
	}

	static void BuildStation(MeshBuilder[] g, MeshBuilder[] glow, List<AreaLightDef> lights)
	{
		MeshBuilder floor = g[(int)Surface.Floor];
		MeshBuilder concrete = g[(int)Surface.Concrete];
		MeshBuilder metal = g[(int)Surface.Metal];
		MeshBuilder panel = g[(int)Surface.Panel];
		MeshBuilder train = g[(int)Surface.Train];

		const float PlatformTop = 1.25f;
		const float Z0 = -62.0f, Z1 = 62.0f;

		// ground
		g[(int)Surface.Ground].Polygon( new Vector3[]
		{
			new Vector3( -480, 0, -200 ), new Vector3( 480, 0, -200 ), new Vector3( 480, 0, 520 ), new Vector3( -480, 0, 520 )
		}, Vector3.up );

		// platforms: A at x in [-16,-6] (against the wall), B at x in [6,16] (open to the city)
		for( int s=-1; s<=1; s+=2 )
		{
			float inner = 6.0f * s, outer = 16.0f * s;
			concrete.AABB( inner, 0.0f, Z0, outer, 1.1f, Z1 );
			floor.AABB( inner + 0.15f * s, 1.1f, Z0, outer, PlatformTop, Z1 );
			metal.AABB( inner + 0.05f * s, PlatformTop, Z0, inner + 0.3f * s, PlatformTop + 0.025f, Z1 );
			// tactile strip next to the edge light
			panel.AABB( inner + 0.75f * s, PlatformTop, Z0, inner + 1.2f * s, PlatformTop + 0.01f, Z1 );
			// stair wells at the far ends
			concrete.AABB( 13.0f * s, PlatformTop, Z1 - 8.0f, 15.5f * s, PlatformTop + 1.0f, Z1 - 7.8f );
			concrete.AABB( 13.0f * s, PlatformTop, Z1 - 7.8f, 13.2f * s, PlatformTop + 1.0f, Z1 - 1.0f );

			// benches between the canopy frames
			for( int k=0; k<5; k++ )
			{
				float zc = -45.0f + 20.0f * k;
				float bx = 13.8f * s;
				panel.AABB( bx - 0.3f, PlatformTop + 0.45f, zc - 1.5f, bx + 0.3f, PlatformTop + 0.55f, zc + 1.5f );
				metal.AABB( bx - 0.25f, PlatformTop, zc - 1.2f, bx + 0.25f, PlatformTop + 0.45f, zc - 1.0f );
				metal.AABB( bx - 0.25f, PlatformTop, zc + 1.0f, bx + 0.25f, PlatformTop + 0.45f, zc + 1.2f );
				panel.AABB( bx + 0.25f * s, PlatformTop + 0.55f, zc - 1.5f, bx + 0.32f * s, PlatformTop + 1.1f, zc + 1.5f );
			}

			// ticket monoliths
			for( int k=0; k<3; k++ )
			{
				float zc = -30.0f + 30.0f * k + 4.5f;
				panel.AABB( 15.2f * s, PlatformTop, zc - 0.5f, 15.7f * s, PlatformTop + 2.4f, zc + 0.5f );
				metal.AABB( 15.15f * s, PlatformTop + 2.4f, zc - 0.55f, 15.75f * s, PlatformTop + 2.5f, zc + 0.55f );
			}
		}

		// platform B fence (city side)
		for( float z=Z0; z<=Z1 + 0.01f; z+=2.0f )
		{
			metal.AABB( 15.9f, PlatformTop, z - 0.04f, 16.0f, PlatformTop + 1.15f, z + 0.04f );
		}
		metal.AABB( 15.88f, PlatformTop + 1.15f, Z0, 16.02f, PlatformTop + 1.23f, Z1 );
		metal.AABB( 15.92f, PlatformTop + 0.55f, Z0, 15.98f, PlatformTop + 0.60f, Z1 );

		// back wall behind platform A, pilasters every 6 m, skirting and cornice
		concrete.AABB( -17.5f, 0.0f, Z0, -16.4f, 14.0f, Z1 );
		for( float z=-60.0f; z<=60.01f; z+=6.0f )
		{
			metal.AABB( -16.4f, PlatformTop, z - 0.4f, -15.9f, 14.0f, z + 0.4f );
			metal.AABB( -16.0f, 12.3f, z - 0.15f, -14.6f, 12.6f, z + 0.15f ); // brackets under the canopy
		}
		panel.AABB( -16.4f, PlatformTop, Z0, -16.1f, PlatformTop + 0.35f, Z1 );
		panel.AABB( -16.4f, 12.3f, Z0, -15.8f, 12.8f, Z1 );
		concrete.AABB( -17.5f, 14.0f, Z0, -15.5f, 14.6f, Z1 );

		// wall billboards (area lights facing +x into the station), each in its own bay
		{
			Vector3 n = Vector3.right;
			const float x = -16.3f;
			Vector3[] magentaRect = Rect( new Vector3( x, 7.0f, -39.0f ), n, Vector3.up, 4.4f, 9.0f );
			Vector3[] cyanTriangle = RegularPolygon( new Vector3( x, 6.8f, -15.0f ), n, Vector3.up, 2.8f, 3, 90.0f );
			Vector3[] amberHexagon = RegularPolygon( new Vector3( x, 6.8f, 9.0f ), n, Vector3.up, 2.4f, 6, 90.0f );
			Vector3[] violetSkew = Parallelogram( new Vector3( x, 7.0f, 33.0f ), n, Vector3.up, 3.2f, 8.5f, 1.4f );
			AddLight( lights, "Wall_MagentaRect", magentaRect, Magenta, 0.8f, 9 );
			AddLight( lights, "Wall_CyanTriangle", cyanTriangle, Cyan, 1.0f, 6 );
			AddLight( lights, "Wall_AmberHexagon", amberHexagon, Amber, 0.9f, 8 );
			AddLight( lights, "Wall_VioletParallelogram", violetSkew, Violet, 0.9f, 8 );
			foreach( Vector3[] p in new Vector3[][] { magentaRect, cyanTriangle, amberHexagon, violetSkew } )
			{
				PolygonFrame( metal, p, 0.18f, 0.1f );
			}
		}

		// canopy: trussed arches every 10 m on tree columns
		const int ChordSegments = 12;
		for( int k=0; k<=12; k++ )
		{
			float z = -60.0f + 10.0f * k;

			for( int s=-1; s<=1; s+=2 )
			{
				float cx = 11.0f * s;
				metal.Prism( new Vector3( cx, PlatformTop, z ), 9.0f - PlatformTop, 0.35f, 8 );
				metal.AABB( cx - 0.6f, PlatformTop, z - 0.6f, cx + 0.6f, PlatformTop + 0.08f, z + 0.6f );
				Vector3 head = new Vector3( cx, 9.0f, z );
				metal.Beam( head, new Vector3( 7.0f * s, ArchLower( 7.0f ), z ), 0.22f, 0.22f );
				metal.Beam( head, new Vector3( 15.0f * s, ArchLower( 15.0f ), z ), 0.22f, 0.22f );
				metal.Beam( head, new Vector3( cx, ArchLower( cx ), z ), 0.28f, 0.28f );
			}

			// top chord
			for( int i=0; i<ChordSegments; i++ )
			{
				float xa = -17.0f + 34.0f * i / ChordSegments, xb = -17.0f + 34.0f * ( i + 1 ) / ChordSegments;
				metal.Beam( new Vector3( xa, ArchTop( xa ), z ), new Vector3( xb, ArchTop( xb ), z ), 0.3f, 0.35f );
			}
			// lower chord and zig-zag web
			for( int j=0; j<10; j++ )
			{
				float xa = -15.0f + 3.0f * j, xb = xa + 3.0f, xm = xa + 1.5f;
				Vector3 la = new Vector3( xa, ArchLower( xa ), z ), lb = new Vector3( xb, ArchLower( xb ), z );
				Vector3 tm = new Vector3( xm, ArchTop( xm ), z );
				metal.Beam( la, lb, 0.22f, 0.25f );
				metal.Beam( la, tm, 0.12f, 0.12f );
				metal.Beam( tm, lb, 0.12f, 0.12f );
			}
			metal.Beam( new Vector3( -15.0f, ArchLower( -15.0f ), z ), new Vector3( -17.0f, ArchTop( -17.0f ), z ), 0.18f, 0.18f );
			metal.Beam( new Vector3( 15.0f, ArchLower( 15.0f ), z ), new Vector3( 17.0f, ArchTop( 17.0f ), z ), 0.18f, 0.18f );

			// catenary portal over the tracks
			metal.AABB( -5.6f, 6.2f, z - 0.08f, 5.6f, 6.35f, z + 0.08f );
			metal.AABB( -5.7f, PlatformTop, z - 0.1f, -5.5f, 6.35f, z + 0.1f );
			metal.AABB( 5.5f, PlatformTop, z - 0.1f, 5.7f, 6.35f, z + 0.1f );
		}

		// purlins
		for( float x=-16.0f; x<=16.01f; x+=4.0f )
		{
			metal.Beam( new Vector3( x, ArchTop( x ) + 0.25f, Z0 + 1.0f ), new Vector3( x, ArchTop( x ) + 0.25f, Z1 - 1.0f ), 0.2f, 0.2f );
		}
		// roof panels over the platforms, open skylight over the tracks
		for( int i=0; i<ChordSegments; i++ )
		{
			float xa = -17.0f + 34.0f * i / ChordSegments, xb = -17.0f + 34.0f * ( i + 1 ) / ChordSegments;
			if( Mathf.Abs( xa ) < 6.0f && Mathf.Abs( xb ) < 6.0f ) continue;
			if( Mathf.Abs( xa + xb ) * 0.5f < 6.0f ) continue;
			panel.SlabXY( new Vector3( xa, ArchTop( xa ) + 0.4f, 0.0f ), new Vector3( xb, ArchTop( xb ) + 0.4f, 0.0f ), Z1 - Z0 - 2.0f, 0.08f );
		}
		// skylight louvres
		for( float z=-60.0f; z<=60.01f; z+=1.5f )
		{
			for( int i=0; i<4; i++ )
			{
				float xa = -6.0f + 3.0f * i, xb = xa + 3.0f;
				metal.Beam( new Vector3( xa, ArchTop( xa ) + 0.45f, z ), new Vector3( xb, ArchTop( xb ) + 0.45f, z ), 0.12f, 0.3f );
			}
		}

		// hanging light strips (area lights facing down) with housings and hangers
		for( int s=-1; s<=1; s+=2 )
		{
			float x = 8.0f * s;
			for( int k=0; k<5; k++ )
			{
				float zc = -45.0f + 20.0f * k;
				metal.AABB( x - 0.25f, 7.22f, zc - 4.2f, x + 0.25f, 7.4f, zc + 4.2f );
				metal.Beam( new Vector3( x, 7.4f, zc - 3.6f ), new Vector3( x, ArchTop( x ) + 0.15f, zc - 3.6f ), 0.04f, 0.04f );
				metal.Beam( new Vector3( x, 7.4f, zc + 3.6f ), new Vector3( x, ArchTop( x ) + 0.15f, zc + 3.6f ), 0.04f, 0.04f );
				Color color = ( ( k + ( s > 0 ? 1 : 0 ) ) % 2 == 0 ) ? Cyan : Magenta;
				AddLight( lights, "Strip_" + ( s < 0 ? "A" : "B" ) + k, Rect( new Vector3( x, 7.19f, zc ), Vector3.down, Vector3.forward, 0.3f, 8.0f ), color, 2.5f, 4 );
			}
		}

		// hexagonal platform signs hanging from the column branches (facing the station entrance, -z)
		Color[] signColors = { Amber, Acid, HotPink };
		for( int s=-1; s<=1; s+=2 )
		{
			for( int k=0; k<3; k++ )
			{
				float z = -30.0f + 30.0f * k;
				Vector3 c = new Vector3( 13.0f * s, 5.6f, z - 0.3f );
				Vector3[] hex = RegularPolygon( c, Vector3.back, Vector3.up, 1.1f, 6, 0.0f );
				AddLight( lights, "Sign_" + ( s < 0 ? "A" : "B" ) + k, hex, signColors[( k + ( s > 0 ? 1 : 0 ) ) % 3], 2.0f, 3 );
				Vector3[] back = new Vector3[hex.Length];
				for( int i=0; i<hex.Length; i++ ) back[i] = hex[i] + Vector3.forward * 0.08f;
				panel.Polygon( back, Vector3.forward );
				PolygonFrame( metal, hex, 0.1f, 0.04f );
				// hangers from the two upper vertices to the column branch above
				for( int i=1; i<=2; i++ )
				{
					Vector3 top = hex[i];
					metal.Beam( top, new Vector3( top.x, 9.1f, top.z ), 0.03f, 0.03f );
				}
			}
		}

		// platform edge lights (area lights facing up), five segments per platform edge
		for( int s=-1; s<=1; s+=2 )
		{
			for( int k=0; k<5; k++ )
			{
				float zc = -48.0f + 24.0f * k;
				metal.AABB( 6.3f * s, PlatformTop, zc - 11.1f, 6.6f * s, PlatformTop + 0.012f, zc + 11.1f );
				AddLight( lights, "Edge_" + ( s < 0 ? "A" : "B" ) + k, Rect( new Vector3( 6.45f * s, PlatformTop + 0.02f, zc ), Vector3.up, Vector3.forward, 0.18f, 22.0f ), s < 0 ? Amber : Cyan, 1.2f, 5 );
			}
		}

		// tracks at x = -3 (with the train) and x = +3
		for( int s=-1; s<=1; s+=2 )
		{
			float tx = 3.0f * s;
			concrete.AABB( tx - 1.7f, 0.0f, -90.0f, tx + 1.7f, 0.2f, 420.0f );
			metal.AABB( tx - 0.8f, 0.2f, -90.0f, tx - 0.7f, 0.36f, 420.0f );
			metal.AABB( tx + 0.7f, 0.2f, -90.0f, tx + 0.8f, 0.36f, 420.0f );
			for( float z=-90.0f; z<140.0f; z+=0.9f )
			{
				metal.AABB( tx - 1.3f, 0.2f, z - 0.13f, tx + 1.3f, 0.28f, z + 0.13f );
			}
			// overhead contact wire
			metal.AABB( tx - 0.02f, 5.95f, -90.0f, tx + 0.02f, 6.0f, 300.0f );
		}
		concrete.AABB( -0.3f, 0.0f, -90.0f, 0.3f, 0.7f, 140.0f );

		// train on track A: three cars, windows are area lights on both sides
		const float CarLength = 22.0f, CarGap = 1.2f;
		for( int i=0; i<3; i++ )
		{
			float z0 = -52.0f + i * ( CarLength + CarGap ), z1 = z0 + CarLength, zc = ( z0 + z1 ) * 0.5f;
			train.AABB( -4.5f, 0.7f, z0, -1.5f, 4.1f, z1 );
			train.AABB( -4.2f, 4.1f, z0 + 0.5f, -1.8f, 4.5f, z1 - 0.5f );
			metal.AABB( -4.2f, 0.35f, z0 + 0.5f, -1.8f, 0.7f, z1 - 0.5f );
			metal.AABB( -4.1f, 0.3f, z0 + 1.5f, -1.9f, 0.75f, z0 + 4.5f );
			metal.AABB( -4.1f, 0.3f, z1 - 4.5f, -1.9f, 0.75f, z1 - 1.5f );
			// roof equipment
			metal.AABB( -3.6f, 4.5f, zc - 3.0f, -2.4f, 4.9f, zc + 1.0f );
			metal.AABB( -3.3f, 4.5f, zc + 4.0f, -2.7f, 5.4f, zc + 4.6f );
			metal.Beam( new Vector3( -3.0f, 5.4f, zc + 4.3f ), new Vector3( -3.0f, 5.95f, zc + 6.5f ), 0.06f, 0.06f );

			for( int side=-1; side<=1; side+=2 )
			{
				float faceX = side < 0 ? -4.5f : -1.5f;
				float lightX = faceX + 0.02f * side;
				// doors at the car ends
				metal.AABB( faceX, 0.9f, z0 + 0.4f, faceX + 0.04f * side, 3.7f, z0 + 1.7f );
				metal.AABB( faceX, 0.9f, z1 - 1.7f, faceX + 0.04f * side, 3.7f, z1 - 0.4f );
				// window mullions in front of the light band
				for( float z=zc - 9.0f; z<=zc + 9.01f; z+=1.5f )
				{
					metal.AABB( lightX, 2.2f, z - 0.05f, lightX + 0.06f * side, 3.3f, z + 0.05f );
				}
				metal.AABB( faceX, 3.3f, zc - 9.2f, faceX + 0.06f * side, 3.4f, zc + 9.2f );
				metal.AABB( faceX, 2.1f, zc - 9.2f, faceX + 0.06f * side, 2.2f, zc + 9.2f );
				AddLight( lights, "Train" + i + ( side < 0 ? "_PlatformSide" : "_TrackSide" ),
					Rect( new Vector3( lightX, 2.75f, zc ), new Vector3( side, 0, 0 ), Vector3.up, 18.0f, 1.0f ), IceWhite, 1.5f, 6 );
			}

			if( i < 2 )
			{
				metal.AABB( -3.9f, 0.9f, z1, -2.1f, 3.9f, z1 + CarGap );
			}
			else
			{
				// wedge nose with a red signal stripe
				train.AABB( -4.5f, 0.7f, z1, -1.5f, 1.6f, z1 + 2.5f );
				Vector3 a = new Vector3( 0, 4.1f, z1 ), b = new Vector3( 0, 1.6f, z1 + 2.5f );
				Vector3 slope = b - a;
				train.Box( new Vector3( -3.0f, ( a.y + b.y ) * 0.5f, ( a.z + b.z ) * 0.5f ), Quaternion.LookRotation( slope, Vector3.up ), new Vector3( 3.0f, 0.06f, slope.magnitude ) );
				for( int side=-1; side<=1; side+=2 )
				{
					float x = side < 0 ? -4.5f : -1.5f;
					train.Polygon( new Vector3[] { new Vector3( x, 1.6f, z1 ), new Vector3( x, 4.1f, z1 ), new Vector3( x, 1.6f, z1 + 2.5f ) }, new Vector3( side, 0, 0 ) );
				}
				glow[GlowSignal].Quad( new Vector3( -3.0f, 1.2f, z1 + 2.52f ), new Vector3( 1.3f, 0, 0 ), new Vector3( 0, 0.1f, 0 ), Vector3.forward );
			}
		}

		// footbridge across the tracks with two light strips under the deck
		{
			const float zc = 40.0f;
			concrete.AABB( -17.0f, 6.6f, zc - 1.5f, 17.0f, 7.0f, zc + 1.5f );
			metal.AABB( -17.0f, 6.4f, zc - 1.6f, 17.0f, 7.0f, zc - 1.4f );
			metal.AABB( -17.0f, 6.4f, zc + 1.4f, 17.0f, 7.0f, zc + 1.6f );
			for( float x=-16.5f; x<=16.51f; x+=1.5f )
			{
				metal.AABB( x - 0.03f, 7.0f, zc - 1.5f, x + 0.03f, 8.1f, zc - 1.44f );
				metal.AABB( x - 0.03f, 7.0f, zc + 1.44f, x + 0.03f, 8.1f, zc + 1.5f );
			}
			metal.AABB( -17.0f, 8.1f, zc - 1.52f, 17.0f, 8.18f, zc - 1.42f );
			metal.AABB( -17.0f, 8.1f, zc + 1.42f, 17.0f, 8.18f, zc + 1.52f );
			panel.AABB( -17.0f, 7.0f, zc - 1.49f, 17.0f, 7.6f, zc - 1.46f );
			panel.AABB( -17.0f, 7.0f, zc + 1.46f, 17.0f, 7.6f, zc + 1.49f );
			metal.Prism( new Vector3( 17.2f, 0.0f, zc ), 6.6f, 0.5f, 8 );
			AddLight( lights, "Bridge_Under0", Rect( new Vector3( 0.0f, 6.38f, zc - 0.7f ), Vector3.down, Vector3.right, 0.35f, 12.0f ), Violet, 2.5f, 5 );
			AddLight( lights, "Bridge_Under1", Rect( new Vector3( 0.0f, 6.38f, zc + 0.7f ), Vector3.down, Vector3.right, 0.35f, 12.0f ), Magenta, 2.5f, 5 );
		}
	}

	#endregion

	#region City

	struct Billboard
	{
		public Vector2 Position;   // tower center (x,z)
		public float Height;
		public float CenterY;
		public int Shape;          // 0 rect, 1 triangle, 2 hexagon, 3 tall strip, 4 octagon, 5 parallelogram
		public Color Color;
	}

	static void BuildCity(MeshBuilder[] g, MeshBuilder[] glow, List<AreaLightDef> lights, System.Random rng)
	{
		MeshBuilder tower = g[(int)Surface.Tower];
		MeshBuilder metal = g[(int)Surface.Metal];
		MeshBuilder concrete = g[(int)Surface.Concrete];

		Billboard[] billboards =
		{
			new Billboard { Position = new Vector2( -42, 125 ), Height = 46, CenterY = 34, Shape = 0, Color = Magenta },
			new Billboard { Position = new Vector2(  40, 120 ), Height = 44, CenterY = 30, Shape = 1, Color = Cyan },
			new Billboard { Position = new Vector2( -30, 235 ), Height = 75, CenterY = 55, Shape = 2, Color = Amber },
			new Billboard { Position = new Vector2(  58, 200 ), Height = 62, CenterY = 40, Shape = 3, Color = Violet },
			new Billboard { Position = new Vector2( -88, 170 ), Height = 40, CenterY = 28, Shape = 4, Color = HotPink },
			new Billboard { Position = new Vector2(  92, 150 ), Height = 60, CenterY = 45, Shape = 5, Color = Acid },
		};

		// elevated highway crossing the skyline
		const float ViaductZ = 165.0f, ViaductY = 24.0f;
		concrete.AABB( -300, ViaductY, ViaductZ - 4, 300, ViaductY + 1.2f, ViaductZ + 4 );
		metal.AABB( -300, ViaductY + 1.2f, ViaductZ - 4, 300, ViaductY + 2.0f, ViaductZ - 3.8f );
		metal.AABB( -300, ViaductY + 1.2f, ViaductZ + 3.8f, 300, ViaductY + 2.0f, ViaductZ + 4 );
		for( float x=-288.0f; x<=288.0f; x+=24.0f )
		{
			concrete.Prism( new Vector3( x, 0, ViaductZ ), ViaductY, 1.3f, 8 );
		}
		glow[GlowCyan].AABB( -300, ViaductY + 0.4f, ViaductZ - 4.05f, 300, ViaductY + 0.55f, ViaductZ - 4.0f );
		glow[GlowPink].AABB( -300, ViaductY + 0.4f, ViaductZ + 4.0f, 300, ViaductY + 0.55f, ViaductZ + 4.05f );

		// procedural towers
		const float Cell = 18.0f;
		for( float gx=-252.0f; gx<=252.0f; gx+=Cell )
		{
			for( float gz=-180.0f; gz<=450.0f; gz+=Cell )
			{
				float cx = gx + Range( rng, -3, 3 ), cz = gz + Range( rng, -3, 3 );
				float keep = (float)rng.NextDouble();
				float w = Range( rng, 8, 14 ), d = Range( rng, 8, 14 );
				float heightNoise = Mathf.PerlinNoise( cx * 0.012f + 31.7f, cz * 0.012f + 11.3f );
				float h = 12.0f + Mathf.Pow( (float)rng.NextDouble(), 2.0f ) * 70.0f + heightNoise * 60.0f;
				int tiers = 1 + rng.Next( 3 );
				int windowSeed = rng.Next();

				if( keep < 0.3f ) continue;
				if( Mathf.Abs( cx ) < 42.0f && cz < 112.0f && cz > -110.0f ) continue; // station
				if( Mathf.Abs( cx ) < 20.0f && cz < 300.0f ) continue;                   // view down the tracks
				if( Mathf.Abs( cz - ViaductZ ) < 14.0f ) continue;                        // highway
				bool nearBillboard = false;
				foreach( Billboard bb in billboards )
				{
					if( Vector2.Distance( bb.Position, new Vector2( cx, cz ) ) < 22.0f ) nearBillboard = true;
				}
				if( nearBillboard ) continue;

				AddTower( tower, metal, glow, new System.Random( windowSeed ), cx, cz, w, d, h, tiers );
			}
		}

		// billboard towers (area lights facing the station, -z)
		for( int i=0; i<billboards.Length; i++ )
		{
			Billboard bb = billboards[i];
			AddTower( tower, metal, glow, new System.Random( 1000 + i ), bb.Position.x, bb.Position.y, 18.0f, 16.0f, bb.Height, 1 );
			Vector3 c = new Vector3( bb.Position.x, bb.CenterY, bb.Position.y - 8.0f - 0.6f );
			Vector3 n = Vector3.back;
			Vector3[] polygon;
			switch( bb.Shape )
			{
			case 0:  polygon = Rect( c, n, Vector3.up, 16.0f, 9.0f ); break;
			case 1:  polygon = RegularPolygon( c, n, Vector3.up, 8.5f, 3, 90.0f ); break;
			case 2:  polygon = RegularPolygon( c, n, Vector3.up, 8.0f, 6, 0.0f ); break;
			case 3:  polygon = Rect( c, n, Vector3.up, 5.0f, 28.0f ); break;
			case 4:  polygon = RegularPolygon( c, n, Vector3.up, 7.0f, 8, 22.5f ); break;
			default: polygon = Parallelogram( c, n, Vector3.up, 12.0f, 8.0f, 4.0f ); break;
			}
			AddLight( lights, "City_Billboard" + i, polygon, bb.Color, 3.0f, 6 );
			PolygonFrame( metal, polygon, 0.5f, 0.3f );
			// brackets from the frame back to the facade
			Vector3 center = PolygonCentroid( polygon );
			metal.Beam( center + Vector3.forward * 0.3f, center + Vector3.forward * 0.62f, 1.0f, 1.0f );
		}
	}

	static float Range(System.Random rng, float min, float max)
	{
		return min + (float)rng.NextDouble() * ( max - min );
	}

	static void AddTower(MeshBuilder tower, MeshBuilder metal, MeshBuilder[] glow, System.Random rng, float cx, float cz, float w, float d, float h, int tiers)
	{
		float y = 0.0f;
		for( int t=0; t<tiers; t++ )
		{
			float tierHeight = ( t == tiers - 1 ) ? ( h - y ) : h * Range( rng, 0.35f, 0.6f ) * ( t == 0 ? 1.0f : 0.6f );
			if( tierHeight < 4.0f ) break;
			float y1 = y + tierHeight;
			tower.AABB( cx - w * 0.5f, y, cz - d * 0.5f, cx + w * 0.5f, y1, cz + d * 0.5f );
			// cornice
			metal.AABB( cx - w * 0.5f - 0.3f, y1 - 0.4f, cz - d * 0.5f - 0.3f, cx + w * 0.5f + 0.3f, y1, cz + d * 0.5f + 0.3f );
			AddWindows( glow, rng, cx, cz, w, d, y, y1 );
			y = y1;
			w *= Range( rng, 0.6f, 0.85f );
			d *= Range( rng, 0.6f, 0.85f );
		}
		if( rng.NextDouble() < 0.35 )
		{
			float mast = Range( rng, 6, 18 );
			metal.Prism( new Vector3( cx, y, cz ), mast, 0.25f, 6 );
			glow[GlowSignal].AABB( cx - 0.35f, y + mast, cz - 0.35f, cx + 0.35f, y + mast + 0.5f, cz + 0.35f );
		}
	}

	static void AddWindows(MeshBuilder[] glow, System.Random rng, float cx, float cz, float w, float d, float y0, float y1)
	{
		// faces: -z (towards the station), +x, -x, +z
		Vector3[] normals = { Vector3.back, Vector3.right, Vector3.left, Vector3.forward };
		for( int f=0; f<normals.Length; f++ )
		{
			Vector3 n = normals[f];
			float half = ( f == 0 || f == 3 ) ? w * 0.5f : d * 0.5f;
			float depth = ( f == 0 || f == 3 ) ? d * 0.5f : w * 0.5f;
			Vector3 along = ( f == 0 || f == 3 ) ? Vector3.right : Vector3.forward;
			Vector3 faceCenter = new Vector3( cx, 0, cz ) + n * ( depth + 0.03f );

			for( float y=y0 + 2.0f; y + 1.2f < y1 - 0.6f; y+=3.2f )
			{
				int runs = 1 + rng.Next( 3 );
				float runWidth = ( 2.0f * half - 1.0f ) / runs;
				for( int r=0; r<runs; r++ )
				{
					if( rng.NextDouble() > 0.55 ) continue;
					double pick = rng.NextDouble();
					int group = pick < 0.5 ? GlowWarm : ( pick < 0.8 ? GlowCyan : GlowPink );
					float a = -half + 0.5f + r * runWidth + 0.3f, b = a + runWidth - 0.6f;
					if( b - a < 0.4f ) continue;
					Vector3 center = faceCenter + along * ( ( a + b ) * 0.5f ) + Vector3.up * ( y + 0.55f );
					glow[group].Quad( center, along * ( ( b - a ) * 0.5f ), Vector3.up * 0.55f, n );
				}
			}
		}
	}

	#endregion

	#region Assets

	static Texture2D CreateTexture(string name, System.Func<float,float,Color> pattern)
	{
		const int Size = 256;
		Texture2D texture = new Texture2D( Size, Size, TextureFormat.RGB24, false );
		Color[] pixels = new Color[Size * Size];
		for( int y=0; y<Size; y++ )
		{
			for( int x=0; x<Size; x++ )
			{
				pixels[y * Size + x] = pattern( (float)x / Size, (float)y / Size );
			}
		}
		texture.SetPixels( pixels );
		string path = OutputFolder + "/Textures/" + name + ".png";
		File.WriteAllBytes( path, texture.EncodeToPNG() );
		Object.DestroyImmediate( texture );

		AssetDatabase.ImportAsset( path, ImportAssetOptions.ForceSynchronousImport );
		TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath( path );
		importer.wrapMode = TextureWrapMode.Repeat;
		importer.sRGBTexture = true;
		importer.mipmapEnabled = true;
		importer.anisoLevel = 8;
		importer.SaveAndReimport();
		return AssetDatabase.LoadAssetAtPath<Texture2D>( path );
	}

	// tileable value noise on the unit square
	static float Noise(float u, float v, int frequency)
	{
		float x = u * frequency, y = v * frequency;
		int x0 = Mathf.FloorToInt( x ), y0 = Mathf.FloorToInt( y );
		float fx = x - x0, fy = y - y0;
		fx = fx * fx * ( 3 - 2 * fx );
		fy = fy * fy * ( 3 - 2 * fy );
		float a = Hash( x0, y0, frequency ), b = Hash( x0 + 1, y0, frequency );
		float c = Hash( x0, y0 + 1, frequency ), e = Hash( x0 + 1, y0 + 1, frequency );
		return Mathf.Lerp( Mathf.Lerp( a, b, fx ), Mathf.Lerp( c, e, fx ), fy );
	}

	static float Hash(int x, int y, int period)
	{
		x = ( ( x % period ) + period ) % period;
		y = ( ( y % period ) + period ) % period;
		uint h = (uint)( x * 374761393 + y * 668265263 );
		h = ( h ^ ( h >> 13 ) ) * 1274126177u;
		return ( h ^ ( h >> 16 ) ) / (float)uint.MaxValue;
	}

	static float Fbm(float u, float v)
	{
		return Noise( u, v, 8 ) * 0.5f + Noise( u, v, 16 ) * 0.3f + Noise( u, v, 32 ) * 0.2f;
	}

	static float Line(float t, int count, float width)
	{
		float f = t * count;
		float distance = Mathf.Abs( f - Mathf.Round( f ) ) / count;
		return distance < width ? 1.0f : 0.0f;
	}

	static Color Grey(float v, float tintB = 0.0f)
	{
		return new Color( v, v, v + tintB );
	}

	static Color FloorPattern(float u, float v)
	{
		float grid = Mathf.Max( Line( u, 4, 0.004f ), Line( v, 4, 0.004f ) );
		return Grey( 0.14f + 0.05f * Fbm( u, v ) + 0.10f * grid, 0.02f );
	}

	static Color ConcretePattern(float u, float v)
	{
		return Grey( 0.26f + 0.12f * Fbm( u, v ) + 0.05f * Noise( u, v, 64 ) );
	}

	static Color MetalPattern(float u, float v)
	{
		return Grey( 0.24f + 0.04f * Noise( u * 0.05f, v, 128 ) + 0.03f * Fbm( u, v ), 0.015f );
	}

	static Color PanelPattern(float u, float v)
	{
		float seam = Mathf.Max( Line( u, 2, 0.004f ), Line( v, 2, 0.004f ) );
		return Grey( 0.42f + 0.04f * Fbm( u, v ) - 0.2f * seam );
	}

	static Color TrainPattern(float u, float v)
	{
		float seam = Line( u, 4, 0.002f );
		return Grey( 0.72f + 0.03f * Fbm( u, v ) - 0.3f * seam, 0.04f );
	}

	static Color TowerPattern(float u, float v)
	{
		float rib = Line( u, 8, 0.008f );
		return Grey( 0.10f + 0.04f * Fbm( u, v ) + 0.05f * rib, 0.02f );
	}

	static Color GroundPattern(float u, float v)
	{
		return Grey( 0.07f + 0.05f * Fbm( u, v ) );
	}

	static Material SaveMaterial(Material material, string name)
	{
		material.name = name;
		AssetDatabase.CreateAsset( material, OutputFolder + "/Materials/" + name + ".mat" );
		return material;
	}

	static Material CreatePALMaterial(SurfaceStyle style, Texture2D texture)
	{
		Material material = new Material( Shader.Find( "PAL/Opaque" ) );
		material.SetTexture( "_MainTex", texture );
		if( style.PALPhong > 0.0f )
		{
			material.SetFloat( "_Specular", 1.0f );
			material.SetFloat( "_PhongExponent", style.PALPhong );
			material.SetFloat( "_SpecularScale", PALSpecularF0 );
			material.EnableKeyword( "_PAL_SPECULAR" );
		}
		return SaveMaterial( material, "PAL_" + style.Name );
	}

	static Material CreateURPMaterial(SurfaceStyle style, Texture2D texture)
	{
		Material material = new Material( Shader.Find( "Universal Render Pipeline/Lit" ) );
		material.SetTexture( "_BaseMap", texture );
		material.SetColor( "_BaseColor", Color.white );
		material.SetFloat( "_Metallic", 0.0f );
		material.SetFloat( "_Smoothness", style.URPSmoothness );
		material.SetFloat( "_SpecularHighlights", style.PALPhong > 0.0f ? 1.0f : 0.0f );
		if( style.PALPhong <= 0.0f ) material.EnableKeyword( "_SPECULARHIGHLIGHTS_OFF" );
		// PAL has no environment reflections, keep the comparison about direct light
		material.SetFloat( "_EnvironmentReflections", 0.0f );
		material.EnableKeyword( "_ENVIRONMENTREFLECTIONS_OFF" );
		return SaveMaterial( material, "URP_" + style.Name );
	}

	static Material CreateEmissiveMaterial(string name, Color hdrColor)
	{
		Material material = new Material( Shader.Find( "Universal Render Pipeline/Unlit" ) );
		material.SetColor( "_BaseColor", hdrColor );
		material.SetFloat( "_Cull", (float)CullMode.Off );
		return SaveMaterial( material, name );
	}

	static int EnsureForwardPlusRenderer(System.Text.StringBuilder log)
	{
		UniversalRenderPipelineAsset pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>( PipelineAssetPath );
		if( pipeline == null )
		{
			PALURPSetup.Run();
			pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>( PipelineAssetPath );
		}

		UniversalRendererData renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>( ForwardPlusRendererPath );
		if( renderer == null )
		{
			renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
			renderer.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>( DefaultPostProcessDataPath );
			renderer.renderingMode = RenderingMode.ForwardPlus;
			AssetDatabase.CreateAsset( renderer, ForwardPlusRendererPath );
			log.Append( "created " + ForwardPlusRendererPath + "; " );
		}

		SerializedObject serializedPipeline = new SerializedObject( pipeline );
		SerializedProperty rendererList = serializedPipeline.FindProperty( "m_RendererDataList" );
		int index = -1;
		for( int i=0; i<rendererList.arraySize; i++ )
		{
			if( rendererList.GetArrayElementAtIndex( i ).objectReferenceValue == renderer ) index = i;
		}
		if( index < 0 )
		{
			rendererList.arraySize++;
			index = rendererList.arraySize - 1;
			rendererList.GetArrayElementAtIndex( index ).objectReferenceValue = renderer;
			log.Append( "Forward+ renderer added to " + PipelineAssetPath + " at index " + index + "; " );
		}

		// spots need per-pixel additional lights, bloom needs HDR
		SerializedProperty additionalLights = serializedPipeline.FindProperty( "m_AdditionalLightsRenderingMode" );
		if( additionalLights != null && additionalLights.intValue != (int)LightRenderingMode.PerPixel )
		{
			additionalLights.intValue = (int)LightRenderingMode.PerPixel;
			log.Append( "additional lights set to per pixel; " );
		}
		SerializedProperty hdr = serializedPipeline.FindProperty( "m_SupportsHDR" );
		if( hdr != null && !hdr.boolValue )
		{
			hdr.boolValue = true;
			log.Append( "HDR enabled; " );
		}
		serializedPipeline.ApplyModifiedPropertiesWithoutUndo();
		EditorUtility.SetDirty( pipeline );
		return index;
	}

	static VolumeProfile CreateVolumeProfile()
	{
		VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
		AssetDatabase.CreateAsset( profile, VolumeProfilePath );

		Bloom bloom = profile.Add<Bloom>( true );
		bloom.threshold.Override( 1.0f );
		bloom.intensity.Override( 1.1f );
		bloom.scatter.Override( 0.72f );
		Tonemapping tonemapping = profile.Add<Tonemapping>( true );
		tonemapping.mode.Override( TonemappingMode.ACES );
		Vignette vignette = profile.Add<Vignette>( true );
		vignette.intensity.Override( 0.28f );

		foreach( VolumeComponent component in profile.components )
		{
			component.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
			AssetDatabase.AddObjectToAsset( component, profile );
		}
		EditorUtility.SetDirty( profile );
		return profile;
	}

	#endregion

	#region Scene

	[MenuItem("PAL/Build Cyber Station Scene")]
	public static void Build()
	{
		if( !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo() ) return;

		var log = new System.Text.StringBuilder( "[CyberStationBuilder] " );
		UnityEngine.SceneManagement.Scene scene = EditorSceneManager.NewScene( NewSceneSetup.EmptyScene, NewSceneMode.Single );

		if( AssetDatabase.IsValidFolder( OutputFolder ) ) AssetDatabase.DeleteAsset( OutputFolder );
		AssetDatabase.CreateFolder( "Assets/PAL", "CyberStation" );
		AssetDatabase.CreateFolder( OutputFolder, "Textures" );
		AssetDatabase.CreateFolder( OutputFolder, "Materials" );

		// geometry, shared by both copies
		SurfaceStyle[] styles = Styles();
		MeshBuilder[] geometry = new MeshBuilder[styles.Length];
		for( int i=0; i<styles.Length; i++ ) geometry[i] = new MeshBuilder( styles[i].Tile );
		MeshBuilder[] glow = new MeshBuilder[GlowNames.Length];
		for( int i=0; i<glow.Length; i++ ) glow[i] = new MeshBuilder( 1.0f );
		List<AreaLightDef> lights = new List<AreaLightDef>();

		BuildStation( geometry, glow, lights );
		BuildCity( geometry, glow, lights, new System.Random( 20261201 ) );

		// meshes, saved as sub-assets of one file
		Mesh[] geometryMeshes = new Mesh[styles.Length];
		Mesh[] glowMeshes = new Mesh[glow.Length];
		Mesh[] lightMeshes = new Mesh[lights.Count];
		Vector3[] lightCentroids = new Vector3[lights.Count];
		List<Mesh> allMeshes = new List<Mesh>();
		for( int i=0; i<styles.Length; i++ ) allMeshes.Add( geometryMeshes[i] = geometry[i].ToMesh( "Geometry_" + styles[i].Name ) );
		for( int i=0; i<glow.Length; i++ ) allMeshes.Add( glowMeshes[i] = glow[i].ToMesh( "Glow_" + GlowNames[i] ) );
		for( int i=0; i<lights.Count; i++ )
		{
			lightCentroids[i] = PolygonCentroid( lights[i].Vertices );
			allMeshes.Add( lightMeshes[i] = CreateLightMesh( lights[i], lightCentroids[i] ) );
		}
		AssetDatabase.CreateAsset( allMeshes[0], MeshAssetPath );
		for( int i=1; i<allMeshes.Count; i++ ) AssetDatabase.AddObjectToAsset( allMeshes[i], MeshAssetPath );

		// materials
		Material[] palMaterials = new Material[styles.Length];
		Material[] urpMaterials = new Material[styles.Length];
		for( int i=0; i<styles.Length; i++ )
		{
			Texture2D texture = CreateTexture( styles[i].Name, styles[i].Pattern );
			palMaterials[i] = CreatePALMaterial( styles[i], texture );
			urpMaterials[i] = CreateURPMaterial( styles[i], texture );
		}
		Material[] glowMaterials = new Material[glow.Length];
		for( int i=0; i<glow.Length; i++ ) glowMaterials[i] = CreateEmissiveMaterial( "Glow_" + GlowNames[i], GlowColors[i] );
		Dictionary<Color, Material> emitterMaterials = new Dictionary<Color, Material>();
		Material[] lightMaterials = new Material[lights.Count];
		for( int i=0; i<lights.Count; i++ )
		{
			Color key = lights[i].Color;
			if( !emitterMaterials.TryGetValue( key, out lightMaterials[i] ) )
			{
				// brightness of the visible emitter follows the light intensity so the bright ones bloom
				lightMaterials[i] = CreateEmissiveMaterial( "Emitter_" + ColorUtility.ToHtmlStringRGB( key ), key * 4.0f );
				emitterMaterials.Add( key, lightMaterials[i] );
			}
		}

		int forwardPlusIndex = EnsureForwardPlusRenderer( log );
		VolumeProfile profile = CreateVolumeProfile();

		// environment shared by both copies
		RenderSettings.skybox = null;
		RenderSettings.ambientMode = AmbientMode.Flat;
		RenderSettings.ambientLight = AmbientColor;
		SphericalHarmonicsL2 ambientProbe = new SphericalHarmonicsL2();
		ambientProbe.AddAmbientLight( AmbientColor );
		RenderSettings.ambientProbe = ambientProbe;
		RenderSettings.reflectionIntensity = 0.0f;
		RenderSettings.fog = true;
		RenderSettings.fogMode = FogMode.ExponentialSquared;
		RenderSettings.fogDensity = FogDensity;
		RenderSettings.fogColor = FogColor;

		// the two copies
		GameObject palSet = CreateSet( "CyberStation_PAL", Vector3.zero, styles, geometryMeshes, palMaterials, glowMeshes, glowMaterials );
		GameObject spotSet = CreateSet( "CyberStation_Spots", SpotSetOffset, styles, geometryMeshes, urpMaterials, glowMeshes, glowMaterials );

		Transform palLights = new GameObject( "AreaLights" ).transform;
		palLights.SetParent( palSet.transform, false );
		Transform spotLights = new GameObject( "SpotLights" ).transform;
		spotLights.SetParent( spotSet.transform, false );

		int numVertices = 0, numSpots = 0;
		for( int i=0; i<lights.Count; i++ )
		{
			AreaLightDef def = lights[i];
			numVertices += def.Vertices.Length;
			CreatePALLight( palLights, def, lightMeshes[i], lightMaterials[i], lightCentroids[i] );
			numSpots += CreateSpotLights( spotLights, def, lightMeshes[i], lightMaterials[i], lightCentroids[i] );
		}

		palSet.AddComponent<CyberStationLightRig>().CaptureBaseValues();
		spotSet.AddComponent<CyberStationLightRig>().CaptureBaseValues();

		// post processing
		GameObject volumeObject = new GameObject( "Global Volume" );
		Volume volume = volumeObject.AddComponent<Volume>();
		volume.isGlobal = true;
		volume.sharedProfile = profile;

		// cameras + viewer
		GameObject viewerObject = new GameObject( "Viewer" );
		CyberStationViewer viewer = viewerObject.AddComponent<CyberStationViewer>();
		viewer.PALCamera = CreateCamera( "Camera_PAL", viewerObject.transform, 0, true );
		viewer.SpotCamera = CreateCamera( "Camera_Spots", viewerObject.transform, forwardPlusIndex, false );
		viewer.PALSet = palSet.transform;
		viewer.SpotSet = spotSet.transform;
		viewer.TourPositions = new Vector3[]
		{
			new Vector3(   9.5f,  3.2f, -57.0f ),
			new Vector3( -11.0f,  2.6f, -28.0f ),
			new Vector3(   2.8f,  1.4f,  -5.0f ),
			new Vector3(   0.0f,  8.7f,  40.0f ),
			new Vector3(  12.0f,  9.0f,  92.0f ),
			new Vector3(  70.0f, 45.0f, -110.0f ),
		};
		viewer.TourTargets = new Vector3[]
		{
			new Vector3(  -2.0f,  4.5f,  40.0f ),
			new Vector3(  -3.0f,  3.0f,  10.0f ),
			new Vector3(   4.0f,  9.0f,  25.0f ),
			new Vector3(   0.0f,  6.0f, -40.0f ),
			new Vector3(   0.0f,  6.0f,   0.0f ),
			new Vector3(   0.0f,  8.0f,  20.0f ),
		};
		Vector3 startPosition = viewer.TourPositions[0];
		viewer.PALCamera.transform.SetPositionAndRotation( startPosition, Quaternion.LookRotation( viewer.TourTargets[0] - startPosition ) );
		viewer.SpotCamera.transform.SetPositionAndRotation( startPosition + SpotSetOffset, viewer.PALCamera.transform.rotation );
		viewer.ApplyMode();

		EditorSceneManager.MarkSceneDirty( scene );
		EditorSceneManager.SaveScene( scene, ScenePath );
		AssetDatabase.SaveAssets();

		log.Append( ScenePath + " built: " + lights.Count + " PAL area lights (" + numVertices + " vertices, limit "
			+ PALBatchBuilder.MaxNumPolygons + " polygons / " + PALBatchBuilder.MaxNumVertices + " vertices), "
			+ numSpots + " spot lights (" + ( (float)numSpots / lights.Count ).ToString( "F1" ) + "x)." );
		if( numSpots > 256 ) log.Append( " Warning: more than 256 spots, Forward+ may drop some of them." );
		Debug.Log( log.ToString() );
	}

	static Mesh CreateLightMesh(AreaLightDef def, Vector3 centroid)
	{
		// vertex i of the mesh is vertex i of the polygon, so MeshAreaLight.Vertices = 0..n-1 (VertexOrder.CW)
		Vector3 normal = PolygonNormal( def.Vertices );
		int n = def.Vertices.Length;
		Vector3[] vertices = new Vector3[n];
		Vector3[] normals = new Vector3[n];
		Vector2[] uvs = new Vector2[n];
		for( int i=0; i<n; i++ )
		{
			vertices[i] = def.Vertices[i] - centroid;
			normals[i] = normal;
		}
		int[] triangles = new int[( n - 2 ) * 3];
		for( int i=1; i<n-1; i++ )
		{
			triangles[( i - 1 ) * 3 + 0] = 0;
			triangles[( i - 1 ) * 3 + 1] = i;
			triangles[( i - 1 ) * 3 + 2] = i + 1;
		}
		Mesh mesh = new Mesh();
		mesh.name = "AreaLight_" + def.Name;
		mesh.vertices = vertices;
		mesh.normals = normals;
		mesh.uv = uvs;
		mesh.triangles = triangles;
		mesh.RecalculateBounds();
		return mesh;
	}

	static GameObject CreateSet(string name, Vector3 offset, SurfaceStyle[] styles, Mesh[] geometryMeshes, Material[] materials, Mesh[] glowMeshes, Material[] glowMaterials)
	{
		GameObject root = new GameObject( name );
		root.transform.position = offset;
		Transform geometryRoot = new GameObject( "Geometry" ).transform;
		geometryRoot.SetParent( root.transform, false );
		for( int i=0; i<geometryMeshes.Length; i++ )
		{
			CreateRenderer( styles[i].Name, geometryRoot, geometryMeshes[i], materials[i] );
		}
		for( int i=0; i<glowMeshes.Length; i++ )
		{
			if( glowMeshes[i].vertexCount > 0 ) CreateRenderer( "Glow_" + GlowNames[i], geometryRoot, glowMeshes[i], glowMaterials[i] );
		}
		return root;
	}

	static GameObject CreateRenderer(string name, Transform parent, Mesh mesh, Material material)
	{
		GameObject go = new GameObject( name );
		go.transform.SetParent( parent, false );
		go.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer renderer = go.AddComponent<MeshRenderer>();
		renderer.sharedMaterial = material;
		renderer.shadowCastingMode = ShadowCastingMode.Off;
		renderer.receiveShadows = false;
		renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
		return go;
	}

	static void CreatePALLight(Transform parent, AreaLightDef def, Mesh mesh, Material material, Vector3 centroid)
	{
		GameObject go = new GameObject( def.Name );
		go.SetActive( false ); // MeshAreaLight.Awake reads the mesh, so configure everything first
		go.transform.SetParent( parent, false );
		go.transform.localPosition = centroid;
		go.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer renderer = go.AddComponent<MeshRenderer>();
		renderer.sharedMaterial = material;
		renderer.shadowCastingMode = ShadowCastingMode.Off;

		MeshAreaLight areaLight = go.AddComponent<MeshAreaLight>();
		areaLight.VertexOrder = VertexOrder.CW;
		areaLight.Vertices = new int[def.Vertices.Length];
		for( int i=0; i<def.Vertices.Length; i++ ) areaLight.Vertices[i] = i;
		areaLight.Color = def.Color;
		areaLight.Intensity = def.Intensity;
		areaLight.Bias = 0.0f;
		areaLight.ProjectionMode = ProjectionMode.Centered;
		go.SetActive( true );
	}

	static int CreateSpotLights(Transform parent, AreaLightDef def, Mesh mesh, Material material, Vector3 centroid)
	{
		GameObject emitter = new GameObject( def.Name );
		emitter.transform.SetParent( parent, false );
		emitter.transform.localPosition = centroid;
		emitter.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer renderer = emitter.AddComponent<MeshRenderer>();
		renderer.sharedMaterial = material;
		renderer.shadowCastingMode = ShadowCastingMode.Off;

		Vector3 normal = PolygonNormal( def.Vertices );
		List<Vector3> points = SamplePolygon( def.Vertices, def.Spots );
		float intensity = def.Intensity * PolygonArea( def.Vertices ) * SpotCalibration / points.Count;
		float range = Mathf.Clamp( Mathf.Sqrt( intensity / SpotRangeThreshold ), 6.0f, 150.0f );
		Vector3 up = Mathf.Abs( normal.y ) > 0.9f ? Vector3.forward : Vector3.up;

		for( int i=0; i<points.Count; i++ )
		{
			GameObject spot = new GameObject( "Spot" + i );
			spot.transform.SetParent( emitter.transform, false );
			spot.transform.localPosition = points[i] - centroid + normal * 0.05f;
			spot.transform.localRotation = Quaternion.LookRotation( normal, up );
			Light light = spot.AddComponent<Light>();
			light.type = LightType.Spot;
			light.spotAngle = SpotOuterAngle;
			light.innerSpotAngle = SpotInnerAngle;
			light.color = def.Color;
			light.intensity = intensity;
			light.range = range;
			light.shadows = LightShadows.None;
			light.renderMode = LightRenderMode.ForcePixel;
		}
		return points.Count;
	}

	static Camera CreateCamera(string name, Transform parent, int rendererIndex, bool main)
	{
		GameObject go = new GameObject( name );
		go.transform.SetParent( parent, false );
		Camera camera = go.AddComponent<Camera>();
		camera.clearFlags = CameraClearFlags.SolidColor;
		camera.backgroundColor = SkyColor;
		camera.fieldOfView = 60.0f;
		camera.nearClipPlane = 0.1f;
		camera.farClipPlane = 900.0f;
		camera.allowHDR = true;
		if( main )
		{
			go.tag = "MainCamera";
			go.AddComponent<AudioListener>();
		}
		UniversalAdditionalCameraData cameraData = camera.GetUniversalAdditionalCameraData();
		cameraData.SetRenderer( rendererIndex );
		cameraData.renderPostProcessing = true;
		cameraData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
		return camera;
	}

	#endregion
}
