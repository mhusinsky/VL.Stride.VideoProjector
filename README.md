# VL.Stride.VideoProjector

Simulates video projectors in VL.Stride: a light that projects an image into a perspective frustum, the way a real projector does. Useful for planning and previewing projection setups (projection mapping, installations, stage design) in a 3D scene.

- **Off-center projection (lens shift)**: the frustum is given as a projection matrix, so lens shift and fixed offsets work.
- **No light outside the image**: Unlike Stride's ProjectionLight, everything outside the frustum and outside the projected texture stays unlit. Edge pixels are never repeated, and the image has a hard edge (optionally soft).
- **Shadows** in the same off-center frustum.
- **Projection calculator**: `ProjectorModel` takes the values from a projector's datasheet and computes image size, throw distance, zoom range, lens shift placement, pixel size and viewing distances. Can also drive `VideoProjectorLight (Projector Model)` directly.

Main nodes:

- **VideoProjectorLight**: a projector entity for the scene, structured like VL.Stride's `ProjectorLight` (`SetupLight`, `SetShadow`, `SetupProjectiveTexture`). Its frustum comes from Throw Ratio, Aspect Ratio, Offset and Shift. Variants: **VideoProjectorLight (ProjectorModel)**, which takes a `ProjectorModel` with Zoom and Shift, and **VideoProjectorLight (Custom Projection)**, which takes a projection matrix.
- **LightVideoProjector**: the light type for a `LightComponent`, the counterpart of `LightSpot`. Its frustum is the `Projection` input, a right-handed perspective matrix (depth 0..1), e.g. from `Perspective (OffCenter …)`. The matrix also sets near and far plane, so the light ends where a frustum drawn with the same matrix ends. An unconnected or invalid matrix switches the light off.
- **ProjectorModel**: a record with the datasheet values. All values are normalized (100 % = 1.0); Offset is measured from the image center like on VideoProjectorLight: `0, 0.5` puts the bottom edge of the image at lens height. Datasheet offset in percent converts as percent / 100 − 0.5, e.g. 110 % → 0.6.

Stride and VL.Stride stay unmodified: the library brings its own light renderer, shadow map renderer and shader, and hooks them into the graphics compositor at runtime.


For use with vvvv, the visual live-programming environment for .NET: http://vvvv.org
Tested with vvvv gamma 7.4 and 8.0 (VL.Stride with Stride 4.2 and 4.3).


## Getting started

* Reference the pack using [Packman](https://thegraybook.vvvv.org/reference/hde/packman.html)
* Usage examples and more information are included in the pack and can be found via the Help Browser

## Contributing

- Report issues here or on [the vvvv forum](https://forum.vvvv.org/t/video-projector-simulation/19655/)
- When making a pull-request, please make sure to read the general [guidelines on contributing to vvvv libraries](https://thegraybook.vvvv.org/reference/extending/contributing.html)

### Building and publishing

- The DLL is not in the repository. After cloning, build it once (close vvvv first, it locks the DLL): `dotnet build -c Release src/VL.Stride.VideoProjector.csproj`. It goes to `lib/net8.0/`, where `VL.Stride.VideoProjector.vl` expects it.
- A push to `master` builds the DLL and publishes the package to nuget.org ([.github/workflows/main.yml](.github/workflows/main.yml), see [Publishing](https://thegraybook.vvvv.org/reference/extending/publishing.html)). Package contents and version are in [deployment/VL.Stride.VideoProjector.nuspec](deployment/VL.Stride.VideoProjector.nuspec); bump the version for every release.


### Some details

- Stride picks a light's renderer by the exact light type, so `LightVideoProjector` has its own `ProjectorLightGroupRenderer` and `ProjectorShadowMapRenderer` (counterparts of `LightSpotGroupRenderer` and `LightSpotShadowMapRenderer`).
- The component `ProjectorLightRenderers` gets one render processor per render system. Every frame it makes sure both renderers are registered in `ForwardLightingRenderFeature.LightRenderers` and `ShadowMapRenderer.Renderers`.
- The shader `ProjectorLightGroup` overrides `ComputeTextureProjection` of `DirectLightGroup` with a full world-to-clip matrix per light and masks everything outside the frustum and the texture. Shadows use Stride's `ShadowMapReceiverSpot` unchanged.
- The assembly registers itself in Stride's `AssemblyRegistry`. Stride's assembly processor is switched off (`StrideAssemblyProcessor=false`): its generated serializers would register a second time when vvvv reloads the DLL and fail with "Two different classes have the same DataContract Alias".
- The node `LightVideoProjector` uses VL fragments (`[Fragment]`), so `SetupLight`, `SetShadow` and `SetupProjectiveTexture` can be called from different operations of a patch.

