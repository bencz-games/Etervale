using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Input;
using PristonTale.Gameplay.UI.Input;
using PristonTale.Engine3D.Diagnostics;

namespace EtervaleAndroidGame;

internal sealed class AndroidClientInput : IClientPlatformInput, IClientPerformanceSink, IDisposable
{
    private readonly TouchPointer _pointer = new();
    public MobileSticks Sticks { get; } = new();
    private bool _textInputShown;
    private int _width;
    private int _height;
    private readonly AndroidPerformanceLog _performance = new();

    public void Publish(in ClientPerformanceSample sample) => _performance.Publish(sample);

    [DllImport("mgruntime", EntryPoint = "Etervale_Android_PopTouch", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    private static extern int PopTouch(out int type, out long device, out long finger, out float x, out float y);

    [DllImport("mgruntime", EntryPoint = "Etervale_Android_StartTextInput", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    private static extern void StartTextInput();

    [DllImport("mgruntime", EntryPoint = "Etervale_Android_StopTextInput", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    private static extern void StopTextInput();

    public void Advance(bool active, int width, int height)
    {
        var changed = _width != 0 && (_width != width || _height != height);
        _width = width;
        _height = height;
        var accept = active && !changed && width > 0 && height > 0;
        if (!accept)
        {
            _pointer.Reset();
            Sticks.Reset();
            if (!active)
            {
                HideTextInput();
            }
        }

        if (Sticks.Editing)
        {
            _pointer.Reset();
        }

        while (PopTouch(out var type, out var device, out var finger, out var x, out var y) != 0)
        {
            if (accept)
            {
                var contact = new TouchContact((TouchPhase)type, device, finger, x, y);
                if (contact.Phase == TouchPhase.Reset || !float.IsFinite(x) || !float.IsFinite(y))
                {
                    Sticks.Reset();
                    _pointer.Reset();
                }
                else if (!Sticks.Consume(contact, width, height))
                {
                    _pointer.Push(contact);
                }
            }
        }

        Mouse.SetPrimaryTouchPointer(_pointer.ReadFrame(width, height));
    }

    public void Reset()
    {
        _pointer.Reset();
        Sticks.SetEnabled(false);
        HideTextInput();
    }

    public void ShowTextInput()
    {
        // A fresh tap can reopen an IME dismissed by the system Back action.
        StartTextInput();
        _textInputShown = true;
    }

    public void HideTextInput()
    {
        if (_textInputShown)
        {
            StopTextInput();
            _textInputShown = false;
        }
    }

    public void Dispose()
    {
        // GameClient resets the input before native disposal. No SDL calls after the window has gone away.
        Mouse.SetPrimaryTouchPointer(null);
        _performance.Dispose();
    }
}
