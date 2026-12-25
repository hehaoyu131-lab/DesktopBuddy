using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DesktopBuddy
{
    // A small, head-local mouth layer. The approved source bitmap stays intact.
    // Only the original mouth is repaired from its surrounding facial colours;
    // the new lip follows exactly the same head projection as the original face.
    public sealed class MouthRig
    {
        public const float MaximumOpeningPixels = 8.0f;
        private const int PoseCount = 33, Supersample = 4;
        private readonly int width;
        private readonly int[][] patches = new int[PoseCount][];
        public Rectangle Bounds { get; private set; }

        public static Rectangle GetLocalBounds(string kind, RectangleF imageBounds)
        {
            float left, top, right, bottom, lipX, lipY, slope;
            Anchors(kind, out left, out top, out right, out bottom, out lipX, out lipY, out slope);
            return Rectangle.FromLTRB(
                (int)Math.Floor(imageBounds.X + left / 1374f * imageBounds.Width),
                (int)Math.Floor(imageBounds.Y + top / 1145f * imageBounds.Height),
                (int)Math.Ceiling(imageBounds.X + right / 1374f * imageBounds.Width),
                (int)Math.Ceiling(imageBounds.Y + bottom / 1145f * imageBounds.Height));
        }

        public static float NormalizeOpen(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0 : Math.Max(0, Math.Min(1, value));
        }

        public MouthRig(int[] original, int imageWidth, int imageHeight, string kind, RectangleF imageBounds)
        {
            if (original == null || original.Length != imageWidth * imageHeight)
                throw new ArgumentException("The original mouth layer requires the complete source texture.");
            width = imageWidth;
            Bounds = Rectangle.Intersect(new Rectangle(1, 1, imageWidth - 2, imageHeight - 2), GetLocalBounds(kind, imageBounds));
            BuildApprovedPortrait(original, kind, imageBounds);
        }

        internal MouthRig(int[] original, int imageWidth, int imageHeight, PointF lip, float slope)
        {
            width = imageWidth;
            Rectangle area = new Rectangle((int)lip.X-13,(int)lip.Y-7,27,23);
            Bounds = Rectangle.Intersect(area,new Rectangle(1,1,imageWidth-2,imageHeight-2));
            if (Bounds.IsEmpty) return;
            int[] rest = new int[Bounds.Width*Bounds.Height];
            for (int y=0; y<Bounds.Height; y++)
                Array.Copy(original,(Bounds.Y+y)*width+Bounds.X,rest,y*Bounds.Width,Bounds.Width);
            patches[0]=rest;
            BuildHumanPortrait(rest,lip.X-Bounds.X,lip.Y-Bounds.Y-.6f,7,1.4f,slope);
        }

        // A continuous cross-fade between small cached mouth patches avoids GDI
        // allocation while speaking. Pixels outside Bounds are never written.
        public void Apply(int[] destination, float open)
        {
            if (Bounds.Width<=0 || Bounds.Height<=0) return;
            float position = NormalizeOpen(open) * (PoseCount - 1);
            int first = Math.Min(PoseCount - 1, (int)position);
            int second = Math.Min(PoseCount - 1, first + 1);
            float fraction = position - first;
            for (int y = 0, at = 0; y < Bounds.Height; y++)
            {
                int destinationAt = (Bounds.Y + y) * width + Bounds.X;
                for (int x = 0; x < Bounds.Width; x++, at++)
                    destination[destinationAt + x] = Mix(patches[first][at], patches[second][at], fraction);
            }
        }

        private static void Anchors(string kind, out float left, out float top, out float right, out float bottom,
            out float lipX, out float lipY, out float slope)
        {
                float half, bow; bool muzzle;
                PortraitLip(kind, out lipX, out lipY, out half, out bow, out slope, out muzzle);
                if (!muzzle) half = Math.Max(half, 34);
                left = lipX - half - 7; right = lipX + half + 7;
                // Keep the nose and philtrum outside the layer. The original
                // muzzle/skin remains visible throughout the entire patch.
                top = lipY - Math.Abs(slope) * half - 6;
                bottom = lipY + Math.Abs(slope) * half + bow + 43;
        }
        private static void PortraitLip(string kind, out float x, out float y, out float half,
            out float bow, out float slope, out bool muzzle)
        {
            // Measured on each approved 1374 x 1145 portrait, not the nose.
            // Animal curves are the two lobes of the existing W-shaped mouth;
            // human curves follow their existing closed smile.
            muzzle = true;
            if (kind == "cat") { x = 664; y = 583.5f; half = 44.5f; bow = 13; slope = 17f / 89f; }
            else if (kind == "dog") { x = 683; y = 589.5f; half = 48; bow = 15; slope = 19f / 96f; }
            else if (kind == "rabbit") { x = 684.5f; y = 695; half = 31.5f; bow = 10; slope = 10f / 63f; }
            else if (kind == "bear") { x = 696; y = 566.5f; half = 37.5f; bow = 13; slope = 19f / 75f; }
            else if (kind == "boy") { x = 689; y = 620; half = 32; bow = 8.5f; slope = 10f / 64f; muzzle = false; }
            else if (kind == "girl") { x = 699.5f; y = 612; half = 29.5f; bow = 10; slope = 13f / 59f; muzzle = false; }
            else throw new ArgumentException("Unknown portrait kind.", "kind");
        }

        private void BuildApprovedPortrait(int[] original, string kind, RectangleF imageBounds)
        {
            int[] untouched = new int[Bounds.Width * Bounds.Height];
            for (int y = 0; y < Bounds.Height; y++)
                Array.Copy(original, (Bounds.Y + y) * width + Bounds.X, untouched, y * Bounds.Width, Bounds.Width);
            // Preserve every pixel of the original smile at rest.
            patches[0] = untouched;
            float x, yAnchor, half, bow, slope; bool muzzle;
            PortraitLip(kind, out x, out yAnchor, out half, out bow, out slope, out muzzle);
            float scaleX = imageBounds.Width / 1374f, scaleY = imageBounds.Height / 1145f;
            x = imageBounds.X + x * scaleX - Bounds.X;
            yAnchor = imageBounds.Y + yAnchor * scaleY - Bounds.Y;
            half *= scaleX; bow *= scaleY;
            if (!muzzle)
            {
                BuildHumanPortrait(untouched, x, yAnchor, half, bow, slope);
                return;
            }
            float muzzleRise = (kind == "cat" ? 6.5f : kind == "dog" ? 5f : kind == "rabbit" ? 5.5f : 8f) * scaleY;
            for (int pose = 1; pose < PoseCount; pose++)
                patches[pose] = DrawApprovedLip(untouched, x, yAnchor, half, bow, slope,
                    (float)pose / (PoseCount - 1), muzzle, muzzleRise);
        }

        private void BuildHumanPortrait(int[] untouched, float centerX, float centerY, float half, float bow, float slope)
        {
            int[] skin = RepairPortraitSmile(untouched, centerX, centerY, half, bow, slope);
            for (int pose = 1; pose < PoseCount; pose++)
            {
                float open = (float)pose / (PoseCount - 1);
                // Opening follows the angle of the resting smile.
                int[] speaking = DrawMouth(skin, centerX, centerY + 1.1f, slope, open,
                    Color.FromArgb(115, 67, 60), Color.FromArgb(139, 75, 71), Color.FromArgb(242, 169, 157));
                // Keep the approved closed portrait pixel-exact at silence.
                // Fade the original smile out only at very small openings so
                // speech never leaves a second lip line underneath the mouth.
                float blend = Math.Min(1, open / .125f);
                blend = blend * blend * (3 - 2 * blend);
                if (blend < 1)
                    for (int i = 0; i < speaking.Length; i++)
                        speaking[i] = Mix(untouched[i], speaking[i], blend);
                patches[pose] = speaking;
            }
        }

        private int[] RepairPortraitSmile(int[] original, float centerX, float centerY, float half, float bow, float slope)
        {
            int[] repaired = (int[])original.Clone();
            float angle = (float)Math.Atan(slope), cosine = (float)Math.Cos(angle), sine = (float)Math.Sin(angle);
            for (int y = 0, i = 0; y < Bounds.Height; y++) for (int x = 0; x < Bounds.Width; x++, i++)
            {
                float dx = x + .5f - centerX, dy = y + .5f - centerY;
                float u = dx * cosine + dy * sine, v = -dx * sine + dy * cosine;
                float clamped = Math.Max(-half, Math.Min(half, u));
                float curve = bow * (1 - clamped * clamped / (half * half));
                float distance = (float)Math.Sqrt((u - clamped) * (u - clamped) + (v - curve) * (v - curve));
                float mask = Math.Max(0, Math.Min(1, (1.65f - distance) / .75f));
                if (mask <= 0) continue;
                // Sample only nearby skin above/below the old smile. The
                // larger animation bounds may reach a collar or chin, which
                // must never be used as a facial repair colour.
                float above = curve - 2.5f, below = curve + 2.5f;
                int upper = SamplePatch(original, centerX + clamped * cosine - above * sine,
                    centerY + clamped * sine + above * cosine);
                int lower = SamplePatch(original, centerX + clamped * cosine - below * sine,
                    centerY + clamped * sine + below * cosine);
                int skin = Mix(upper, lower, Math.Max(0, Math.Min(1, (v - above) / 5)));
                repaired[i] = Mix(original[i], skin, mask);
            }
            return repaired;
        }

        private int SamplePatch(int[] pixels, float x, float y)
        {
            x = Math.Max(0, Math.Min(Bounds.Width - 1, x - .5f));
            y = Math.Max(0, Math.Min(Bounds.Height - 1, y - .5f));
            int left = (int)x, top = (int)y;
            int right = Math.Min(Bounds.Width - 1, left + 1), bottom = Math.Min(Bounds.Height - 1, top + 1);
            return Mix(Mix(pixels[top * Bounds.Width + left], pixels[top * Bounds.Width + right], x - left),
                Mix(pixels[bottom * Bounds.Width + left], pixels[bottom * Bounds.Width + right], x - left), y - top);
        }

        private int[] DrawApprovedLip(int[] original, float centerX, float centerY, float half,
            float bow, float slope, float open, bool muzzle, float muzzleRise)
        {
            int w = Bounds.Width, h = Bounds.Height;
            open = (float)Math.Pow(open, .85);
            using (Bitmap lips = new Bitmap(w * Supersample, h * Supersample, PixelFormat.Format32bppPArgb))
            using (Graphics graphics = Graphics.FromImage(lips))
            using (GraphicsPath path = new GraphicsPath())
            {
                graphics.Clear(Color.Transparent);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.ScaleTransform(Supersample, Supersample);
                graphics.TranslateTransform(centerX, centerY);
                graphics.RotateTransform((float)(Math.Atan(slope) * 180 / Math.PI));
                const int segments = 32;
                PointF[] upper = new PointF[segments + 1], lower = new PointF[segments + 1];
                for (int n = 0; n <= segments; n++)
                {
                    float t = n / (float)segments;
                    float lobed = muzzle ? (t < .5f ? t * 2 : (t - .5f) * 2) : t;
                    float top = bow * 4 * lobed * (1 - lobed);
                    if (muzzle) top -= muzzleRise * (1 - Math.Abs(2 * t - 1));
                    float arc = (float)Math.Sin(Math.PI * t);
                    float bottom = muzzle
                        ? top + Math.Max(0, (MaximumOpeningPixels - muzzleRise) * arc - top) * open
                        : top + MaximumOpeningPixels * open * arc;
                    upper[n] = new PointF((2 * t - 1) * half, top);
                    lower[segments - n] = new PointF((2 * t - 1) * half, bottom);
                }
                path.AddLines(upper); path.AddLines(lower); path.CloseFigure();
                using (LinearGradientBrush fill = new LinearGradientBrush(new PointF(0, muzzle ? -muzzleRise : 0),
                    new PointF(0, muzzle ? Math.Max(.5f, MaximumOpeningPixels * open - muzzleRise)
                        : Math.Max(3, bow + MaximumOpeningPixels * open)),
                    Color.FromArgb(126, 66, 63), Color.FromArgb(243, 164, 151)))
                    graphics.FillPath(fill, path);
                using (Pen outline = new Pen(Color.FromArgb(120, 65, 56), .55f))
                {
                    outline.LineJoin = LineJoin.Round;
                    graphics.DrawPath(outline, path);
                }
                // Composite only drawn lip pixels. No flat-colour rectangular
                // skin patch can erase muzzle fur, glasses, blush or a nose.
                return CompositeLip(lips, original, w, h);
            }
        }

        private static int[] CompositeLip(Bitmap lips, int[] original, int w, int h)
        {
            int[] layer = new int[w * h * Supersample * Supersample];
            BitmapData data = lips.LockBits(new Rectangle(0, 0, lips.Width, lips.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { Marshal.Copy(data.Scan0, layer, 0, layer.Length); }
            finally { lips.UnlockBits(data); }
            int[] result = (int[])original.Clone();
            for (int y = 0, i = 0; y < h; y++) for (int x = 0; x < w; x++, i++)
            {
                int a = 0, r = 0, g = 0, b = 0;
                for (int sy = 0; sy < Supersample; sy++) for (int sx = 0; sx < Supersample; sx++)
                {
                    int value = layer[(y * Supersample + sy) * w * Supersample + x * Supersample + sx];
                    a += (value >> 24) & 255; r += (value >> 16) & 255; g += (value >> 8) & 255; b += value & 255;
                }
                const int samples = Supersample * Supersample;
                a = (a + samples / 2) / samples;
                if (a == 0) continue;
                r = (r + samples / 2) / samples; g = (g + samples / 2) / samples; b = (b + samples / 2) / samples;
                int background = original[i], inverse = 255 - a;
                int finalA = a + (((background >> 24) & 255) * inverse + 127) / 255;
                int finalR = r + (((background >> 16) & 255) * inverse + 127) / 255;
                int finalG = g + (((background >> 8) & 255) * inverse + 127) / 255;
                int finalB = b + ((background & 255) * inverse + 127) / 255;
                result[i] = finalA << 24 | finalR << 16 | finalG << 8 | finalB;
            }
            return result;
        }

        private int[] DrawMouth(int[] skin, float centerX, float centerY, float slope, float open,
            Color outline, Color inner, Color lower)
        {
            int w = Bounds.Width, h = Bounds.Height;
            // Ordinary speech peaks below one. Bring that useful range into
            // view while retaining the exact quiet lip at zero and a hard cap.
            open = (float)Math.Pow(open, .85);
            using (Bitmap lips = new Bitmap(w * Supersample, h * Supersample, PixelFormat.Format32bppPArgb))
            using (Graphics graphics = Graphics.FromImage(lips))
            {
                graphics.Clear(Color.Transparent);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.ScaleTransform(Supersample, Supersample);
                graphics.TranslateTransform(centerX, centerY);
                graphics.RotateTransform((float)(Math.Atan(slope) * 180 / Math.PI));
                float half = 6.25f + .95f * open;
                float upperBow = 1.05f + (.20f - 1.05f) * open;
                float lowerBow = upperBow + MaximumOpeningPixels / .75f * open;
                using (GraphicsPath mouth = new GraphicsPath())
                using (Pen lip = new Pen(outline, .62f))
                {
                    lip.StartCap = lip.EndCap = LineCap.Round;
                    mouth.AddBezier(-half, 0, -.35f * half, upperBow, .4f * half, upperBow, half, 0);
                    if (open > 0)
                    {
                        mouth.AddBezier(half, 0, (.4f + .25f * open) * half, lowerBow,
                            (-.35f - .25f * open) * half, lowerBow, -half, 0);
                        mouth.CloseFigure();
                        using (LinearGradientBrush fill = new LinearGradientBrush(new PointF(0, 0),
                            new PointF(0, Math.Max(4.5f, .5f + MaximumOpeningPixels * open)), inner, lower))
                            graphics.FillPath(fill, mouth);
                    }
                    graphics.DrawPath(lip, mouth);
                }
                int[] layer = new int[w * h * Supersample * Supersample];
                BitmapData data = lips.LockBits(new Rectangle(0, 0, lips.Width, lips.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try { Marshal.Copy(data.Scan0, layer, 0, layer.Length); }
                finally { lips.UnlockBits(data); }
                int[] result = (int[])skin.Clone();
                for (int y = 0, i = 0; y < h; y++) for (int x = 0; x < w; x++, i++)
                {
                    int a = 0, r = 0, g = 0, b = 0;
                    for (int sy = 0; sy < Supersample; sy++) for (int sx = 0; sx < Supersample; sx++)
                    {
                        int value = layer[(y * Supersample + sy) * w * Supersample + x * Supersample + sx];
                        a += (value >> 24) & 255; r += (value >> 16) & 255; g += (value >> 8) & 255; b += value & 255;
                    }
                    const int samples = Supersample * Supersample;
                    a = (a + samples / 2) / samples;
                    if (a == 0) continue;
                    r = (r + samples / 2) / samples; g = (g + samples / 2) / samples; b = (b + samples / 2) / samples;
                    int background = skin[i], inverse = 255 - a;
                    int finalA = a + (((background >> 24) & 255) * inverse + 127) / 255;
                    int finalR = r + (((background >> 16) & 255) * inverse + 127) / 255;
                    int finalG = g + (((background >> 8) & 255) * inverse + 127) / 255;
                    int finalB = b + ((background & 255) * inverse + 127) / 255;
                    result[i] = finalA << 24 | finalR << 16 | finalG << 8 | finalB;
                }
                return result;
            }
        }

        private static int Mix(int first, int second, float amount)
        {
            int value = 0;
            for (int channel = 0; channel <= 24; channel += 8)
            {
                float a = (first >> channel) & 255, b = (second >> channel) & 255;
                value |= (int)(a + (b - a) * amount + .5f) << channel;
            }
            return value;
        }
    }
}
