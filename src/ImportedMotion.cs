using System;
using System.Drawing;

namespace DesktopBuddy
{
    // Landmark pairs are fractions of the trimmed PNG, independent of desktop DPI and window size.
    public static class ImportedMotion
    {
        public static bool Valid(float[] points)
        {
            if (points == null || (points.Length != 6 && points.Length != 10)) return false;
            foreach (float t in points) if (!(t >= 0 && t <= 1)) return false;
            if (points[2]-points[0] < .055f || Math.Abs(points[1]-points[3]) > .28f) return false;
            if (points[5] <= (points[1]+points[3])*.5f+.015f) return false;
            return points.Length == 6 || (Math.Abs(points[6]-points[8]) > .06f &&
                Math.Min(points[7],points[9]) > (points[1]+points[3])*.5f);
        }

        internal static bool Desk(CharacterDefinition c) { return c.Landmarks != null && c.Landmarks.Length == 10; }

        public static RectangleF DisplayBounds(CharacterDefinition c, int width, int height)
        {
            bool scene = Desk(c);
            float scale = (scene ? Math.Min(348f / width, 308f / height) :
                Math.Min(204f / width, 214f / height)) * Math.Max(.6f, Math.Min(1.4f, c.ImageScale));
            float w = width*scale, h = height*scale;
            return new RectangleF(180-w/2+c.ImageOffsetX, (scene ? (320-h)/2 : 234-h)+c.ImageOffsetY, w, h);
        }

        internal static PointF At(RectangleF area, float[] marks, int pair)
        {
            return new PointF(area.X+area.Width*marks[2*pair],area.Y+area.Height*marks[2*pair+1]);
        }

        internal static PointF Eyes(CharacterDefinition c)
        {
            RectangleF rect=DisplayBounds(c,c.SpriteSize.Width,c.SpriteSize.Height);
            PointF left=At(rect,c.Landmarks,0), right=At(rect,c.Landmarks,1);
            return new PointF((left.X+right.X)/2,(left.Y+right.Y)/2);
        }
    }

    public sealed partial class CharacterRenderer
    {
        private IllustratedModel imported;
        private Image importedSource;
        private float[] importedPoints;
        private RectangleF importedBounds;

        private void DrawImport(Graphics graphics, CharacterDefinition c, MotionSnapshot motion, float amplitude, Image preview)
        {
            Image image = preview ?? GetImage(c.ImagePath);
            if (image == null) return;
            RectangleF rect=ImportedMotion.DisplayBounds(c,image.Width,image.Height);
            if (amplitude<=0)
            {
                graphics.DrawImage(image,rect);
                return;
            }
            if (imported == null || image != importedSource || importedPoints != c.Landmarks || rect!=importedBounds)
            {
                if (imported != null) { imported.Dispose(); imported = null; }
                imported=new IllustratedModel(image, "custom", c, rect);
                importedSource=image;
                importedPoints=c.Landmarks;
                importedBounds=rect;
            }
            DrawLayer(graphics, imported.Frame(motion, amplitude));
        }
    }
}
