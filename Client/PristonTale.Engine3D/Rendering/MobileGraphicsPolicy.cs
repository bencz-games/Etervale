namespace PristonTale.Engine3D.Rendering;

// A mobile preset is an explicit user choice, never a device-model heuristic or an automatic rewrite.
public static class MobileGraphicsPolicy
{
    public static ClientSettings Apply(ClientSettings current, GraphicsQuality quality)
    {
        var preset = current.WithQuality(quality);
        return quality switch
        {
            GraphicsQuality.Low => preset with
            {
                SceneScalePercent = 50, MaxFps = 30, RealisticSky = false, CloudQuality = CloudQuality.Off,
                WeatherEnabled = false, ShadowsEnabled = false, ShadowMapSize = 1024, ImageBasedLighting = false,
                AutoExposure = false, ColorGrading = false
            },
            GraphicsQuality.Medium => preset with
            {
                SceneScalePercent = 75, MaxFps = 60, RealisticSky = false, CloudQuality = CloudQuality.Off,
                WeatherEnabled = true, ImageBasedLighting = false, AutoExposure = true, ColorGrading = true
            },
            GraphicsQuality.High or GraphicsQuality.Ultra => preset with
            {
                SceneScalePercent = 100, MaxFps = 60, RealisticSky = true, WeatherEnabled = true,
                ImageBasedLighting = true, AutoExposure = true, ColorGrading = true
            },
            _ => preset
        };
    }
}
