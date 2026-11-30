using System.Collections.Generic;
using Microsoft.Xna.Framework.Input;

namespace FSO.Common.Utils
{
    /// <summary>
    /// Collects mouse transitions between 60Hz updates so that quick press/release
    /// pairs are not missed (common on macOS trackpads). Poll from Draw as well as
    /// Update; every button change is queued, and each Sample() call emits one queued
    /// transition, so a fast click shows up as a pressed frame followed by a released
    /// frame instead of being skipped. Consecutive position-only changes collapse into
    /// the newest one, keeping pointer motion current with at most a few frames of lag.
    /// </summary>
    public static class MouseInputPump
    {
        private const int MaxPending = 8;

        private static readonly List<MouseState> Pending = new List<MouseState>(MaxPending);
        private static MouseState Last = new MouseState();

        /// <summary>
        /// Reads the mouse and queues any transition since the last poll.
        /// </summary>
        public static void Poll()
        {
            var state = Mouse.GetState();
            if (state == Last) return;

            if (SameButtons(Last, state) && Pending.Count > 0)
            {
                // position/scroll-only change: newest one supersedes a queued one
                var tail = Pending[Pending.Count - 1];
                if (SameButtons(tail, state))
                {
                    Pending[Pending.Count - 1] = state;
                    Last = state;
                    return;
                }
            }

            Pending.Add(state);
            Last = state;
            if (Pending.Count > MaxPending) Pending.RemoveAt(0);
        }

        /// <summary>
        /// The next queued transition for this update, or the current polled state
        /// when the queue is empty.
        /// </summary>
        public static MouseState Sample()
        {
            Poll();
            if (Pending.Count > 0)
            {
                var state = Pending[0];
                Pending.RemoveAt(0);
                return state;
            }
            return Last;
        }

        private static bool SameButtons(MouseState a, MouseState b)
        {
            return a.LeftButton == b.LeftButton && a.MiddleButton == b.MiddleButton
                && a.RightButton == b.RightButton && a.XButton1 == b.XButton1
                && a.XButton2 == b.XButton2;
        }
    }
}
