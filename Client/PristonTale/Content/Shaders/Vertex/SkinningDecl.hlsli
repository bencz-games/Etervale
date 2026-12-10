// Declarations of the skinning (Vertex/Skinning.hlsli). Every pose of the frame lives in the palette atlas
// (PristonPaletteAtlas): each affine bone as three transposed rows of its matrix, PALETTE_ATLAS_WIDTH rows to a line.
// PaletteBases.x is the row where the draw's pose starts, .y where the same palette's previous-frame pose starts (the
// motion vectors). SKINNING_CONSTANTS goes in the vertex cbuffer and SKINNING_RESOURCES among the resources, both before
// Skinning.hlsli is included.
#ifndef VERTEX_SKINNING_DECL_HLSLI
#define VERTEX_SKINNING_DECL_HLSLI

#define PALETTE_ATLAS_WIDTH 1024

#define SKINNING_CONSTANTS \
    float4 PaletteBases;

#define SKINNING_RESOURCES \
    Texture2D<float4> PaletteAtlas : register(t11);

#endif
