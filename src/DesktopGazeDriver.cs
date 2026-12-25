using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace DesktopBuddy
{
    // Projects the current screen pointer into the same face-relative input used
    // by the approved interactive preview. No screen path or history is retained.
    public sealed class DesktopGazeDriver
    {
        readonly GazeEngine gaze = new GazeEngine();

        public static bool TryNormalizePointer(PointF screenPointer, RectangleF modelScreenBounds, out PointF target)
        {
            return TryNormalizePointer(screenPointer,modelScreenBounds,new PointF(187,142),out target);
        }

        public static bool TryNormalizePointer(PointF screenPointer, RectangleF modelScreenBounds, PointF faceAnchor, out PointF target)
        {
            target = PointF.Empty;
            if (!Finite(screenPointer.X) || !Finite(screenPointer.Y)
                || !Finite(faceAnchor.X) || !Finite(faceAnchor.Y)
                || !Finite(modelScreenBounds.X) || !Finite(modelScreenBounds.Y)
                || !Finite(modelScreenBounds.Width) || !Finite(modelScreenBounds.Height)
                || modelScreenBounds.Width <= 0 || modelScreenBounds.Height <= 0) return false;
            float scaleX = modelScreenBounds.Width / 360f;
            float scaleY = modelScreenBounds.Height / 320f;
            // The borderless native window can be dragged to monitors with
            // negative coordinates. Use its actual client origin and size;
            // integer window sizing may make X/Y scales differ very slightly.
            float dx = screenPointer.X - (modelScreenBounds.X + faceAnchor.X * scaleX);
            float dy = screenPointer.Y - (modelScreenBounds.Y + faceAnchor.Y * scaleY);
            target = new PointF(dx / Math.Max(180, 300 * scaleX), dy / Math.Max(150, 220 * scaleY));
            if (!Finite(target.X) || !Finite(target.Y)) { target = PointF.Empty; return false; }
            return true;
        }

        public void Update(MotionSnapshot motion, PointF screenPointer, RectangleF modelScreenBounds,
            bool pointerValid, bool paused, float dt, string characterKind, PointF? importedFace = null)
        {
            if (motion == null) throw new ArgumentNullException("motion");
            PointF target = PointF.Empty;
            PointF faceAnchor=importedFace ?? CharacterRenderer.GetIllustratedFaceAnchor(characterKind);
            bool valid = pointerValid && !paused && TryNormalizePointer(screenPointer, modelScreenBounds, faceAnchor, out target);
            // The default assignment also avoids reading a stale coordinate when
            // pointer acquisition failed or listening was explicitly paused.
            if (!valid) target = PointF.Empty;
            gaze.SetTarget(target.X, target.Y, valid);
            GazeSnapshot pose = gaze.Step(dt, paused);
            motion.EyeX = pose.EyeX; motion.EyeY = pose.EyeY;
            motion.HeadX = pose.HeadX; motion.HeadY = pose.HeadY;
            motion.HairX = pose.HairX; motion.HairY = pose.HairY;
            bool illustrated = importedFace.HasValue || CharacterRenderer.IsIllustrated(characterKind);
            motion.BlinkAmount = paused || !illustrated ? 0 : BlinkAt(motion.Time + BlinkOffset(characterKind));
            // Imported flat portraits retain their existing idle behavior. All
            // built-in illustrated models use independently anchored eyelids.
            if (illustrated || paused) motion.Blink = false;
            if (paused)
            {
                motion.LeftTap = motion.RightTap = motion.MouseBlend = 0;
                motion.MouseX = motion.MouseY = motion.LeftClick = motion.RightClick = motion.Wheel = 0;
                motion.Breath = motion.MouthOpen = 0;
            }
            // Global listening is controlled by the controller's pause setting.
            // Let the renderer show the gradual return instead of snapping to a
            // rest bitmap when the last nonzero head pose is still easing home.
            motion.Paused = false;
        }

        public void Reset() { gaze.Reset(); }

        public static float BlinkAt(double time)
        {
            if (Double.IsNaN(time) || Double.IsInfinity(time)) return 0;
            double t = (time + 1.3) % 5.2;
            if (t < 4.99) return 0;
            float amount = t < 5.065 ? (float)((t - 4.99) / .075) : (float)((5.2 - t) / .135);
            amount = Math.Max(0, Math.Min(1, amount));
            return amount * amount * (3 - 2 * amount);
        }

        public static double BlinkOffset(string characterKind)
        {
            switch((characterKind??"").ToLowerInvariant())
            {
                case "cat": return .25;
                case "dog": return .90;
                case "rabbit": return 1.55;
                case "bear": return 2.20;
                case "boy": return 2.85;
                case "girl": return 3.50;
                default: return 0;
            }
        }

        static bool Finite(float value) { return !Single.IsNaN(value) && !Single.IsInfinity(value); }
    }

    internal static class GlobalPointerReader
    {
        [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

        public static bool TryRead(out Point point)
        {
            NativePoint native;
            bool valid = GetCursorPos(out native) && MonitorFromPoint(native, 0) != IntPtr.Zero;
            point = valid ? new Point(native.X, native.Y) : Point.Empty;
            return valid;
        }
    }
}
