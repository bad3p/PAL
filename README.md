# PAL PROJECT

<video src="PAL.mp4" controls muted loop width="100%">
  <a href="PAL.mp4">Watch the demo video (PAL.mp4)</a>
</video>

[Demo video (PAL.mp4)](PAL.mp4)

# URP SUPPORT


The `urp` branch ports the project from the built-in render pipeline to the Universal Render Pipeline (URP 17.3, Unity 6000.3).

## Setup

- `PAL > Setup URP` (runs once automatically when the project has no render pipeline asset) creates `Assets/PAL/Settings/PAL_URP.asset` with a Forward renderer (index 0) and a Deferred renderer (index 1), assigns it as the default render pipeline, upgrades built-in materials to URP shaders and switches cameras that used the built-in Deferred path to the Deferred renderer.
- Both renderers carry the `PALDeferredFeature` renderer feature. On the Deferred path it replaces the old built-in deferred shader overrides: after URP's deferred lights it draws two additive full-screen passes that read the GBuffers and add area light diffuse and specular. On the Forward path `PAL/Opaque` materials light themselves in their forward pass.

## Shaders

- `PAL.cginc` / `PALGL.cginc` became `PAL.hlsl` / `PALGL.hlsl` on top of the URP shader library; pass code is shared through `PALOpaquePasses.hlsl`, `PALDeferredPass.hlsl` and `PALIlluminationBufferPass.hlsl`.
- `PAL/Opaque` has `ForwardLit`, `DepthOnly` and `DepthNormalsOnly` passes, with one subshader for the large uniform array layout (`PAL.hlsl`) and one for OpenGL (`PALGL.hlsl`).
- URP has no `Camera.RenderWithShader`, so the offscreen buffers of the irradiance transfer are drawn explicitly with replacement materials through a command buffer (`IrradianceTransferRendering.cs`).

## Lighting model changes

- **Cheap and fair projection basis.** The diffuse integrator projects a polygon onto a plane around a projection axis. The cheap basis points the axis at a point on the polygon; the fair basis solves for the axis that the projected polygon's centroid lies on exactly (damped Newton iteration). The integrator blends from the fair basis to the cheap one by the distance to the illuminated position: fair closer than 1 circumradius of the polygon, cheap beyond 2 circumradii, where the solve is skipped entirely (`PAL_PROJECTION_BLEND_START` / `PAL_PROJECTION_BLEND_END`). Both the DirectX and the OpenGL paths support it.
- **Approximate energy conservation.** The projected area of a polygon is bounded as a spherical cap of the same area, so the diffuse contribution of a large or very close light never exceeds what a hemisphere of unit radiance can deliver. The buffered specular lobe is normalized so that lower Phong exponents spread the same energy wider instead of adding a halo on top of a full-strength core.
- **Specular occlusion.** Area light specular can be masked by screen-space raymarching: the reflection ray from the shaded point to the light's plane is marched against the camera depth texture, and the polygon's specular is masked where the ray passes behind opaque geometry. It is switched on in `PALDeferredFeature` (`SpecularOcclusion`, off by default) with the number of steps (up to 32), the assumed thickness behind a depth fragment and the margin in front of the light's plane. On the Forward path it adds a depth prepass.

## Cyber Station scene

`PAL > Build Cyber Station Scene` generates `Assets/PAL/CyberStation.unity`: an abstract train station in front of a procedural skyline, built twice from the same geometry. One copy uses `PAL/Opaque` materials lit by a few dozen polygonal area lights; the other uses URP/Lit materials lit by URP spot lights that approximate every polygon (Forward+ renderer). Neither casts shadows and both share the same ambient, fog, textures and emitters, so the light model is the only difference.

Controls in play mode (`CyberStationViewer`):

<table>
    <tr>
	<td>Tab / 1 / 2 / 3</td>
        <td>side by side / PAL only / spots only</td>
    </tr>
    <tr>
	<td>Space</td>
        <td>toggle the camera tour</td>
    </tr>
    <tr>
	<td>RMB + mouse, WASD + QE, Shift</td>
        <td>look, move, move faster</td>
    </tr>
    <tr>
	<td>[ ]</td>
        <td>scale the intensity of both light sets</td>
    </tr>
</table>

# LIMITS

Supported APIs:

<table>
    <tr>
	<td></td>
        <td>DirectX 11, DirectX 12, Vulkan, Metal</td>
        <td>OpenGL Core, OpenGL ES3</td>
    </tr>
    <tr>
	<td>Rendering path</td>
        <td>Forward, Deferred</td>
        <td>Forward, Deferred</td>
    </tr>
    <tr>
	<td>Number of light sources</td>
        <td>127</td>
        <td>66</td>
    </tr>
    <tr>
	<td>Number of vertices</td>
        <td>1023</td>
        <td>198</td>
    </tr>
</table>

The vertex buffer is shared among all the light sources, so the number of light sources also depends on number of vertices per light source.

<table>
    <tr>
	<td>Number of vertices per light source</td>
        <td>DirectX 11, DirectX 12, Vulkan, Metal</td>
        <td>OpenGL Core, OpenGL ES3</td>
    </tr>
    <tr>
	<td>3</td>
        <td>127</td>
        <td>66</td>
    </tr>
    <tr>
	<td>4</td>
        <td>127</td>
        <td>49</td>
    </tr>
    <tr>
	<td>5</td>
        <td>127</td>
        <td>39</td>
    </tr>
    <tr>
	<td>6</td>
        <td>127</td>
        <td>33</td>
    </tr>
    <tr>
	<td>7</td>
        <td>127</td>
        <td>28</td>
    </tr>
    <tr>
	<td>8</td>
        <td>127</td>
        <td>24</td>
    </tr>
    <tr>
	<td>9</td>
        <td>113</td>
        <td>22</td>
    </tr>
    <tr>
	<td>10</td>
        <td>102</td>
        <td>19</td>
    </tr>
    <tr>
	<td>20</td>
        <td>51</td>
        <td>9</td>
    </tr>
    <tr>
	<td>30</td>
        <td>34</td>
        <td>6</td>
    </tr>
    <tr>
	<td>40</td>
        <td>25</td>
        <td>4</td>
    </tr>
    <tr>
	<td>50</td>
        <td>20</td>
        <td>3</td>
    </tr>
    <tr>
	<td>60</td>
        <td>17</td>
        <td>3</td>
    </tr>
    <tr>
	<td>70</td>
        <td>14</td>
        <td>2</td>
    </tr>
</table>

# POLYGONAL AREA LIGHTS

![Example](https://media.licdn.com/mpr/mpr/AAEAAQAAAAAAAAfcAAAAJDQ5MGQyNzE4LTk3NDYtNDRiOS1hZTMxLTNiNWY2ZmJlN2NkYw.png)

In CG, the realism of illumination from area lights is due to their naturalness - because most of the natural light sources we observe in everyday life are in fact area lights. Yet in real-time computer graphics, area lights are represented mostly in some sort of pre-calculated form because of their computational expensiveness. 
The method presented in this work allows us to easily introduce illumination from arbitrary planar polygonal area lights in real-time shading.

![Example](https://media.licdn.com/mpr/mpr/AAEAAQAAAAAAAAlxAAAAJDkzNDJiODY4LTkzYTQtNDNhNC04NTQyLWJkNjcwNTE4MzM5Ng.png)
![Example](https://media.licdn.com/mpr/mpr/AAEAAQAAAAAAAAlOAAAAJGZlN2NhMTRhLWQwZTUtNGIzZC1iMmU2LTY0ODNlNDFkYTBiOQ.png)
![Example](https://media.licdn.com/mpr/mpr/AAEAAQAAAAAAAAiqAAAAJDM5ZTQyMjVkLWM5MTEtNDI3Mi05MjcxLWIyYjQ4MzM4Mzc4OQ.png)
![Example](Docs/Images/Specular.png)
