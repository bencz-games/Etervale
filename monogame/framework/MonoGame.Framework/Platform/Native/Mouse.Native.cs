// MonoGame - Copyright (C) MonoGame Foundation, Inc
// This file is subject to the terms and conditions defined in
// file 'LICENSE.txt', which is part of this source code package.

using System;
using MonoGame.Interop;

namespace Microsoft.Xna.Framework.Input;

public static partial class Mouse
{
    private static MouseState? _primaryTouchPointer;

    /// <summary>Sets the primary window's touch pointer for the current game-thread update, or restores mouse input.</summary>
    public static void SetPrimaryTouchPointer(MouseState? state)
    {
        _primaryTouchPointer = state;
    }

    private static IntPtr PlatformGetWindowHandle()
    {
        // TODO: Multiple window support.

        return PrimaryWindow.Handle;
    }

    private static void PlatformSetWindowHandle(IntPtr windowHandle)
    {
        // TODO: Multiple window support.
    }

    private static unsafe MouseState PlatformGetState(GameWindow window)
    {
        // Native mouse events still supply the state when a touch pointer is not active.
        return window == PrimaryWindow && _primaryTouchPointer.HasValue ? _primaryTouchPointer.Value : window.MouseState;
    }

    private static unsafe void PlatformSetPosition(int x, int y)
    {
        // TODO: Multiple window support.

        PrimaryWindow.MouseState.X = x;
        PrimaryWindow.MouseState.Y = y;

        var window = PrimaryWindow as NativeGameWindow;
        if (window == null)
            return;

        MGP.Mouse_WarpPosition(window._handle, x, y);
    }

    private static unsafe void PlatformSetCursor(MouseCursor cursor)
    {
        // TODO: Multiple window support?

        var window = PrimaryWindow as NativeGameWindow;
        if (window == null || window.Handle == IntPtr.Zero)
            return;

        MGP.Window_SetCursor(window._handle, (MGP_Cursor*)cursor.Handle);
    }
}
