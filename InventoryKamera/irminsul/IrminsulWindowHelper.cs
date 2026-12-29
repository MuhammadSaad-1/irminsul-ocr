// Copyright (c) 2026 Muhammad Saad (Irminsul-Opt)
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root.

using NLog;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace InventoryKamera.Irminsul
{
    /// <summary>
    /// Restores and focuses the Genshin Impact window cleanly across Fullscreen, Borderless, and Windowed modes.
    /// </summary>
    internal static class IrminsulWindowHelper
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private const int SwRestore = 9;
        private const int SwShow = 5;

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetClientRect(IntPtr hWnd, ref Rect rect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ClientToScreen(IntPtr hWnd, ref Rect rect);

        /// <summary>
        /// Restores a minimized (including Alt-Tabbed exclusive fullscreen) game window and waits
        /// up to <paramref name="timeoutMs"/> until Windows exposes a non-zero client area.
        /// </summary>
        public static bool RestoreAndWaitForClientRect(IntPtr handle, out Rect origin, out Rect client, int timeoutMs = 2000)
        {
            origin = new Rect();
            client = new Rect();
            if (handle == IntPtr.Zero) return false;

            // Fast path: already visible and foreground, so avoid poking ShowWindow/SetForegroundWindow before clicks.
            if (!IsIconic(handle) && GetForegroundWindow() == handle)
            {
                var quickOrigin = new Rect();
                var quickClient = new Rect();
                if (ClientToScreen(handle, ref quickOrigin)
                    && GetClientRect(handle, ref quickClient)
                    && quickClient.Width > 0
                    && quickClient.Height > 0)
                {
                    origin = quickOrigin;
                    client = quickClient;
                    return true;
                }
            }

            if (IsIconic(handle))
            {
                Logger.Info("Game window is minimized (e.g. Fullscreen after Alt-Tab); restoring...");
                ShowWindow(handle, SwRestore);
            }
            else
            {
                ShowWindow(handle, SwShow);
            }

            SetForegroundWindow(handle);

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds <= timeoutMs)
            {
                if (IsIconic(handle))
                {
                    ShowWindow(handle, SwRestore);
                }

                if (GetForegroundWindow() != handle)
                {
                    SetForegroundWindow(handle);
                }

                var testOrigin = new Rect();
                var testClient = new Rect();
                if (ClientToScreen(handle, ref testOrigin)
                    && GetClientRect(handle, ref testClient)
                    && testClient.Width > 0
                    && testClient.Height > 0)
                {
                    // Allow one brief settle frame when coming out of fullscreen restore.
                    if (sw.ElapsedMilliseconds > 0 && GetForegroundWindow() == handle)
                    {
                        Thread.Sleep(120);
                        testOrigin = new Rect();
                        testClient = new Rect();
                        ClientToScreen(handle, ref testOrigin);
                        GetClientRect(handle, ref testClient);
                    }
                    origin = testOrigin;
                    client = testClient;
                    return testClient.Width > 0 && testClient.Height > 0;
                }

                Thread.Sleep(50);
            }

            return false;
        }
    }
}
