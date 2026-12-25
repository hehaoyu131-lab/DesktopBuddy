using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DesktopBuddy
{
    // Local-only import. All operations work on a decoded copy (at most 1024 px per side).
    public static class SpriteImport
    {
        public static Bitmap Open(string path)
        {
            byte[] data = CharacterImageIO.ReadLimitedFile(path, 12 * 1024 * 1024);
            try { return CharacterImageIO.DecodeAndResize(data, 1024, true); }
            finally { Array.Clear(data, 0, data.Length); }
        }

        static int[] Read(Bitmap image)
        {
            int[] pixels = new int[image.Width * image.Height];
            Copy(image, pixels, false);
            return pixels;
        }

        static void Copy(Bitmap image, int[] pixels, bool writing)
        {
            int w = image.Width, h = image.Height;
            BitmapData bits = image.LockBits(new Rectangle(0, 0, w, h),
                writing ? ImageLockMode.WriteOnly : ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < h; y++)
                {
                    IntPtr line = IntPtr.Add(bits.Scan0, y * bits.Stride);
                    if (writing) Marshal.Copy(pixels, y * w, line, w);
                    else Marshal.Copy(line, pixels, y * w, w);
                }
            }
            finally { image.UnlockBits(bits); }
        }

        static int Distance(int a, int b)
        {
            return Math.Max(Math.Abs((a & 255) - (b & 255)),
                Math.Max(Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)),
                         Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255))));
        }

        // Only erase pixels connected to a seed. A white eye behind a dark outline stays white.
        public static bool RemoveBackground(Bitmap image, int tolerance, Point? seed)
        {
            int w = image.Width, h = image.Height;
            int[] p = Read(image);
            int reference = 0;
            bool auto = !seed.HasValue;
            if (auto)
            {
                int clear = 0;
                foreach (int c in p) if ((uint)c >> 24 < 32) clear++;
                if (clear > p.Length / 100) return false;
                int[] corners = { p[0], p[w-1], p[(h-1)*w], p[p.Length-1] };
                int best = 0;
                foreach (int c in corners)
                {
                    if ((uint)c >> 24 < 245) continue;
                    int count = 0;
                    foreach (int other in corners) if (Distance(c, other) <= 18) count++;
                    if (count > best) { best = count; reference = c; }
                }
                if (best < 3) return false;
            }
            else
            {
                Point at = seed.Value;
                if (at.X < 0 || at.Y < 0 || at.X >= w || at.Y >= h) return false;
                reference = p[at.Y*w+at.X];
                if ((uint)reference >> 24 < 16) return false;
            }
            tolerance = Math.Max(3, Math.Min(110, tolerance));
            var queue = new int[p.Length];
            var seen = new bool[p.Length];
            int end = 0;
            Action<int> offer = delegate(int index)
            {
                if (seen[index]) return;
                seen[index] = true;
                if ((uint)p[index] >> 24 < 8) return;
                int delta = Distance(p[index], reference);
                if (delta <= tolerance) queue[end++] = index;
                else if (delta < tolerance + 12)
                {
                    // Soften the connected matte edge only, leaving enclosed details alone.
                    int alpha = (int)((uint)p[index] >> 24) * (delta - tolerance) / 12;
                    p[index] = (p[index] & 0xffffff) | (alpha << 24);
                }
            };
            if (auto)
            {
                for (int x = 0; x < w; x++) { offer(x); offer((h-1)*w+x); }
                for (int y = 1; y < h-1; y++) { offer(y*w); offer(y*w+w-1); }
            }
            else offer(seed.Value.Y*w+seed.Value.X);
            for (int pos = 0; pos < end; pos++)
            {
                int i = queue[pos];
                p[i] = 0;
                if (i % w > 0) offer(i-1);
                if (i % w < w-1) offer(i+1);
                if (i >= w) offer(i-w);
                if (i < p.Length-w) offer(i+w);
            }
            if (end == 0 || (auto && (end < p.Length/40 || end > p.Length*.985))) return false;
            Copy(image, p, true);
            return true;
        }

        public static Bitmap Fit(Bitmap image)
        {
            int w = image.Width, h = image.Height;
            int[] p = Read(image);
            int left = w, top = h, right = -1, bottom = -1, clear = 0, visible = 0;
            for (int i = 0; i < p.Length; i++)
            {
                uint a = (uint)p[i] >> 24;
                if (a < 32) clear++;
                if (a < 48) continue;
                int x = i % w, y = i / w;
                if (a > 100) visible++;
                left = Math.Min(left,x); top = Math.Min(top,y);
                right = Math.Max(right,x); bottom = Math.Max(bottom,y);
            }
            if (visible < 100 || right-left < 12 || bottom-top < 12)
                throw new InvalidOperationException("找不到完整的角色。请撤销上一步，或换一张更大的图。");
            if (clear < p.Length/100)
                throw new InvalidOperationException("背景比较复杂。用「点去底色」点一下背景，或用橡皮擦清理边缘。");
            int pad = Math.Max(2, Math.Max(right-left, bottom-top)/50);
            int width = Math.Max(32, right-left+1+pad*2), height = Math.Max(32, bottom-top+1+pad*2);
            double ratio = Math.Min(1, 1024d/Math.Max(width,height));
            var output = new Bitmap(Math.Max(32,(int)Math.Round(width*ratio)), Math.Max(32,(int)Math.Round(height*ratio)), PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(output))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                var target = new RectangleF((output.Width-(right-left+1)*(float)ratio)/2,
                    (output.Height-(bottom-top+1)*(float)ratio)/2, (right-left+1)*(float)ratio, (bottom-top+1)*(float)ratio);
                g.DrawImage(image, target, new RectangleF(left,top,right-left+1,bottom-top+1),GraphicsUnit.Pixel);
            }
            try
            {
                CharacterImageIO.CheckTransparency(output);
                return output;
            }
            catch { output.Dispose(); throw; }
        }

        public static string SuggestColour(Bitmap image, bool sleeve)
        {
            int[] counts = new int[512], r = new int[512], g = new int[512], b = new int[512];
            int best = 0, step = Math.Max(1, Math.Min(image.Width,image.Height)/90);
            for (int y=(int)(image.Height*(sleeve ? .74 : .42)); y<image.Height*(sleeve ? .95 : .72); y+=step)
            for (int x=image.Width/4; x<3*image.Width/4; x+=step)
            {
                Color c=image.GetPixel(x,y);
                if (c.A<205 || c.R+c.G+c.B<120) continue;
                if (!sleeve && (c.R<144 || c.R<c.G || c.G<c.B-12 || c.B<75 || c.R-c.B<15)) continue;
                int i=(c.R>>5)*64+(c.G>>5)*8+(c.B>>5);
                counts[i]++; r[i]+=c.R; g[i]+=c.G; b[i]+=c.B;
                if (counts[i]>counts[best]) best=i;
            }
            int n=counts[best];
            if (n<3) return sleeve ? "#96B8C5" : "#F7D5BF";
            return String.Format("#{0:X2}{1:X2}{2:X2}",r[best]/n,g[best]/n,b[best]/n);
        }
    }
}
