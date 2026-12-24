namespace PristonTale.Engine3D.Rendering;

public static class SceneRenderScale
{
    public static bool IsValid(int percent) => percent is 25 or 50 or 75 or 100;

    public static int Dimension(int size, int percent)
    {
        if (!IsValid(percent))
        {
            percent = 100;
        }
        return (int)Math.Max(1L, (long)Math.Max(1, size) * percent / 100);
    }
}
