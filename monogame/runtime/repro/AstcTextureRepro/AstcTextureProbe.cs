using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace EtervaleGpuRepro;

public static class AstcTextureProbe
{
    public static bool Run(GraphicsDevice device, Action<string> report)
    {
        bool passed = true;
        bool bc = device.SupportsCompressedTexture2D(SurfaceFormat.Dxt5, 7, 5, 3);
        report($"[ASTC-PROBE] Dxt5 supported={bc}");
        if (!bc)
        {
            try
            {
                using var unexpected = new Texture2D(device, 7, 5, true, SurfaceFormat.Dxt5);
                report("[ASTC-PROBE] FAIL Dxt5 unsupported construction accepted");
                passed = false;
            }
            catch (NotSupportedException)
            {
                report("[ASTC-PROBE] PASS Dxt5 unsupported construction rejected");
            }
        }
        foreach (var format in new[] { SurfaceFormat.Astc4X4Rgba, SurfaceFormat.Astc4X4RgbaSRgb })
        {
            bool supported = device.SupportsCompressedTexture2D(format, 7, 5, 3);
            report($"[ASTC-PROBE] {format} supported={supported}");
            if (!supported)
            {
                try
                {
                    using var unexpected = new Texture2D(device, 7, 5, true, format);
                    report($"[ASTC-PROBE] FAIL {format} unsupported construction accepted");
                    passed = false;
                }
                catch (NotSupportedException)
                {
                    report($"[ASTC-PROBE] SKIP {format} unsupported; construction rejected");
                }
                continue;
            }

            Check(device, format, report);
        }
        return passed;
    }

    private static void Check(GraphicsDevice device, SurfaceFormat format, Action<string> report)
    {
        using var source = new Texture2D(device, 7, 5, true, format);
        using var target = new RenderTarget2D(device, 16, 16, false, SurfaceFormat.Color, DepthFormat.None);
        using var batch = new SpriteBatch(device);
        var originalTargets = device.GetRenderTargets();
        var originalViewport = device.Viewport;
        var originalScissor = device.ScissorRectangle;
        try
        {
            if (source.LevelCount != 3)
            {
                throw new InvalidOperationException($"{format}: expected three mip levels, got {source.LevelCount}");
            }
            // Refuse an unaligned offset and a truncated payload before reaching the native copy path.
            Reject(() => source.SetData(0, new Rectangle(1, 0, 4, 4), new byte[16], 0, 16));
            Reject(() => source.SetData(0, null, new byte[63], 0, 63));
            report($"[ASTC-PROBE] PASS {format} invalid copies rejected");

            for (int level = 0; level < source.LevelCount; level++)
            {
                byte channel = (byte)(64 + 64 * level);
                var payload = Blocks(Math.Max(1, source.Width >> level), Math.Max(1, source.Height >> level), channel);
                source.SetData(level, null, payload, 0, payload.Length);
                var readback = new byte[payload.Length];
                source.GetData(level, null, readback, 0, readback.Length);
                if (!payload.AsSpan().SequenceEqual(readback))
                {
                    throw new InvalidOperationException($"{format} mip {level}: compressed readback mismatch");
                }
            }

            for (int level = 0; level < source.LevelCount; level++)
            {
                using var sampler = new SamplerState
                {
                    Filter = TextureFilter.Linear,
                    AddressU = TextureAddressMode.Clamp,
                    AddressV = TextureAddressMode.Clamp,
                    MaxMipLevel = level,
                };
                device.SetRenderTarget(target);
                device.Clear(Color.Magenta);
                batch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, sampler, DepthStencilState.None, RasterizerState.CullNone);
                batch.Draw(source, new Rectangle(0, 0, 16, 16), Color.White);
                batch.End();
                device.SetRenderTarget(null);
                var pixels = new Color[16 * 16];
                target.GetData(pixels);
                int channel = 64 + 64 * level;
                double normalized = channel / 255.0;
                int expected = format == SurfaceFormat.Astc4X4RgbaSRgb
                    ? (int)Math.Round(255 * (normalized <= 0.04045 ? normalized / 12.92 : Math.Pow((normalized + 0.055) / 1.055, 2.4)))
                    : channel;
                foreach (var pixel in pixels)
                {
                    if (Math.Abs(pixel.R - expected) > 2 || Math.Abs(pixel.G - expected) > 2
                        || Math.Abs(pixel.B - expected) > 2 || Math.Abs(pixel.A - 128) > 2)
                    {
                        throw new InvalidOperationException($"{format} mip {level}: expected ({expected},{expected},{expected},128), got {pixel}");
                    }
                }
                device.Textures[0] = null;
                device.SamplerStates[0] = SamplerState.PointClamp;
                report($"[ASTC-PROBE] PASS {format} mip={level} bytes and sampled pixels");
            }
        }
        finally
        {
            device.Textures[0] = null;
            device.SamplerStates[0] = SamplerState.PointClamp;
            device.SetRenderTargets(originalTargets);
            device.Viewport = originalViewport;
            device.ScissorRectangle = originalScissor;
        }
    }

    private static void Reject(Action operation)
    {
        try
        {
            operation();
        }
        catch (ArgumentException)
        {
            return;
        }
        throw new InvalidOperationException("Invalid compressed copy was accepted");
    }

    private static byte[] Blocks(int width, int height, byte channel)
    {
        // ASTC LDR void-extent constant-colour block: 16-bit UNORM RGBA, little endian.
        byte[] block = [0xFC, 0xFD, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
            channel, channel, channel, channel, channel, channel, 128, 128];
        var bytes = new byte[((width + 3) / 4) * ((height + 3) / 4) * block.Length];
        for (int i = 0; i < bytes.Length; i += block.Length)
        {
            block.CopyTo(bytes, i);
        }
        return bytes;
    }
}
