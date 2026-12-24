// The physical sky (PristonPhysicalSky, Client/PristonTale.Engine3D/Rendering/Atmosphere), after Hillaire 2020 ("A
// Scalable and Production Ready Sky and Atmosphere Rendering Technique"): lookup tables of the transmittance to space,
// of the light every scattering order beyond the first adds and of the sky's radiance around the viewer, then the
// volumetric clouds over the upper hemisphere and their shadow on the ground, and the sky itself: the sky view, the
// sun's and the moon's discs, the stars and the Milky Way, the aurora, high cirrus, the clouds and a rainbow. Lengths
// in km with the planet's centre at the origin and y up. Sky writes display-referred sRGB codes into the targets the
// painted domes use for the fog's capture and the image-based lighting, so they take the physical sky as they take the
// domes; SkyScene writes the same sky into the HDR scene, at its level.
#include "../Core/Common.hlsli"
#include "../Core/Color.hlsli"
#include "../Core/Fullscreen.hlsli"
#include "../Core/SceneSky.hlsli"

cbuffer AtmosphereConstants : register(b0)
{
    float4x4 InverseViewProjection; // sky: clip -> world of a view without translation
    float4 ToSun;           // xyz toward the sun, w its illuminance outside the atmosphere (pre-exposed radiance units)
    float4 ToMoon;          // xyz toward the moon, w its light outside the atmosphere (same units)
    float4 MoonFace;        // xyz toward the light on the moon's face (its phase), w the moon disc's radiance
    float4 Night;           // x stars (0..1), y the sky's turn (radians), z airglow radiance, w aurora (0..1)
    float4 Effects;         // x rainbow (0..1), y seconds, z cirrus cover (0..1), w display scale
    float4 Clouds;          // x coverage, y density scale, z history weight (1 refreshes), w march
    float4 CloudOffset;     // xy km of wind and camera (wrapped), z the haze veiling the sun (0..1), w unused
    float4 Flash;           // xyz toward the lightning, w its radiance
    float4 CloudShadowArea; // x extent (km), y overcast grey without clouds (0..1), z unused, w 1 while clouds draw
    float4 CloudMapSize;    // xy texels of the clouds' hemisphere, zw this frame's texel of each 2x2 block
    float4 CloudMotion;     // xy km the cloud field moved past the viewer since the last march, z its exposure ratio (now / then), w unused
    float4 SceneSky;        // x SkyScene's scale from the shown level to the HDR scene's (flash / display scale), yzw unused
    float4 SkyViewLight;    // x the sky view's scale from the exposure it was built at to this frame's, yzw unused
};

Texture2D<float4> TransmittanceLut : register(t0);
SamplerState TransmittanceSampler : register(s0) = sampler_state
{
    Texture = (TransmittanceLut); MinFilter = Linear; MagFilter = Linear; MipFilter = Point; AddressU = Clamp; AddressV = Clamp;
};
Texture2D<float4> MultipleLut : register(t1);
SamplerState MultipleSampler : register(s1) = sampler_state
{
    Texture = (MultipleLut); MinFilter = Linear; MagFilter = Linear; MipFilter = Point; AddressU = Clamp; AddressV = Clamp;
};
Texture2D<float4> SkyViewLut : register(t2);
SamplerState SkyViewSampler : register(s2) = sampler_state
{
    Texture = (SkyViewLut); MinFilter = Linear; MagFilter = Linear; MipFilter = Point; AddressU = Wrap; AddressV = Clamp;
};
Texture3D<float4> CloudNoise : register(t3);
SamplerState CloudNoiseSampler : register(s3) = sampler_state
{
    Texture = (CloudNoise); MinFilter = Linear; MagFilter = Linear; MipFilter = Point; AddressU = Wrap; AddressV = Wrap; AddressW = Wrap;
};
Texture2D<float4> CloudMap : register(t4);
// This frame's marched texels of the clouds' hemisphere (PS_Clouds), half its width and height; read per texel.
Texture2D<float4> CloudUpdate : register(t5);
SamplerState CloudMapSampler : register(s4) = sampler_state
{
    Texture = (CloudMap); MinFilter = Linear; MagFilter = Linear; MipFilter = Point; AddressU = Wrap; AddressV = Clamp;
};
// The coverage pattern: the noise volume's R at its coverage slice (PristonCloudNoise.Coverage).
Texture2D<float4> CoverageMap : register(t6);
SamplerState CoverageSampler : register(s6) = sampler_state
{
    Texture = (CoverageMap); MinFilter = Linear; MagFilter = Linear; MipFilter = Point; AddressU = Wrap; AddressV = Wrap;
};

// Earth's atmosphere (clear day).
static const float BottomRadius = 6360.0;
static const float TopRadius = 6460.0;
static const float ObserverAltitude = 0.2;
static const float3 RayleighScattering = float3(5.802e-3, 13.558e-3, 33.1e-3);
static const float RayleighHeight = 8.0;
static const float MieScattering = 3.996e-3;
static const float MieExtinction = 4.40e-3;
static const float MieHeight = 1.2;
static const float MieG = 0.8;
static const float3 OzoneAbsorption = float3(0.650e-3, 1.881e-3, 0.085e-3);
static const float OzoneCentre = 25.0;
static const float OzoneHalfWidth = 15.0;
static const float3 GroundAlbedo = float3(0.3, 0.3, 0.3);

// The cloud layer: its base and thickness (km), the noise's tiles (km), the densest cloud's extinction (per km), and
// how far a ray marches through it before the haze takes the rest.
static const float CloudBottom = 1.5;
static const float CloudThickness = 2.5;
static const float CloudNoiseTile = 12.0;
static const float CloudCoverageTile = 60.0;
static const float CloudExtinction = 40.0;
static const float CloudFarthest = 60.0;
static const int CloudSteps = 48;
static const int CloudLeastSteps = 12;
static const float CloudStepKilometres = 0.25;
static const int CloudLightSteps = 4;
// Far clouds fade into the haze over this distance (km); the ground's shadow takes this share of their optical depth
// (the light they scatter forward softens it).
static const float CloudHazeKilometres = 35.0;
static const float CloudShadowDarkness = 0.5;
// The eroding detail fades out between these distances (km).
static const float CloudDetailNear = 12.0;
static const float CloudDetailFar = 30.0;
// The sine of the sun's elevation below which the moon lights the clouds, and above which the clouds cast shadows
// (PristonPhysicalSky.SunCastsCloudShadows).
static const float MoonLightsClouds = -0.02;
static const float SunCastsCloudShadows = 0.05;
// One texel of each 2x2 block marches each march.
static const float CloudPhases = 4.0;
// The height through the layer (0..1) at which the history follows the clouds' motion.
static const float CloudReprojectionHeight = 0.35;
// The clouds' own glow at night against the airglow's level.
static const float NightCloudGlow = 10.0;
// Cirrus at this altitude (km), a sheet the sky pass draws over the clouds' hemisphere.
static const float CirrusAltitude = 8.0;

// Angular radii (radians) of the sun's disc (a little larger than true, to read at the game's view) and the moon's.
static const float SunRadius = 0.008;
static const float MoonRadius = 0.013;
// The sun disc's radiance per unit illuminance: bright enough to clip white; and its aureole's at the disc's edge.
static const float SunDiscRadiance = 2.0e4;
static const float SunAureole = 6.0;
// The aureole's tight core and wide glow (falloff per radian), the glow in the mist, and the disc's share through it.
static const float SunGlowTight = 60.0;
static const float SunGlowWide = 14.0;
static const float SunGlowMist = 5.0;
static const float SunThroughMist = 0.04;

float3 ObserverPosition()
{
    return float3(0.0, BottomRadius + ObserverAltitude, 0.0);
}

// Distance to the far intersection with a sphere around the origin, or -1.
float SphereExit(float3 origin, float3 direction, float radius)
{
    float b = dot(origin, direction);
    float c = dot(origin, origin) - radius * radius;
    float d = b * b - c;
    return d < 0.0 ? -1.0 : -b + sqrt(d);
}

// Distance to the near intersection ahead of an origin, or -1.
float SphereEnter(float3 origin, float3 direction, float radius)
{
    float b = dot(origin, direction);
    float c = dot(origin, origin) - radius * radius;
    float d = b * b - c;
    if (d < 0.0)
    {
        return -1.0;
    }

    float t = -b - sqrt(d);
    return t >= 0.0 ? t : (-b + sqrt(d) >= 0.0 ? 0.0 : -1.0);
}

struct Medium
{
    float3 Scattering;
    float3 Extinction;
    float3 Rayleigh;
    float Mie;
};

Medium MediumAt(float altitude)
{
    float rayleigh = exp(-altitude / RayleighHeight);
    float mie = exp(-altitude / MieHeight);
    float ozone = max(0.0, 1.0 - abs(altitude - OzoneCentre) / OzoneHalfWidth);
    Medium m;
    m.Rayleigh = RayleighScattering * rayleigh;
    m.Mie = MieScattering * mie;
    m.Scattering = m.Rayleigh + m.Mie;
    m.Extinction = m.Rayleigh + MieExtinction * mie + OzoneAbsorption * ozone;
    return m;
}

// Bruneton's transmittance parameterization: the distance to the top between its extremes, and the radius.
float2 TransmittanceUv(float r, float mu)
{
    float h = sqrt(TopRadius * TopRadius - BottomRadius * BottomRadius);
    float rho = sqrt(max(r * r - BottomRadius * BottomRadius, 0.0));
    float discriminant = r * r * (mu * mu - 1.0) + TopRadius * TopRadius;
    float d = max(0.0, -r * mu + sqrt(max(discriminant, 0.0)));
    float dMin = TopRadius - r;
    float dMax = rho + h;
    return float2((d - dMin) / (dMax - dMin), rho / h);
}

// Light reaching a point from a direction outside the atmosphere: none where the planet is in the way.
float3 TransmittanceToSpace(float3 position, float3 direction)
{
    float r = length(position);
    float mu = dot(position / r, direction);
    if (SphereEnter(position, direction, BottomRadius) > 0.0)
    {
        return 0.0;
    }

    return TransmittanceLut.SampleLevel(TransmittanceSampler, TransmittanceUv(r, mu), 0).rgb;
}

float RayleighPhase(float cosine)
{
    return 3.0 / (16.0 * PI) * (1.0 + cosine * cosine);
}

// Cornette-Shanks.
float MiePhase(float cosine)
{
    float g = MieG;
    float k = 3.0 / (8.0 * PI) * (1.0 - g * g) / (2.0 + g * g);
    return k * (1.0 + cosine * cosine) / pow(max(1.0 + g * g - 2.0 * g * cosine, 1e-4), 1.5);
}

float3 MultipleScattering(float3 position, float3 toLight)
{
    float r = length(position);
    float cosine = dot(position / r, toLight);
    float2 uv = float2(cosine * 0.5 + 0.5, saturate((r - BottomRadius) / (TopRadius - BottomRadius)));
    return MultipleLut.SampleLevel(MultipleSampler, uv, 0).rgb;
}

// Transmittance table: one texel per (radius, view cosine); 40 steps to the top of the atmosphere.
float4 PS_Transmittance(FullscreenOut i) : SV_Target0
{
    float h = sqrt(TopRadius * TopRadius - BottomRadius * BottomRadius);
    float rho = h * i.Uv.y;
    float r = sqrt(rho * rho + BottomRadius * BottomRadius);
    float dMin = TopRadius - r;
    float dMax = rho + h;
    float d = dMin + i.Uv.x * (dMax - dMin);
    float mu = d == 0.0 ? 1.0 : clamp((h * h - rho * rho - d * d) / (2.0 * r * d), -1.0, 1.0);
    float3 origin = float3(0.0, r, 0.0);
    float3 direction = float3(sqrt(1.0 - mu * mu), mu, 0.0);
    float pathLength = SphereExit(origin, direction, TopRadius);
    float3 depth = 0.0;
    const int steps = 40;
    [loop]
    for (int s = 0; s < steps; s++)
    {
        float3 p = origin + direction * ((s + 0.5) / steps * pathLength);
        depth += MediumAt(length(p) - BottomRadius).Extinction * (pathLength / steps);
    }

    return float4(exp(-depth), 1.0);
}

// The light every scattering order beyond the first adds at an altitude for a sun angle (Hillaire's isotropic
// approximation): the second order over 64 directions, then the geometric series of the share each order scatters
// again; the ground reflects with its albedo.
float4 PS_Multiple(FullscreenOut i) : SV_Target0
{
    float cosSun = i.Uv.x * 2.0 - 1.0;
    float altitude = i.Uv.y * (TopRadius - BottomRadius);
    float3 origin = float3(0.0, BottomRadius + max(altitude, 0.01), 0.0);
    float3 toSun = float3(sqrt(saturate(1.0 - cosSun * cosSun)), cosSun, 0.0);
    float3 second = 0.0;
    float3 transfer = 0.0;
    const int directions = 8;
    const int steps = 20;
    [loop]
    for (int a = 0; a < directions; a++)
    {
        [loop]
        for (int b = 0; b < directions; b++)
        {
            float theta = acos(1.0 - 2.0 * (a + 0.5) / directions);
            float phi = 2.0 * PI * (b + 0.5) / directions;
            float3 direction = float3(sin(theta) * cos(phi), cos(theta), sin(theta) * sin(phi));
            float ground = SphereEnter(origin, direction, BottomRadius);
            float pathLength = ground > 0.0 ? ground : SphereExit(origin, direction, TopRadius);
            float dt = pathLength / steps;
            float3 throughput = 1.0;
            float3 light = 0.0;
            float3 share = 0.0;
            [loop]
            for (int s = 0; s < steps; s++)
            {
                float3 p = origin + direction * ((s + 0.5) * dt);
                Medium m = MediumAt(length(p) - BottomRadius);
                float3 stepTransmittance = exp(-m.Extinction * dt);
                float3 integral = (1.0 - stepTransmittance) / max(m.Extinction, 1e-6);
                float3 sunLight = TransmittanceToSpace(p, toSun) * saturate(dot(normalize(p), toSun) * 4.0 + 0.5);
                light += throughput * m.Scattering * sunLight / (4.0 * PI) * integral;
                share += throughput * m.Scattering * integral;
                throughput *= stepTransmittance;
            }

            if (ground > 0.0)
            {
                float3 p = origin + direction * ground;
                light += throughput * TransmittanceToSpace(p, toSun) * saturate(dot(normalize(p), toSun)) * GroundAlbedo / PI;
            }

            second += light;
            transfer += share;
        }
    }

    float count = directions * directions;
    second /= count;
    transfer /= count;
    return float4(second / max(1.0 - transfer, 1e-3), 1.0);
}

// Sky-view coordinates: u the world azimuth, v the elevation with resolution crowded at the horizon.
float2 SkyViewUv(float3 direction)
{
    float elevation = asin(clamp(direction.y, -1.0, 1.0));
    float v = 0.5 + 0.5 * sign(elevation) * sqrt(abs(elevation) / (PI * 0.5));
    return float2(atan2(direction.x, direction.z) / (2.0 * PI) + 0.5, 1.0 - v);
}

float3 SkyViewDirection(float2 uv)
{
    float v = 1.0 - uv.y;
    float t = (v - 0.5) * 2.0;
    float elevation = sign(t) * t * t * (PI * 0.5);
    float azimuth = (uv.x - 0.5) * 2.0 * PI;
    return float3(sin(azimuth) * cos(elevation), sin(elevation), cos(azimuth) * cos(elevation));
}

// Single and multiple scattering of one light at a point, per unit light.
float3 LightScattering(Medium m, float3 position, float3 direction, float3 toLight)
{
    float cosine = dot(direction, toLight);
    float3 single = m.Rayleigh * RayleighPhase(cosine) + m.Mie * MiePhase(cosine);
    float3 sunLight = TransmittanceToSpace(position, toLight);
    return single * sunLight + m.Scattering * MultipleScattering(position, toLight);
}

// The sine of the sun's elevation (about 3 degrees) above which the sky view leaves out the moon's sky.
static const float MoonSkyFades = 0.05;

// The sky's radiance around the viewer for the sun and the moon at their light.
float4 PS_SkyView(FullscreenOut i) : SV_Target0
{
    float3 direction = SkyViewDirection(i.Uv);
    float3 origin = ObserverPosition();
    float ground = SphereEnter(origin, direction, BottomRadius);
    float pathLength = ground > 0.0 ? ground : SphereExit(origin, direction, TopRadius);
    float3 throughput = 1.0;
    float3 radiance = 0.0;
    const int steps = 32;
    float previous = 0.0;
    [loop]
    for (int s = 0; s < steps; s++)
    {
        // Samples crowd toward the viewer, where the air is densest.
        float t = pathLength * pow((s + 1.0) / steps, 2.0);
        float dt = t - previous;
        float3 p = origin + direction * (previous + 0.5 * dt);
        previous = t;
        Medium m = MediumAt(length(p) - BottomRadius);
        float3 stepTransmittance = exp(-m.Extinction * dt);
        float3 integral = (1.0 - stepTransmittance) / max(m.Extinction, 1e-6);
        float3 light = LightScattering(m, p, direction, ToSun.xyz) * ToSun.w;
        // The moon's sky fades out as the sun climbs past the horizon, where it is already a fraction of a level of the
        // sun's, and is left out above MoonSkyFades.
        float moonShare = saturate(1.0 - ToSun.y / MoonSkyFades);
        [branch]
        if (moonShare > 0.0)
        {
            light += LightScattering(m, p, direction, ToMoon.xyz) * ToMoon.w * moonShare;
        }

        radiance += throughput * light * integral;
        throughput *= stepTransmittance;
    }

    return float4(radiance, 1.0);
}

// Cells along each side of the noise volume (PristonCloudNoise.Size).
static const float CloudNoiseCells = 64.0;

// The noise volume read with its fraction eased between texels (one bilinear fetch): plain linear interpolation bends
// at every texel, and the coverage threshold that stretches the density turns those bends into contour lines.
float4 SmoothNoise(float3 uvw)
{
    float3 p = uvw * CloudNoiseCells + 0.5;
    float3 cell = floor(p);
    float3 f = p - cell;
    f = f * f * (3.0 - 2.0 * f);
    return CloudNoise.SampleLevel(CloudNoiseSampler, (cell + f - 0.5) / CloudNoiseCells, 0);
}

// How far the deck closes the low sky: none under a fair sky, a third overcast, all of it in a storm (from coverage
// DeckClosesAt over DeckCloses).
static const float DeckClosesAt = 0.45;
// The share of the hue a fully closed sky loses.
static const float ClosedSkyGrey = 0.9;
static const float DeckCloses = 0.35;
float DeckClosure()
{
    return saturate((Clouds.x - DeckClosesAt) / DeckCloses);
}

float CloudRemap(float value, float low, float high, float newLow, float newHigh)
{
    return newLow + (value - low) * (newHigh - newLow) / max(high - low, 1e-5);
}

// A closing sky lays a stratus deck from coverage StratusAt, at this density.
static const float StratusAt = 0.7;
static const float StratusDensity = 0.35;

// The fBm of the noise volume's three Worley octaves.
float Fbm(float4 noise)
{
    return noise.g * 0.625 + noise.b * 0.25 + noise.a * 0.125;
}

// The coverage pattern read with SmoothNoise's easing in two dimensions.
float SmoothCoverage(float2 uv)
{
    float2 p = uv * CloudNoiseCells + 0.5;
    float2 cell = floor(p);
    float2 f = p - cell;
    f = f * f * (3.0 - 2.0 * f);
    return CoverageMap.SampleLevel(CoverageSampler, (cell + f - 0.5) / CloudNoiseCells, 0).r;
}

// Coverage at a horizontal position: the weather's, varied by a broad pattern so clear and clouded regions alternate.
float CoverageAt(float2 position)
{
    float pattern = SmoothCoverage(position / CloudCoverageTile);
    return saturate(Clouds.x + (pattern - 0.5) * 0.7);
}

// Density (0..1) at a position whose height runs 0..1 through the layer: cumulus rounded below and rising with the
// coverage, eroded by detail; a closing sky lays a stratus deck in the lower half of the layer.
float CloudDensityAt(float3 position, float height, float detail)
{
    if (height <= 0.0 || height >= 1.0)
    {
        return 0.0;
    }

    float local = CoverageAt(position.xz);
    float stratus = saturate((Clouds.x - StratusAt) / (1.0 - StratusAt)) * saturate(height * 8.0) * saturate((0.6 - height) * 4.0) * StratusDensity;
    if (local <= 0.0)
    {
        return stratus;
    }

    float profile = saturate(height * 5.0) * saturate((1.0 - height) * (1.0 + 2.0 * (1.0 - local)));
    // The shape below never exceeds the profile (the remapped noise is at most 1) and the density needs it above
    // 1 - local, so there the cumulus is empty without reading the noise.
    if (profile <= 1.0 - local)
    {
        return stratus;
    }

    float4 shapeNoise = SmoothNoise(position / CloudNoiseTile);
    float fbm = Fbm(shapeNoise);
    float shape = CloudRemap(shapeNoise.r, fbm - 1.0, 1.0, 0.0, 1.0) * profile;
    float density = saturate(CloudRemap(shape, 1.0 - local, 1.0, 0.0, 1.0)) * local;
    // The eroding detail, by its weight: far clouds take none, as its fine cells would shimmer between the texels of a
    // distant stretch of sky.
    if (detail > 0.0 && density > 0.0)
    {
        float4 detailNoise = SmoothNoise(position / (CloudNoiseTile * 0.12));
        float erosion = Fbm(detailNoise);
        erosion = lerp(erosion, 1.0 - erosion, saturate(height * 4.0));
        density = lerp(density, saturate(CloudRemap(density, erosion * 0.38, 1.0, 0.0, 1.0)), detail);
    }

    return max(density, stratus);
}

// The cloud position of a point: the wind's and the camera's offset added, km.
float3 CloudPosition(float3 p)
{
    return float3(p.x + CloudOffset.x, length(p) - BottomRadius - CloudBottom, p.z + CloudOffset.y);
}

// Strong forward scattering with a weaker backward lobe.
float CloudPhase(float cosine)
{
    return lerp(HenyeyGreenstein(cosine, 0.8), HenyeyGreenstein(cosine, -0.3), 0.3);
}

// The clouds as the sky shows them: four bilinear reads half a texel around uv on each axis, averaged. The marches update
// one texel of each 2x2 block in turn while the history between them softens a little at every move with the wind, so
// the texel marched last stands out from the others in a pattern two texels wide; this average cancels that pattern at
// every sub-texel position (each axis's pair of reads sums a two-texel period to zero), where the spline below would
// sharpen it into a grain that grows as the clouds drift.
float4 ShownClouds(float2 uv)
{
    float2 offset = 0.5 / CloudMapSize.xy;
    float4 result = CloudMap.SampleLevel(CloudMapSampler, uv + float2(-offset.x, -offset.y), 0);
    result += CloudMap.SampleLevel(CloudMapSampler, uv + float2(offset.x, -offset.y), 0);
    result += CloudMap.SampleLevel(CloudMapSampler, uv + float2(-offset.x, offset.y), 0);
    result += CloudMap.SampleLevel(CloudMapSampler, uv + float2(offset.x, offset.y), 0);
    return result * 0.25;
}

// The clouds' hemisphere read through a Catmull-Rom spline (nine bilinear fetches): it passes through every texel, so
// the history moved with the wind keeps the clouds' edges.
float4 SmoothClouds(float2 uv)
{
    float2 size = CloudMapSize.xy;
    float2 p = uv * size - 0.5;
    float2 cell = floor(p);
    float2 f = p - cell;
    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
    float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
    float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
    float2 w3 = f * f * (-0.5 + 0.5 * f);
    float2 w12 = w1 + w2;
    float2 offset12 = w2 / w12;
    float2 t0 = (cell - 0.5) / size;
    float2 t3 = (cell + 2.5) / size;
    float2 t12 = (cell + 0.5 + offset12) / size;
    float4 result = 0.0;
    result += CloudMap.SampleLevel(CloudMapSampler, float2(t0.x, t0.y), 0) * w0.x * w0.y;
    result += CloudMap.SampleLevel(CloudMapSampler, float2(t12.x, t0.y), 0) * w12.x * w0.y;
    result += CloudMap.SampleLevel(CloudMapSampler, float2(t3.x, t0.y), 0) * w3.x * w0.y;
    result += CloudMap.SampleLevel(CloudMapSampler, float2(t0.x, t12.y), 0) * w0.x * w12.y;
    result += CloudMap.SampleLevel(CloudMapSampler, float2(t12.x, t12.y), 0) * w12.x * w12.y;
    result += CloudMap.SampleLevel(CloudMapSampler, float2(t3.x, t12.y), 0) * w3.x * w12.y;
    result += CloudMap.SampleLevel(CloudMapSampler, float2(t0.x, t3.y), 0) * w0.x * w3.y;
    result += CloudMap.SampleLevel(CloudMapSampler, float2(t12.x, t3.y), 0) * w12.x * w3.y;
    result += CloudMap.SampleLevel(CloudMapSampler, float2(t3.x, t3.y), 0) * w3.x * w3.y;
    // The spline overshoots a little at sharp edges: keep the light non-negative and the transmittance in range.
    return float4(max(result.rgb, 0.0), saturate(result.a));
}

// The clouds' hemisphere by azimuth (u, wrapping) and elevation (v: the square root of its share of a right angle, 0 at
// the horizon), so the low sky the camera looks at holds most of the texels.
float2 CloudUv(float3 direction)
{
    float elevation = asin(saturate(direction.y));
    return float2(atan2(direction.x, direction.z) / (2.0 * PI) + 0.5, sqrt(elevation / (PI * 0.5)));
}

float3 CloudDirection(float2 uv)
{
    float elevation = uv.y * uv.y * (PI * 0.5);
    float azimuth = (uv.x - 0.5) * 2.0 * PI;
    return float3(sin(azimuth) * cos(elevation), sin(elevation), cos(azimuth) * cos(elevation));
}

// Optical depth from a point toward a light through the layer, in lengthening steps without detail, each sample at
// jitter of its step: fixed sample points would light the clouds in contour bands that drift with them, while a jitter
// that changes each frame averages out in the clouds' history.
float CloudLightDepth(float3 position, float3 toLight, float jitter)
{
    float depth = 0.0;
    float step = 0.12;
    float travelled = 0.0;
    [loop]
    for (int s = 0; s < CloudLightSteps; s++)
    {
        travelled += step;
        float3 p = position + toLight * (travelled - step * (1.0 - jitter));
        float3 c = CloudPosition(p);
        depth += CloudDensityAt(c, c.y / CloudThickness, 0.0) * step;
        step *= 1.8;
    }

    return depth * CloudExtinction * Clouds.y;
}

float3 SkyViewAt(float3 direction)
{
    float2 uv = SkyViewUv(normalize(float3(direction.x, max(direction.y, 0.01), direction.z)));
    return SkyViewLut.SampleLevel(SkyViewSampler, uv, 0).rgb * SkyViewLight.x;
}

// One texel of the clouds' hemisphere: rgb the light they send toward the viewer, a the share of the sky behind they
// let through, the march jittered per texel and per march so the history averages it out. The march (Clouds) renders
// into a target of half the hemisphere's width and height: each fragment marches the texel of its 2x2 block that this
// frame's phase (CloudMapSize.zw) names, so neighbouring fragments march neighbouring directions and no lane idles. The
// merge (CloudMerge) blends those texels into the moved history; the other three of each block keep it.
float4 PS_Clouds(FullscreenOut i) : SV_Target0
{
    int2 texel = int2(i.Position.xy) * 2 + int2(CloudMapSize.zw);
    float2 uv = (texel + 0.5) / CloudMapSize.xy;
    float3 direction = CloudDirection(uv);
    if (direction.y < 0.003 || Clouds.x <= 0.0)
    {
        return float4(0.0, 0.0, 0.0, 1.0);
    }

    float3 origin = ObserverPosition();
    float start = SphereExit(origin, direction, BottomRadius + CloudBottom);
    float end = min(SphereExit(origin, direction, BottomRadius + CloudBottom + CloudThickness), start + CloudFarthest);
    // The texel's own march count (it marches once every four marches) steps the golden ratio, so its successive
    // jitters spread evenly over the history it averages.
    float noise = frac(InterleavedGradientNoise(float2(texel)) + floor(Clouds.w / CloudPhases) * 0.618034);
    // Steps by the stretch of the layer crossed: a few straight up, all of them toward the horizon.
    int steps = (int)clamp(ceil((end - start) / CloudStepKilometres), (float)CloudLeastSteps, (float)CloudSteps);
    float dt = (end - start) / steps;
    // The dominant light of the hour lights the clouds; the sky's zenith and horizon give their ambient light.
    // The sun lights the clouds while it is up, the moon after it sets.
    bool moonLights = ToSun.y < MoonLightsClouds;
    float3 toLight = moonLights ? ToMoon.xyz : ToSun.xyz;
    float lightLevel = moonLights ? ToMoon.w : ToSun.w;
    float phase = CloudPhase(dot(direction, toLight));
    float3 zenith = SkyViewAt(float3(0.0, 1.0, 0.0));
    float3 horizon = SkyViewAt(float3(direction.x, 0.05, direction.z));
    float closed = DeckClosure();
    float throughput = 1.0;
    float3 radiance = 0.0;
    [loop]
    for (int s = 0; s < steps && throughput > 0.01; s++)
    {
        float travelled = start + (s + noise) * dt;
        float3 p = origin + direction * travelled;
        float3 c = CloudPosition(p);
        float height = c.y / CloudThickness;
        float detail = saturate((CloudDetailFar - travelled) / (CloudDetailFar - CloudDetailNear));
        float density = CloudDensityAt(c, height, detail) * Clouds.y;
        if (density <= 0.0)
        {
            continue;
        }

        float extinction = density * CloudExtinction;
        float depth = CloudLightDepth(p, toLight, frac(noise + s * 0.618034));
        // Single scattering by Beer's law with the dark sunward edges of a dense cloud (powder), and the light that
        // scatters many times and diffuses through thick cloud (two-stream transmittance, white and nearly isotropic),
        // which keeps an overcast deck's base grey instead of the sky's blue.
        float single = exp(-depth) * lerp(1.0, 1.0 - exp(-depth * 2.0 - 0.1), 0.5) * phase;
        float diffuse = 0.25 / (1.0 + 0.11 * depth);
        float3 sunLight = TransmittanceToSpace(p, toLight) * lightLevel;
        // Under a closing sky the light reaching a cloud has crossed the deck: a low sun's red turns grey, so a storm at
        // dawn or dusk shows a grey deck, not one glowing orange from inside.
        sunLight = lerp(sunLight, Luminance(sunLight).xxx, closed);
        // A rain cloud's denser body keeps the sky's light from its base.
        float3 ambient = lerp(horizon, zenith, height) * (0.5 + 0.5 * height) / Clouds.y;
        // Under a closing sky the clouds light each other: their ambient light turns grey.
        ambient = lerp(ambient, Luminance(ambient).xxx, saturate(Clouds.x));
        // At night the clouds keep a glow of their own (the night sky's, the moon's and the town's light below them),
        // so a stormy night shows its deck against the darker sky.
        ambient += Night.z * NightCloudGlow * float3(0.75, 0.8, 1.0) * (1.2 - height * 0.4);
        float3 scattered = sunLight * (single + diffuse * (0.4 + 0.6 * height) / Clouds.y) + ambient;
        float stepTransmittance = exp(-extinction * dt);
        radiance += throughput * scattered * (1.0 - stepTransmittance);
        throughput *= stepTransmittance;
    }

    // Far clouds fade into the haze between them and the viewer; under a closing sky the deck goes on past the march,
    // so the haze takes the deck's grey instead of opening onto the sky.
    float haze = exp(-start / CloudHazeKilometres);
    float3 deck = (Luminance(lerp(horizon, zenith, 0.3)) * 0.6 / Clouds.y + Night.z * NightCloudGlow) * float3(0.92, 0.95, 1.0);
    return float4(radiance * haze + deck * (1.0 - haze) * closed, lerp(1.0, throughput, haze) * (1.0 - (1.0 - haze) * closed));
}

// The hemisphere's history moved with the clouds: the cloud at a texel's direction (taken a third of the way up the
// layer) stood CloudMotion farther back last frame, so the history is read where that point was seen. Without it a
// drifting cloud would leave its averaged edge behind as a second, wavering edge. This frame's marched texels then
// blend into it (Clouds.z: the share of the new value); the other three of each block keep the moved history.
float4 PS_CloudMerge(FullscreenOut i) : SV_Target0
{
    int2 texel = int2(i.Position.xy);
    float2 uv = (texel + 0.5) / CloudMapSize.xy;
    float3 direction = CloudDirection(uv);
    float3 origin = ObserverPosition();
    float3 cloud = origin + direction * SphereExit(origin, direction, BottomRadius + CloudBottom + CloudThickness * CloudReprojectionHeight);
    float3 seen = normalize(cloud + float3(CloudMotion.x, 0.0, CloudMotion.y) - origin);
    bool marched = all((texel & 1) == int2(CloudMapSize.zw));
    // A new sky (Clouds.z = 1) fills its four phases in turn from undefined targets: take the march as it is and keep
    // the other texels unresampled, so nothing undefined spreads.
    if (Clouds.z >= 1.0)
    {
        return marched ? CloudUpdate.Load(int3(texel / 2, 0)) : CloudMap.Load(int3(texel, 0));
    }

    float4 history = SmoothClouds(CloudUv(seen));
    history.rgb *= CloudMotion.z;
    return marched ? lerp(history, CloudUpdate.Load(int3(texel / 2, 0)), Clouds.z) : history;
}

// The clouds' shadow on the ground: the transmittance toward the light of every texel of CloudShadowArea.x km around
// the camera.
float4 PS_CloudShadow(FullscreenOut i) : SV_Target0
{
    float2 ground = (i.Uv - 0.5) * CloudShadowArea.x;
    float3 p = float3(ground.x, BottomRadius, ground.y);
    // Below SunCastsCloudShadows the surfaces read no cloud shadow (PristonPhysicalSky), so the march needs no other
    // light.
    float3 toLight = normalize(float3(ToSun.x, max(ToSun.y, SunCastsCloudShadows), ToSun.z));
    float enter = SphereExit(p, toLight, BottomRadius + CloudBottom);
    float exit = SphereExit(p, toLight, BottomRadius + CloudBottom + CloudThickness);
    float depth = 0.0;
    const int steps = 10;
    float dt = (exit - enter) / steps;
    [loop]
    for (int s = 0; s < steps; s++)
    {
        float3 q = p + toLight * (enter + (s + 0.5) * dt);
        float3 c = CloudPosition(q);
        depth += CloudDensityAt(c, c.y / CloudThickness, 0.0) * dt;
    }

    return float4(exp(-depth * CloudExtinction * Clouds.y * CloudShadowDarkness), 0.0, 0.0, 1.0);
}

float Hash13(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return frac((p.x + p.y) * p.z);
}

// Stars: one in a share of the cells of the turning sky, twinkling, brighter few; the Milky Way a faint band.
float3 Stars(float3 direction)
{
    if (Night.x <= 0.0)
    {
        return 0.0;
    }

    float turn = Night.y;
    float3 d = float3(direction.x * cos(turn) - direction.z * sin(turn), direction.y, direction.x * sin(turn) + direction.z * cos(turn));
    float3 scaled = d * 180.0;
    float3 cell = floor(scaled);
    float h = Hash13(cell);
    float3 stars = 0.0;
    if (h > 0.92)
    {
        float3 centre = cell + float3(Hash13(cell + 1.7), Hash13(cell + 3.1), Hash13(cell + 5.3));
        float distance = length(scaled - centre);
        float brightness = pow((h - 0.92) / 0.08, 6.0) * 6.0 + 0.4;
        float twinkle = 0.75 + 0.25 * sin(Effects.y * (2.0 + h * 5.0) + h * 40.0);
        float3 tint = lerp(float3(0.75, 0.82, 1.0), float3(1.0, 0.88, 0.7), Hash13(cell + 7.9));
        stars = tint * brightness * twinkle * saturate(1.0 - distance * 2.2);
    }

    // The Milky Way along a tilted great circle, mottled by the cloud noise.
    float band = exp(-pow(dot(d, normalize(float3(0.3, 0.45, 0.84))), 2.0) * 40.0);
    float mottle = CloudNoise.SampleLevel(CloudNoiseSampler, d * 1.5, 0).r;
    return (stars + float3(0.55, 0.6, 0.8) * band * mottle * 0.35) * Night.x;
}

// The aurora: thin folded curtains across the sky between the horizon and the zenith, green below and violet at
// their tops, waving slowly. The layers sample the same curtains from a little higher each, so they stand in vertical
// rays.
float3 Aurora(float3 direction)
{
    if (Night.w <= 0.0 || direction.y < 0.05)
    {
        return 0.0;
    }

    float3 colour = 0.0;
    const int layers = 20;
    float t = Effects.y * 0.02;
    [loop]
    for (int l = 0; l < layers; l++)
    {
        float rise = (float)l / layers;
        float2 at = direction.xz / direction.y * (1.0 + rise * 0.15);
        float warp = CloudNoise.SampleLevel(CloudNoiseSampler, float3(at.x * 0.03 + t, 0.21, at.y * 0.03 - t * 0.3), 0).r;
        float stripe = sin(at.x * 8.0 + at.y * 2.5 + warp * 10.0);
        float rays = CloudNoise.SampleLevel(CloudNoiseSampler, float3(at.x * 1.5, 0.45, at.y * 0.2), 0).b;
        float curtain = pow(saturate(stripe), 12.0) * (0.25 + 0.75 * rays);
        float3 hue = lerp(float3(0.15, 1.0, 0.45), float3(0.65, 0.2, 1.0), rise * rise);
        colour += hue * curtain * (1.0 - rise * 0.7);
    }

    float band = smoothstep(0.05, 0.25, direction.y) * smoothstep(0.95, 0.6, direction.y);
    return colour * (3.0 / layers) * Night.w * band;
}

// The rainbow opposite the sun: the primary bow (red outside), the fainter secondary (red inside), their inner and
// outer angles in degrees from the antisolar point; PristonRenderer.RainbowRadius holds the primary's radius for the
// sun's height that shows it.
static const float2 RainbowPrimary = float2(40.6, 42.5);
static const float2 RainbowSecondary = float2(50.5, 53.5);
static const float RainbowSecondaryShare = 0.35;
float3 Spectrum(float t)
{
    float hue = (1.0 - t) * 0.8;
    return saturate(abs(frac(hue + float3(0.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0) * sin(PI * saturate(t));
}

float3 Rainbow(float3 direction)
{
    if (Effects.x <= 0.0 || direction.y < 0.0)
    {
        return 0.0;
    }

    float angle = degrees(acos(clamp(dot(direction, -ToSun.xyz), -1.0, 1.0)));
    float3 bow = 0.0;
    if (angle > RainbowPrimary.x && angle < RainbowPrimary.y)
    {
        bow += Spectrum((angle - RainbowPrimary.x) / (RainbowPrimary.y - RainbowPrimary.x));
    }

    if (angle > RainbowSecondary.x && angle < RainbowSecondary.y)
    {
        bow += RainbowSecondaryShare * Spectrum(1.0 - (angle - RainbowSecondary.x) / (RainbowSecondary.y - RainbowSecondary.x));
    }

    return bow * Effects.x * saturate(direction.y * 8.0);
}

// Cirrus high above the cumulus: a few patches of fine fibres combed along the wind. A broad pattern places the patches
// and leaves most of the sky clear; fine stretched noise draws the fibres inside them, so they read as hair-thin wisps
// instead of smears. Lit by the hour's light, faint against the sky.
float4 Cirrus(float3 direction, float3 sky)
{
    if (Effects.z <= 0.0 || direction.y < 0.03)
    {
        return float4(0.0, 0.0, 0.0, 1.0);
    }

    float2 at = direction.xz / direction.y * CirrusAltitude + CloudOffset.xy * 2.0;
    float patch = CloudNoise.SampleLevel(CloudNoiseSampler, float3(at.x * 0.012, 0.73, at.y * 0.012), 0).r;
    float placed = saturate((patch - (1.0 - Effects.z * 0.5)) * 4.0);
    if (placed <= 0.0)
    {
        return float4(0.0, 0.0, 0.0, 1.0);
    }

    float fibres = CloudNoise.SampleLevel(CloudNoiseSampler, float3(at.x * 0.03, 0.31, at.y * 0.6), 0).g;
    float fine = CloudNoise.SampleLevel(CloudNoiseSampler, float3(at.x * 0.08, 0.57, at.y * 1.7), 0).b;
    float wisp = placed * saturate((fibres * 0.6 + fine * 0.4 - 0.55) * 5.0) * saturate((direction.y - 0.03) * 8.0);
    float3 light = TransmittanceToSpace(ObserverPosition() + float3(0.0, CirrusAltitude, 0.0), ToSun.xyz) * ToSun.w * 0.04 + sky * 1.2;
    float opacity = wisp * 0.3;
    return float4(light * opacity, 1.0 - opacity);
}

float3 Moon(float3 direction)
{
    float cosine = dot(direction, ToMoon.xyz);
    float edge = cos(MoonRadius);
    if (cosine < edge || MoonFace.w <= 0.0)
    {
        return 0.0;
    }

    // The disc's point as a sphere seen from the viewer, lit by the light of its phase; faint earthshine on the rest.
    float3 up = abs(ToMoon.y) < 0.99 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
    float3 right = normalize(cross(up, ToMoon.xyz));
    float3 top = cross(ToMoon.xyz, right);
    float2 disc = float2(dot(direction, right), dot(direction, top)) / sin(MoonRadius);
    // Local frame: x right, y up, z from the moon toward the viewer.
    float3 normal = float3(disc, sqrt(saturate(1.0 - dot(disc, disc))));
    float3 light = float3(dot(MoonFace.xyz, right), dot(MoonFace.xyz, top), -dot(MoonFace.xyz, ToMoon.xyz));
    float maria = CloudNoise.SampleLevel(CloudNoiseSampler, float3(disc * 0.35, 0.5), 0).g;
    float albedo = lerp(0.55, 1.0, smoothstep(0.35, 0.65, maria));
    float lit = saturate(dot(normal, light)) * albedo + 0.012;
    float rim = saturate((cosine - edge) / (1.0 - edge) * 40.0);
    return MoonFace.w * lit * rim * float3(1.0, 0.97, 0.92);
}

// The sky of a pixel at its display level (0..1): Sky encodes it for 8-bit targets, SkyScene writes it into the scene.
float3 SkyShown(FullscreenOut i)
{
    float2 ndc = float2(i.Uv.x * 2.0 - 1.0, 1.0 - i.Uv.y * 2.0);
    float4 world = mul(float4(ndc, 0.5, 1.0), InverseViewProjection);
    float3 direction = normalize(world.xyz / world.w);
    float3 sky = SkyViewAt(direction);
    float above = saturate(direction.y * 30.0 + 0.5);

    float4 clouds = float4(0.0, 0.0, 0.0, 1.0);
    if (CloudShadowArea.w > 0.5 && direction.y > 0.0)
    {
        clouds = ShownClouds(CloudUv(direction));
    }

    float4 cirrus = Cirrus(direction, sky);

    // Behind the clouds: the stars and the Milky Way, the aurora, the moon and the sun's disc. The disc outshines the
    // sky thousands of times, so the share of it a cloud lets through would still clip white: any cloud with a body
    // (and an overcast sky without drawn clouds) hides it, and the light it sends through the cloud is the cloud's own
    // forward scattering.
    // The stars and the moon outshine a dark cloud's share of them too: a cloud with a body hides them.
    // Below the horizon (above 0) the space and the sun add nothing, so neither is computed there.
    float behind = smoothstep(0.5, 0.95, clouds.a);
    float3 colour = sky;
    [branch]
    if (above > 0.0)
    {
        float3 space = (Stars(direction) + Aurora(direction) + Moon(direction)) * behind + Night.z * (1.0 + 3.0 * pow(1.0 - saturate(direction.y), 4.0));
        if (any(space > 0.0))
        {
            colour += space * TransmittanceToSpace(ObserverPosition(), direction) * above;
        }

        // The sun: a limb-darkened disc with a soft edge and the aureole the air and the haze scatter around it, both
        // behind the clouds and dimmed once by the air toward the sun. A haze (the morning mist) veils the disc and
        // widens the glow, so the sun shows as a soft bright patch through it.
        float haze = saturate(CloudOffset.z);
        float angle = acos(clamp(dot(direction, ToSun.xyz), -1.0, 1.0));
        float veiled = smoothstep(0.6, 0.97, clouds.a) * cirrus.a * saturate(1.0 - CloudShadowArea.y * 1.5);
        float3 sunLight = ToSun.w * TransmittanceToSpace(ObserverPosition(), ToSun.xyz) * veiled * above;
        float edge = saturate((SunRadius - angle) / (SunRadius * 0.15));
        float centre = saturate(1.0 - angle / SunRadius);
        float disc = SunDiscRadiance * edge * (0.45 + 0.55 * sqrt(centre)) * lerp(1.0, SunThroughMist, haze);
        float aureole = SunAureole * (exp(-angle * SunGlowTight) + 0.25 * exp(-angle * lerp(SunGlowWide, SunGlowMist, haze)))
            * (1.0 + 3.0 * haze);
        colour += sunLight * (disc + aureole);
    }

    colour = colour * cirrus.a + cirrus.rgb;
    if (CloudShadowArea.w > 0.5 && direction.y > 0.0)
    {
        // A strike lights the clouds from inside, on its side of the sky; it flashes too briefly for their history.
        float flash = exp(-(1.0 - dot(direction, Flash.xyz)) * 6.0) * Flash.w;
        colour = colour * clouds.a + clouds.rgb + flash * (1.0 - clouds.a) * float3(0.85, 0.9, 1.0);
    }

    // Under a closing sky the deck reaches the horizon: the band below the clouds' hemisphere takes the deck of its
    // azimuth instead of the clear sky's glow (nothing to read while the deck is open).
    if (CloudShadowArea.w > 0.5 && direction.y <= 0.004 && DeckClosure() > 0.0)
    {
        float4 edge = SmoothClouds(CloudUv(normalize(float3(direction.x, 0.01, direction.z))));
        colour = lerp(colour, colour * edge.a + edge.rgb, DeckClosure());
    }

    // A closed sky is grey whatever the hour: the glow of a low sun behind the deck keeps a trace of its warmth only.
    if (CloudShadowArea.w > 0.5)
    {
        colour = lerp(colour, Luminance(colour).xxx, ClosedSkyGrey * DeckClosure());
    }

    // Without drawn clouds an overcast sky turns a flat grey of its own light.
    colour = lerp(colour, Luminance(sky).xxx * 0.8, CloudShadowArea.y * above);
    colour += Rainbow(direction) * sky * 1.6;
    // A soft knee above 0.6 keeps the hue and the shading of a bright sky and of sunlit clouds instead of clipping
    // each channel or flattening them into plateaus; far past the display's white (the sun) it bleaches toward white,
    // as film and the eye do, so the sun burns white-gold instead of a flat orange coin.
    float3 shown = colour * Effects.w;
    float peak = max(max(shown.r, shown.g), shown.b);
    if (peak > 0.6)
    {
        float3 kneed = shown * ((0.6 + 0.4 * (1.0 - exp(-(peak - 0.6) * 1.5))) / peak);
        shown = lerp(kneed, float3(1.0, 0.97, 0.9), saturate((peak - 2.0) / 30.0));
    }

    return saturate(shown);
}

float4 PS_Sky(FullscreenOut i) : SV_Target0
{
    float3 display = LinearToSrgb(SkyShown(i));
    // Dither the 8-bit gradients.
    display += (InterleavedGradientNoise(i.Position.xy) - 0.5) / 255.0;
    return float4(display, 1.0);
}

// The scene's sky (PristonPhysicalSky.DrawScene) in half floats, so without the 8-bit dither, and the sky's motion
// marker and depth for the temporal targets (discarded when they are not bound).
SceneOut PS_SkyScene(FullscreenOut i)
{
    return SkyFill(SkyShown(i) * SceneSky.x);
}

technique Transmittance { pass P0 { VertexShader = compile vs_6_0 VS_Fullscreen(); PixelShader = compile ps_6_0 PS_Transmittance(); } }
technique Multiple { pass P0 { VertexShader = compile vs_6_0 VS_Fullscreen(); PixelShader = compile ps_6_0 PS_Multiple(); } }
technique SkyView { pass P0 { VertexShader = compile vs_6_0 VS_Fullscreen(); PixelShader = compile ps_6_0 PS_SkyView(); } }
technique Clouds { pass P0 { VertexShader = compile vs_6_0 VS_Fullscreen(); PixelShader = compile ps_6_0 PS_Clouds(); } }
technique CloudMerge { pass P0 { VertexShader = compile vs_6_0 VS_Fullscreen(); PixelShader = compile ps_6_0 PS_CloudMerge(); } }
technique CloudShadow { pass P0 { VertexShader = compile vs_6_0 VS_Fullscreen(); PixelShader = compile ps_6_0 PS_CloudShadow(); } }
technique Sky { pass P0 { VertexShader = compile vs_6_0 VS_Fullscreen(); PixelShader = compile ps_6_0 PS_Sky(); } }
technique SkyScene { pass P0 { VertexShader = compile vs_6_0 VS_Fullscreen(); PixelShader = compile ps_6_0 PS_SkyScene(); } }
