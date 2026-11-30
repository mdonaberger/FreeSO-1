using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Input;

namespace FSO.Common.Utils
{
    /// <summary>
    /// Turns raw mouse input into one state per update.
    ///
    /// Polling Mouse.GetState() at update time misses clicks that press and release the button
    /// between two frames. That is common on macOS trackpads, where a tap can be shorter than
    /// one frame, and MonoGame only refreshes its cached state while SDL's event pump runs. So we
    /// observe SDL's own event stream (SDL_AddEventWatch sees every event the game already pumps,
    /// without consuming it) and queue left-button changes as they arrive. Each Sample() then
    /// hands the UI one transition: a pressed frame followed by a released frame, carrying the
    /// coordinates of the actual click.
    ///
    /// Pointer motion always uses the newest position, so movement never waits behind a backlog.
    /// Where SDL cannot be reached (the Windows DirectX build) poll-and-diff is used instead.
    ///
    /// Set SIMITONE_CLICK_DEBUG=1 to log what the event watch receives.
    /// </summary>
    public static class MouseInputPump
    {
        private const uint SDL_MOUSEBUTTONDOWN = 0x401;
        private const uint SDL_MOUSEBUTTONUP = 0x402;
        private const uint SDL_WINDOWEVENT = 0x200;
        private const byte SDL_BUTTON_LEFT = 1;
        private const byte SDL_WINDOWEVENT_FOCUS_LOST = 13;

        /// <summary>Queued clicks older than this are stale (lost focus, modal window) and dropped.</summary>
        private const int ClickTtlMs = 250;
        private const int MaxPending = 16;

        private struct PendingClick
        {
            public bool Down;
            public int X;
            public int Y;
            public int At;
        }

        private struct PendingState
        {
            public MouseState State;
            public int At;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SDLMouseButtonEvent
        {
            public uint Type;
            public uint Timestamp;
            public uint WindowID;
            public uint Which;
            public byte Button;
            public byte State;
            public byte Clicks;
            public byte Padding;
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SDLWindowEvent
        {
            public uint Type;
            public uint Timestamp;
            public uint WindowID;
            public byte Event;
        }

        [StructLayout(LayoutKind.Explicit, Size = 56)]
        private struct SDLEvent
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(0)] public SDLMouseButtonEvent Button;
            [FieldOffset(0)] public SDLWindowEvent Window;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int SDLEventFilter(IntPtr userdata, IntPtr evt);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void AddEventWatchFn(SDLEventFilter filter, IntPtr userdata);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void PumpEventsFn();


        // Held in fields so the delegates outlive the call: SDL keeps the function pointer.
        private static readonly SDLEventFilter Filter = OnSdlEvent;
        private static PumpEventsFn PumpEvents;

        private static readonly object Sync = new object();
        private static readonly Queue<PendingClick> Clicks = new Queue<PendingClick>(MaxPending);
        private static readonly List<PendingState> Pending = new List<PendingState>(8);

        private static MouseState Last = new MouseState();
        private static MouseState Latest = new MouseState();
        private static bool LeftDown;
        private static bool Watched;
        private static bool InstallTried;

        private static readonly bool Debug =
            Environment.GetEnvironmentVariable("SIMITONE_CLICK_DEBUG") != null;

        /// <summary>
        /// Reads the mouse and records anything that changed since the last poll. Safe to call
        /// more than once per frame; only Sample() consumes transitions.
        /// </summary>
        public static void Poll()
        {
            EnsureWatching();
            if (PumpEvents != null)
            {
                try { PumpEvents(); }
                catch { PumpEvents = null; }
            }

            var raw = Mouse.GetState();
            if (Watched)
            {
                // Position comes from MonoGame (window-relative and live); only the left button is
                // taken from the event watch, because a sub-frame tap never reaches MonoGame's
                // per-frame sample.
                Latest = new MouseState(raw.X, raw.Y, raw.ScrollWheelValue,
                    LeftDown ? ButtonState.Pressed : ButtonState.Released,
                    raw.MiddleButton, raw.RightButton, raw.XButton1, raw.XButton2);
                return;
            }

            Latest = raw;
            if (raw == Last) return;

            if (SameButtons(Last, raw) && Pending.Count > 0)
            {
                // position-only change supersedes a queued position-only state
                var tail = Pending[Pending.Count - 1];
                if (SameButtons(tail.State, raw))
                {
                    Pending[Pending.Count - 1] = new PendingState { State = raw, At = Environment.TickCount };
                    Last = raw;
                    return;
                }
            }

            Pending.Add(new PendingState { State = raw, At = Environment.TickCount });
            Last = raw;
            while (Pending.Count > MaxPending) Pending.RemoveAt(0);
        }

        /// <summary>
        /// The next state for this update: a queued click transition when one is waiting (so a
        /// press that already released is still seen as pressed), otherwise the newest position.
        /// </summary>
        public static MouseState Sample()
        {
            Poll();
            var now = Environment.TickCount;

            if (Watched)
            {
                PendingClick click = default;
                while (true)
                {
                    lock (Sync)
                    {
                        if (Clicks.Count == 0) return Latest;
                        click = Clicks.Dequeue();
                    }
                    if (now - click.At <= ClickTtlMs) break;
                    if (Debug) Console.WriteLine("[input] dropped stale click");
                }

                return new MouseState(click.X, click.Y, Latest.ScrollWheelValue,
                    click.Down ? ButtonState.Pressed : ButtonState.Released,
                    Latest.MiddleButton, Latest.RightButton, Latest.XButton1, Latest.XButton2);
            }

            while (Pending.Count > 0)
            {
                var head = Pending[0];
                Pending.RemoveAt(0);
                if (now - head.At > ClickTtlMs) continue;
                return head.State;
            }
            return Latest;
        }

        private static int OnSdlEvent(IntPtr userdata, IntPtr evt)
        {
            try
            {
                var type = (uint)Marshal.ReadInt32(evt);
                if (type == SDL_MOUSEBUTTONDOWN || type == SDL_MOUSEBUTTONUP)
                {
                    var b = Marshal.PtrToStructure<SDLMouseButtonEvent>(evt);
                    if (b.Button != SDL_BUTTON_LEFT) return 1;

                    var down = type == SDL_MOUSEBUTTONDOWN;
                    LeftDown = down;
                    if (Debug) Console.WriteLine($"[input] SDL button {(down ? "down" : "up")} at {b.X},{b.Y}");

                    lock (Sync)
                    {
                        while (Clicks.Count >= MaxPending) Clicks.Dequeue();
                        Clicks.Enqueue(new PendingClick
                        {
                            Down = down,
                            X = b.X,
                            Y = b.Y,
                            At = Environment.TickCount
                        });
                    }
                }
                else if (type == SDL_WINDOWEVENT)
                {
                    var w = Marshal.PtrToStructure<SDLWindowEvent>(evt);
                    if (w.Event == SDL_WINDOWEVENT_FOCUS_LOST)
                    {
                        // Never leave the button latched down when focus goes away.
                        LeftDown = false;
                        lock (Sync) Clicks.Clear();
                    }
                }
            }
            catch
            {
                // never let the watcher break SDL's own event dispatch
            }

            return 1;
        }

        private static void EnsureWatching()
        {
            if (Watched || InstallTried) return;
            InstallTried = true;

            foreach (var name in new[]
            {
                "libSDL2-2.0.0.dylib", "libSDL2.dylib", "SDL2",
                "libSDL2-2.0.so.0", "libSDL2.so", "SDL2.dll"
            })
            {
                if (!NativeLibrary.TryLoad(name, typeof(MouseInputPump).Assembly, null, out var handle))
                    continue;
                if (!NativeLibrary.TryGetExport(handle, "SDL_AddEventWatch", out var addWatchPtr) ||
                    !NativeLibrary.TryGetExport(handle, "SDL_PumpEvents", out var pumpPtr))
                    continue;

                try
                {
                    var addWatch = Marshal.GetDelegateForFunctionPointer<AddEventWatchFn>(addWatchPtr);
                    addWatch(Filter, IntPtr.Zero);
                    PumpEvents = Marshal.GetDelegateForFunctionPointer<PumpEventsFn>(pumpPtr);
                    Watched = true;
                    if (Debug) Console.WriteLine($"[input] SDL event watch installed via {name}");
                    return;
                }
                catch (Exception ex)
                {
                    if (Debug) Console.WriteLine($"[input] SDL event watch failed for {name}: {ex.Message}");
                }
            }

            if (Debug) Console.WriteLine("[input] SDL event watch unavailable, using poll fallback");
        }

        private static bool SameButtons(MouseState a, MouseState b)
        {
            return a.LeftButton == b.LeftButton && a.MiddleButton == b.MiddleButton
                && a.RightButton == b.RightButton && a.XButton1 == b.XButton1
                && a.XButton2 == b.XButton2;
        }
    }
}
