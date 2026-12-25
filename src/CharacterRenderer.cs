using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace DesktopBuddy
{
    // All built-in characters share the same live pose rig, not separate animations.
    // Coordinates are in a 360 x 320 logical canvas and never contain input data.
    public sealed partial class CharacterRenderer : IDisposable
    {
        private static readonly Color Ink = Color.FromArgb(81, 65, 64);
        private readonly Dictionary<string, Image> images = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<string> imageOrder = new Queue<string>();
        private readonly Dictionary<string, CharacterLayers> characterLayers = new Dictionary<string, CharacterLayers>();
        private readonly Queue<string> layerOrder = new Queue<string>();
        private Bitmap backgroundLayer, deskLayer;
        private bool disposed;

        private sealed class CharacterLayers : IDisposable
        {
            public Bitmap Body, OpenHead, BlinkHead;
            public void Dispose()
            {
                if (Body != null) Body.Dispose();
                if (OpenHead != null) OpenHead.Dispose();
                if (BlinkHead != null) BlinkHead.Dispose();
            }
        }

        public void Render(Graphics g, CharacterDefinition c, MotionSnapshot m, float amplitude)
        {
            Render(g, c, m, amplitude, null);
        }

        // The studio can preview an in-memory image without persisting an unapproved photo.
        // Ownership stays with the caller; previewImage is never cached or disposed here.
        public void Render(Graphics g, CharacterDefinition c, MotionSnapshot m, float amplitude, Image previewImage)
        {
            if (disposed || g == null || c == null) return;
            if (m == null) m = new MotionSnapshot();
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.InterpolationMode = InterpolationMode.Bilinear;
            float amp = Math.Max(0, Math.Min(1.8f, amplitude));
            float breathe = m.Breath * 1.15f * amp;
            string kind = (c.Kind ?? "cat").ToLowerInvariant();
            if (DrawIllustratedCharacter(g, kind, m, amp))
            {
                g.Restore(state);
                return;
            }
            bool rigged = kind=="custom" && ImportedMotion.Valid(c.Landmarks);
            if (rigged && ImportedMotion.Desk(c))
            {
                DrawImport(g,c,m,amp,previewImage);
                g.Restore(state);
                return;
            }
            Color fur, hand, shirt;
            Palette(kind, c, out fur, out hand, out shirt);

            EnsureSharedLayers();
            CharacterLayers layers = GetLayers(kind, fur, shirt);
            DrawLayer(g, backgroundLayer);
            GraphicsState bodyState = g.Save();
            g.TranslateTransform(0, breathe);
            DrawLayer(g, layers.Body);
            g.Restore(bodyState);
            if (rigged) DrawImport(g,c,m,amp,previewImage);
            else if (kind == "custom") DrawCustom(g, c, breathe, previewImage);
            else
            {
                GraphicsState headState = g.Save();
                g.TranslateTransform(180, 143 + breathe);
                g.RotateTransform(Clamp(m.MouseX, -1, 1) * m.MouseBlend * 1.6f * amp);
                g.TranslateTransform(-180, -143);
                DrawLayer(g, m.Blink ? layers.BlinkHead : layers.OpenHead);
                g.Restore(headState);
            }
            DrawLayer(g, deskLayer);
            DrawActiveKeys(g, m, amp);
            float mouseX = 281 + Clamp(m.MouseX, -1, 1) * 5 * amp;
            float mouseY = 249 + Clamp(m.MouseY, -1, 1) * 3 * amp;
            DrawMouse(g, m, mouseX, mouseY, amp);
            DrawArms(g, kind, hand, shirt, m, amp, breathe, mouseX, mouseY);
            if (m.Paused) DrawPause(g);
            g.Restore(state);
        }

        // Static vectors are rasterized once. Only the arms,
        // pointer and key feedback need to be redrawn during input bursts.
        private static Bitmap MakeLayer(Action<Graphics> draw)
        {
            Bitmap layer = new Bitmap(360, 320, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(layer))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                draw(g);
            }
            return layer;
        }

        private static void DrawLayer(Graphics g, Bitmap layer)
        {
            g.DrawImage(layer, new RectangleF(0, 0, 360, 320), new RectangleF(0, 0, layer.Width, layer.Height), GraphicsUnit.Pixel);
        }

        private void EnsureSharedLayers()
        {
            if (backgroundLayer == null) backgroundLayer = MakeLayer(delegate(Graphics g)
            {
                Ellipse(g, Color.FromArgb(10, 56, 45, 56), null, 21, 286, 318, 18);
                Ellipse(g, Color.FromArgb(15, 56, 45, 56), null, 41, 289, 278, 11);
                DrawChair(g, Color.Empty);
            });
            if (deskLayer == null) deskLayer = MakeLayer(delegate(Graphics g)
            {
                DrawDesk(g); DrawKeyboard(g, new MotionSnapshot(), 1);
            });
        }

        private CharacterLayers GetLayers(string kind, Color fur, Color shirt)
        {
            string key = kind + ":" + fur.ToArgb() + ":" + shirt.ToArgb();
            CharacterLayers layers;
            if (characterLayers.TryGetValue(key, out layers)) return layers;
            layers = new CharacterLayers();
            layers.Body = MakeLayer(delegate(Graphics g) { DrawBody(g, kind, fur, shirt, 0); });
            if (kind != "custom")
            {
                layers.OpenHead = MakeLayer(delegate(Graphics g) { DrawHead(g, kind, fur, new MotionSnapshot(), 1, 0); });
                layers.BlinkHead = MakeLayer(delegate(Graphics g) { DrawHead(g, kind, fur, new MotionSnapshot { Blink = true }, 1, 0); });
            }
            characterLayers.Add(key, layers); layerOrder.Enqueue(key);
            while (layerOrder.Count > 8)
            {
                string old = layerOrder.Dequeue();
                characterLayers[old].Dispose(); characterLayers.Remove(old);
            }
            return layers;
        }

        private static void DrawActiveKeys(Graphics g, MotionSnapshot m, float amp)
        {
            if (amp < .01f) return;
            if (m.LeftTap > .2f) Rounded(g, Hex("#EDBB81"), Hex("#AEB0BD"), 115.32f, 238.7f, 11.94f, 5.4f, 1.4f, .75f);
            if (m.RightTap > .2f) Rounded(g, Hex("#EDBB81"), Hex("#AEB0BD"), 182.52f, 238.7f, 11.94f, 5.4f, 1.4f, .75f);
        }

        private static void Palette(string kind, CharacterDefinition c, out Color fur, out Color hand, out Color shirt)
        {
            fur = Hex("#FFD7A5"); hand = fur; shirt = Hex("#88C4B1");
            switch (kind)
            {
                case "dog": fur = Hex("#EFD1A4"); hand = fur; shirt = Hex("#A4C8E5"); break;
                case "rabbit": fur = Hex("#FCF2EB"); hand = fur; shirt = Hex("#E4AEBD"); break;
                case "bear": fur = Hex("#BE916E"); hand = fur; shirt = Hex("#D89589"); break;
                case "boy": fur = Hex("#F5D1B6"); hand = fur; shirt = Hex("#88BEB6"); break;
                case "girl": fur = Hex("#F7D4BF"); hand = fur; shirt = Hex("#B7ABD5"); break;
                case "custom": fur = Parse(c.HandColor, "#F7D5BF"); hand = fur; shirt = Parse(c.BodyColor, "#96B8C5"); break;
            }
        }

        private static void DrawChair(Graphics g, Color shirt)
        {
            Rounded(g, Hex("#DCE5E6"), Ink, 106, 166, 148, 93, 25, 2.8f);
            Rounded(g, Hex("#EDF2EF"), null, 114, 173, 132, 75, 20, 0);
            Line(g, Hex("#AAB9B9"), 6, 115, 254, 105, 284);
            Line(g, Hex("#AAB9B9"), 6, 245, 254, 255, 284);
        }

        private static void DrawBody(Graphics g, string kind, Color fur, Color shirt, float y)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(131, 175 + y, 137, 159 + y, 214, 159 + y, 229, 182 + y);
                p.AddBezier(229, 182 + y, 242, 202 + y, 240, 227, 244, 248);
                p.AddBezier(244, 248, 213, 267, 145, 266, 117, 248);
                p.AddBezier(117, 248, 121, 223, 115, 194 + y, 131, 175 + y);
                Shape(g, p, shirt, Ink, 3);
            }
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(121, 228, 151, 239, 211, 240, 240, 228);
                Stroke(g, p, Shade(shirt, -22), 2);
            }
            if (kind == "boy")
            {
                Curve(g, Shade(shirt, -35), 2.5f, new PointF(143, 179 + y), new PointF(155, 194 + y), new PointF(180, 198 + y), new PointF(211, 179 + y));
                Line(g, Hex("#FFF6E9"), 2.8f, 163, 193 + y, 162, 216 + y);
                Line(g, Hex("#FFF6E9"), 2.8f, 196, 193 + y, 197, 216 + y);
                Curve(g, Shade(shirt, -22), 2, new PointF(151, 224), new PointF(165, 215), new PointF(194, 215), new PointF(211, 224));
            }
            else if (kind == "girl")
            {
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddPolygon(new PointF[] { new PointF(145, 171 + y), new PointF(180, 192 + y), new PointF(215, 171 + y), new PointF(203, 203 + y), new PointF(180, 190 + y), new PointF(156, 203 + y) });
                    Shape(g, p, Hex("#FFF6EA"), Ink, 2);
                }
                Ellipse(g, Hex("#E8BD80"), Ink, 176, 207 + y, 8, 8, 1.5f);
                Ellipse(g, Hex("#E8BD80"), Ink, 176, 224 + y, 8, 8, 1.5f);
            }
            else if (kind == "bear")
            {
                Rounded(g, Shade(shirt, -25), Ink, 145, 175 + y, 13, 56, 5, 1.8f);
                Rounded(g, Shade(shirt, -25), Ink, 202, 175 + y, 13, 56, 5, 1.8f);
                Rounded(g, Hex("#EAB8A1"), Ink, 151, 207 + y, 59, 33, 9, 1.8f);
                Ellipse(g, Hex("#F5D992"), null, 148, 201 + y, 6, 6);
                Ellipse(g, Hex("#F5D992"), null, 206, 201 + y, 6, 6);
                Heart(g, Hex("#BC7B70"), 175, 216 + y, 11);
            }
            else if (kind == "cat")
            {
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddPolygon(new PointF[] { new PointF(139, 175 + y), new PointF(220, 175 + y), new PointF(182, 216 + y) });
                    Shape(g, p, Hex("#FDF2D6"), Ink, 2);
                }
                Ellipse(g, Hex("#E9C96F"), Ink, 175, 197 + y, 14, 14, 1.5f);
                Line(g, Hex("#AC884C"), 1.5f, 182, 204 + y, 182, 209 + y);
            }
            else if (kind == "rabbit")
            {
                Bow(g, 180, 187 + y, Hex("#B886A0"), 1);
                Ellipse(g, Hex("#FFF5EE"), null, 176, 214 + y, 7, 7);
                Ellipse(g, Hex("#FFF5EE"), null, 176, 231 + y, 7, 7);
            }
            else if (kind == "dog")
            {
                Rounded(g, Hex("#DCEAF0"), null, 143, 204 + y, 76, 33, 12, 0);
                // Tiny bone motif.
                Line(g, Hex("#90AFCC"), 9, 167, 220 + y, 193, 220 + y);
                Ellipse(g, Hex("#90AFCC"), null, 160, 211 + y, 11, 11);
                Ellipse(g, Hex("#90AFCC"), null, 160, 220 + y, 11, 11);
                Ellipse(g, Hex("#90AFCC"), null, 189, 211 + y, 11, 11);
                Ellipse(g, Hex("#90AFCC"), null, 189, 220 + y, 11, 11);
            }
        }

        private static void DrawHead(Graphics g, string kind, Color fur, MotionSnapshot m, float amp, float breathe)
        {
            GraphicsState state = g.Save();
            float tilt = Clamp(m.MouseX, -1, 1) * m.MouseBlend * 1.6f * amp;
            g.TranslateTransform(180, 143 + breathe);
            g.RotateTransform(tilt);
            g.TranslateTransform(-180, -143);
            if (kind == "rabbit")
            {
                Ear(g, fur, Hex("#EABDC6"), new PointF(139, 94), new PointF(112, 11), new PointF(155, 8), new PointF(163, 93));
                Ear(g, fur, Hex("#EABDC6"), new PointF(194, 91), new PointF(195, 6), new PointF(241, 20), new PointF(220, 105));
            }
            else if (kind == "bear")
            {
                Ellipse(g, fur, Ink, 107, 57, 45, 46, 3);
                Ellipse(g, Hex("#D9B192"), null, 118, 67, 24, 25);
                Ellipse(g, fur, Ink, 208, 57, 45, 46, 3);
                Ellipse(g, Hex("#D9B192"), null, 219, 67, 24, 25);
            }
            else if (kind == "cat")
            {
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddBezier(107, 113, 105, 92, 111, 49, 119, 46);
                    p.AddBezier(119, 46, 130, 45, 157, 75, 159, 89);
                    p.CloseFigure(); Shape(g, p, fur, Ink, 3);
                }
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddBezier(204, 84, 216, 61, 238, 42, 246, 47);
                    p.AddBezier(246, 47, 253, 54, 254, 91, 248, 114);
                    p.CloseFigure(); Shape(g, p, fur, Ink, 3);
                }
                Triangle(g, Hex("#EBA79C"), new PointF(116, 84), new PointF(121, 57), new PointF(143, 82));
                Triangle(g, Hex("#EBA79C"), new PointF(220, 81), new PointF(242, 57), new PointF(245, 90));
            }
            else if (kind == "girl")
            {
                Ellipse(g, Hex("#A06955"), Ink, 104, 55, 153, 146, 3);
                Ellipse(g, Hex("#A06955"), Ink, 88, 142, 49, 62, 3);
                Ellipse(g, Hex("#A06955"), Ink, 225, 142, 49, 62, 3);
                Curve(g, Hex("#BF8A6B"), 3, new PointF(98, 154), new PointF(105, 164), new PointF(102, 181), new PointF(114, 190));
                Curve(g, Hex("#BF8A6B"), 3, new PointF(256, 155), new PointF(248, 166), new PointF(258, 180), new PointF(247, 192));
                Bow(g, 113, 151, Hex("#D9BDDC"), .6f);
                Bow(g, 249, 151, Hex("#D9BDDC"), .6f);
            }
            else if (kind == "boy")
            {
                Ellipse(g, Hex("#576273"), Ink, 105, 58, 151, 137, 3);
            }
            if (kind == "boy" || kind == "girl")
            {
                Ellipse(g, fur, Ink, 103, 119, 26, 31, 2.5f);
                Ellipse(g, fur, Ink, 232, 119, 26, 31, 2.5f);
            }
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(111, 119, 111, 80, 133, 67, 179, 67);
                p.AddBezier(179, 67, 225, 67, 250, 82, 251, 119);
                p.AddBezier(251, 119, 255, 160, 232, 187, 181, 189);
                p.AddBezier(181, 189, 132, 189, 106, 166, 111, 119);
                Shape(g, p, fur, Ink, 3);
            }
            // Subtle warm lower face, painted as large soft inset shapes.
            if (kind == "cat")
            {
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddBezier(123, 149, 139, 139, 159, 143, 180, 132);
                    p.AddBezier(180, 132, 202, 144, 220, 140, 239, 150);
                    p.AddBezier(239, 150, 234, 175, 209, 186, 181, 186);
                    p.AddBezier(181, 186, 151, 186, 129, 175, 123, 149);
                    Shape(g, p, Hex("#FFF4DF"), null, 0);
                }
                Triangle(g, Hex("#D9A875"), new PointF(162, 73), new PointF(171, 72), new PointF(169, 98));
                Triangle(g, Hex("#D9A875"), new PointF(178, 71), new PointF(188, 72), new PointF(183, 102));
                Triangle(g, Hex("#D9A875"), new PointF(195, 72), new PointF(204, 75), new PointF(198, 96));
            }
            else if (kind == "dog")
            {
                Ellipse(g, Hex("#CE9F74"), null, 119, 104, 43, 47);
                Ellipse(g, Hex("#FFF0D5"), null, 147, 140, 68, 36);
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddBezier(119, 81, 100, 78, 89, 112, 90, 149);
                    p.AddBezier(90, 149, 90, 174, 112, 181, 120, 156);
                    p.AddBezier(120, 156, 128, 135, 134, 85, 119, 81);
                    Shape(g, p, Hex("#A7795C"), Ink, 3);
                }
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddBezier(241, 81, 260, 78, 271, 112, 270, 149);
                    p.AddBezier(270, 149, 270, 174, 248, 181, 240, 156);
                    p.AddBezier(240, 156, 232, 135, 226, 85, 241, 81);
                    Shape(g, p, Hex("#A7795C"), Ink, 3);
                }
                Curve(g, Hex("#BE9171"), 4, new PointF(108, 99), new PointF(100, 117), new PointF(99, 141), new PointF(102, 153));
                Curve(g, Hex("#BE9171"), 4, new PointF(252, 99), new PointF(260, 117), new PointF(261, 141), new PointF(258, 153));
                Curve(g, Ink, 2.2f, new PointF(165, 78), new PointF(172, 71), new PointF(179, 69), new PointF(181, 73));
            }
            else if (kind == "bear") Ellipse(g, Hex("#EBD0AB"), null, 147, 133, 66, 46);
            else if (kind == "boy") DrawBoyHair(g);
            else if (kind == "girl") DrawGirlHair(g);

            float glance = Clamp(m.MouseX, -1, 1) * m.MouseBlend * 2 * amp;
            float gazeY = m.LeftTap > .1f || m.RightTap > .1f ? 1.3f : 0;
            Color blush = kind == "bear" ? Hex("#D69D89") : Hex("#ECB1A5");
            Ellipse(g, blush, null, 126, 145, 23, 11);
            Ellipse(g, blush, null, 211, 145, 23, 11);
            Eye(g, 148, 130, m.Blink, glance, gazeY);
            Eye(g, 213, 130, m.Blink, glance, gazeY);
            if (kind == "boy")
            {
                Ellipse(g, null, Hex("#6F696B"), 128, 114, 41, 34, 2.6f);
                Ellipse(g, null, Hex("#6F696B"), 193, 114, 41, 34, 2.6f);
                Curve(g, Hex("#6F696B"), 2.5f, new PointF(169, 128), new PointF(176, 125), new PointF(186, 125), new PointF(193, 128));
                Line(g, Hex("#6F696B"), 2, 119, 121, 129, 124);
                Line(g, Hex("#6F696B"), 2, 234, 124, 242, 121);
                Line(g, Color.FromArgb(145, 255, 255, 255), 2, 135, 122, 140, 118);
                Line(g, Color.FromArgb(145, 255, 255, 255), 2, 200, 122, 205, 118);
            }
            if (kind == "cat" || kind == "rabbit")
            {
                Triangle(g, Hex("#BE897F"), new PointF(175, 148), new PointF(186, 148), new PointF(180.5f, 154));
                Curve(g, Ink, 2.1f, new PointF(167, 157), new PointF(171, 163), new PointF(178, 162), new PointF(180, 156));
                Curve(g, Ink, 2.1f, new PointF(180, 156), new PointF(183, 163), new PointF(190, 163), new PointF(194, 157));
                if (kind == "cat")
                {
                    Line(g, Hex("#BA9275"), 1.5f, 132, 154, 111, 150);
                    Line(g, Hex("#BA9275"), 1.5f, 132, 160, 112, 163);
                    Line(g, Hex("#BA9275"), 1.5f, 228, 154, 249, 150);
                    Line(g, Hex("#BA9275"), 1.5f, 228, 160, 248, 163);
                }
            }
            else if (kind == "bear" || kind == "dog")
            {
                Rounded(g, Ink, null, 172, 143, 17, 10, 5, 0);
                Ellipse(g, Color.FromArgb(95, 255, 255, 255), null, 175, 145, 6, 2.5f);
                Line(g, Ink, 2, 180, 151, 180, 158);
                Curve(g, Ink, 2, new PointF(169, 158), new PointF(173, 164), new PointF(179, 163), new PointF(180, 158));
                Curve(g, Ink, 2, new PointF(180, 158), new PointF(183, 164), new PointF(189, 164), new PointF(192, 158));
            }
            else
            {
                Curve(g, Hex("#C59283"), 1.7f, new PointF(178, 146), new PointF(177, 150), new PointF(180, 152), new PointF(183, 149));
                Curve(g, Ink, 2.2f, new PointF(172, 160), new PointF(177, 165), new PointF(185, 165), new PointF(190, 159));
            }
            g.Restore(state);
        }

        private static void DrawBoyHair(Graphics g)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(113, 125, 101, 109, 105, 94, 105, 88);
                p.AddLine(105, 88, 99, 90);
                p.AddBezier(99, 90, 103, 73, 115, 68, 126, 65);
                p.AddLine(126, 65, 117, 60);
                p.AddBezier(117, 60, 135, 51, 151, 58, 157, 59);
                p.AddBezier(157, 59, 169, 41, 192, 45, 202, 52);
                p.AddLine(202, 52, 192, 57);
                p.AddBezier(192, 57, 232, 55, 253, 76, 250, 115);
                p.AddLine(250, 115, 242, 135);
                p.AddBezier(242, 135, 242, 112, 231, 103, 222, 94);
                p.AddBezier(222, 94, 204, 109, 188, 104, 180, 107);
                p.AddLine(180, 107, 189, 90);
                p.AddBezier(189, 90, 166, 113, 144, 116, 132, 117);
                p.AddLine(132, 117, 140, 102);
                p.AddBezier(140, 102, 127, 108, 120, 113, 113, 125);
                Shape(g, p, Hex("#576273"), Ink, 3);
            }
            Curve(g, Hex("#798493"), 4, new PointF(130, 80), new PointF(145, 70), new PointF(169, 76), new PointF(180, 68));
            Curve(g, Hex("#798493"), 3, new PointF(201, 73), new PointF(214, 71), new PointF(231, 78), new PointF(235, 91));
        }

        private static void DrawGirlHair(Graphics g)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(112, 132, 102, 87, 117, 56, 175, 55);
                p.AddBezier(175, 55, 225, 48, 257, 79, 247, 134);
                p.AddBezier(247, 134, 240, 117, 230, 108, 226, 98);
                p.AddBezier(226, 98, 215, 109, 203, 111, 193, 111);
                p.AddLine(193, 111, 195, 96);
                p.AddBezier(195, 96, 184, 108, 174, 111, 161, 110);
                p.AddLine(161, 110, 164, 96);
                p.AddBezier(164, 96, 149, 114, 137, 115, 127, 115);
                p.AddLine(127, 115, 129, 104);
                p.AddBezier(129, 104, 123, 113, 116, 124, 112, 132);
                Shape(g, p, Hex("#A06955"), Ink, 3);
            }
            Curve(g, Hex("#C28D6C"), 4, new PointF(130, 84), new PointF(141, 70), new PointF(163, 69), new PointF(176, 70));
            Curve(g, Hex("#C28D6C"), 3, new PointF(193, 72), new PointF(211, 69), new PointF(227, 79), new PointF(232, 90));
            Star(g, Hex("#F4D47E"), 229, 105, 11, 5.5f);
        }

        private void DrawCustom(Graphics g, CharacterDefinition c, float breathe, Image previewImage)
        {
            Image picture = previewImage ?? GetImage(c.ImagePath);
            if (picture == null)
            {
                Ellipse(g, Parse(c.HandColor, "#F7D5BF"), Ink, 111, 66 + breathe, 140, 121, 3);
                Eye(g, 149, 129 + breathe, false, 0, 0); Eye(g, 212, 129 + breathe, false, 0, 0);
                Curve(g, Ink, 2.3f, new PointF(171, 155 + breathe), new PointF(177, 162 + breathe), new PointF(184, 162 + breathe), new PointF(191, 155 + breathe));
                return;
            }
            RectangleF target = ImportedMotion.DisplayBounds(c,picture.Width,picture.Height);
            target.Offset(0,breathe);
            g.DrawImage(picture,target);
        }

        private Image GetImage(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return null;
            Image cached;
            if (images.TryGetValue(path, out cached)) return cached;
            try
            {
                // Clone detaches GDI+ from the stream: imports are not kept file-locked.
                using (FileStream stream = File.OpenRead(path))
                using (Image source = Image.FromStream(stream))
                {
                    cached = new Bitmap(source);
                }
            }
            catch (IOException) { cached = null; }
            catch (UnauthorizedAccessException) { cached = null; }
            catch (ArgumentException) { cached = null; }
            catch (OutOfMemoryException) { cached = null; }
            images.Add(path, cached); imageOrder.Enqueue(path);
            while (imageOrder.Count > 12)
            {
                string old = imageOrder.Dequeue(); Image oldImage = images[old];
                if (oldImage != null) oldImage.Dispose(); images.Remove(old);
            }
            return cached;
        }

        private static void DrawDesk(Graphics g)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(57, 226, 59, 221, 67, 220, 78, 220);
                p.AddLine(78, 220, 288, 220);
                p.AddBezier(288, 220, 299, 220, 303, 225, 308, 231);
                p.AddLine(308, 231, 330, 268);
                p.AddBezier(330, 268, 335, 276, 328, 282, 319, 282);
                p.AddLine(319, 282, 40, 282);
                p.AddBezier(40, 282, 29, 282, 27, 275, 31, 268);
                p.AddLine(31, 268, 57, 226);
                Shape(g, p, Hex("#D9BEA6"), Ink, 2.5f);
            }
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(57, 223, 60, 218, 67, 216, 78, 216);
                p.AddLine(78, 216, 288, 216);
                p.AddBezier(288, 216, 299, 216, 303, 221, 308, 227);
                p.AddLine(308, 227, 330, 264);
                p.AddBezier(330, 264, 335, 272, 328, 278, 319, 278);
                p.AddLine(319, 278, 40, 278);
                p.AddBezier(40, 278, 29, 278, 27, 271, 31, 264);
                p.AddLine(31, 264, 57, 223);
                Shape(g, p, Hex("#F4E5D1"), Ink, 2.5f);
            }
            Line(g, Hex("#FFF4DF"), 2, 70, 222, 288, 222);
            // An inset mouse mat makes the mouse visually unambiguous at small scales.
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddPolygon(new PointF[] { new PointF(251, 229), new PointF(297, 229), new PointF(316, 267), new PointF(247, 267) });
                Shape(g, p, Hex("#C8DAD7"), Hex("#9DB6B1"), 1.2f);
            }
        }

        private static void DrawKeyboard(Graphics g, MotionSnapshot m, float amp)
        {
            PointF[] frame = { new PointF(78, 230), new PointF(226, 230), new PointF(241, 263), new PointF(60, 263) };
            using (GraphicsPath p = new GraphicsPath()) { p.AddPolygon(frame); Shape(g, p, Hex("#AFAEC2"), Ink, 2.2f); }
            PointF[] upper = { new PointF(78, 227), new PointF(226, 227), new PointF(241, 259), new PointF(60, 259) };
            using (GraphicsPath p = new GraphicsPath()) { p.AddPolygon(upper); Shape(g, p, Hex("#E2E2ED"), Ink, 2.2f); }
            for (int row = 0; row < 3; row++)
            {
                for (int col = 0; col < 11; col++)
                {
                    float cellW = 11.3f + row * .64f;
                    float x = 80 - row * 5 + col * (cellW + 1.5f), y = 231 + row * 6.7f;
                    bool hit = amp > .01f && ((m.LeftTap > .2f && col == 3 && row == 1) || (m.RightTap > .2f && col == 8 && row == 1));
                    Color key = hit ? Hex("#EDBB81") : ((col == 0 && row == 0) ? Hex("#E7ADB3") : Hex("#FFF9F0"));
                    Rounded(g, key, Hex("#AEB0BD"), x, y + (hit ? 1 : 0), cellW, 5.4f, 1.4f, .75f);
                }
            }
            Rounded(g, Hex("#C5BBDB"), Hex("#9D97B0"), 112, 252, 79, 4.4f, 1.6f, .7f);
            Rounded(g, Hex("#FAF2E9"), Hex("#AEB0BD"), 73, 252, 32, 4.4f, 1.6f, .7f);
            Rounded(g, Hex("#FAF2E9"), Hex("#AEB0BD"), 199, 252, 30, 4.4f, 1.6f, .7f);
            Ellipse(g, Hex("#98BFA9"), null, 217, 224, 3, 1.6f);
        }

        private static void DrawMouse(Graphics g, MotionSnapshot m, float x, float y, float amp)
        {
            Curve(g, Hex("#A7ABA6"), 1.5f, new PointF(x, y - 11), new PointF(x - 6, y - 27), new PointF(x + 21, 220), new PointF(292, 218));
            Ellipse(g, Color.FromArgb(30, 64, 73, 68), null, x - 12, y - 9, 29, 28);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(x - 13, y + 9, x - 15, y - 16, x - 6, y - 22, x + 3, y - 18);
                p.AddBezier(x + 3, y - 18, x + 14, y - 15, x + 17, y + 3, x + 13, y + 11);
                p.AddBezier(x + 13, y + 11, x + 6, y + 19, x - 9, y + 18, x - 13, y + 9);
                Shape(g, p, Hex("#F8F3EF"), Ink, 1.9f);
            }
            Line(g, Hex("#B1A9B0"), 1, x, y - 17, x + 1, y - 2);
            Curve(g, Hex("#B1A9B0"), 1, new PointF(x - 12, y - 2), new PointF(x - 4, y + 1), new PointF(x + 8, y + 1), new PointF(x + 14, y - 1));
            Rounded(g, Hex("#A8ABC0"), null, x - 2, y - 13, 4, 8, 2, 0);
            if (m.LeftClick > .02f && amp > .01f)
                Ellipse(g, Color.FromArgb((int)(170 * Clamp(m.LeftClick, 0, 1)), 234, 184, 157), null, x - 11, y - 13, 8, 9);
            if (m.RightClick > .02f && amp > .01f)
                Ellipse(g, Color.FromArgb((int)(170 * Clamp(m.RightClick, 0, 1)), 163, 184, 219), null, x + 4, y - 12, 8, 9);
            if (Math.Abs(m.Wheel) > .05f && amp > .01f)
            {
                float a = Math.Abs(Clamp(m.Wheel, -1, 1));
                Color wheel = Color.FromArgb((int)(215 * a), 104, 146, 151);
                float wy = y - 25 - (m.Wheel > 0 ? 3 : -2) * a;
                Line(g, wheel, 2, x + 17, wy + 5, x + 17, wy - 3);
                float arrow = m.Wheel > 0 ? wy - 3 : wy + 5;
                float tail = m.Wheel > 0 ? arrow + 3 : arrow - 3;
                Line(g, wheel, 2, x + 17, arrow, x + 14, tail);
                Line(g, wheel, 2, x + 17, arrow, x + 20, tail);
            }
        }

        private static void DrawArms(Graphics g, string kind, Color hand, Color shirt, MotionSnapshot m, float amp, float breath, float mx, float my)
        {
            float blend = Clamp(m.MouseBlend, 0, 1);
            float left = Clamp(m.LeftTap, 0, 1) * amp;
            float right = Clamp(m.RightTap, 0, 1) * amp;
            PointF leftHand = new PointF(121 - left * 2.3f, 235 + left * 11);
            PointF keyboardRight = new PointF(211 + right * 2.3f, 235 + right * 11);
            PointF mouseHand = new PointF(mx - 3, my - 5 + Math.Max(m.LeftClick, m.RightClick) * 2.2f * amp);
            PointF rightHand = new PointF(keyboardRight.X + (mouseHand.X - keyboardRight.X) * blend,
                keyboardRight.Y + (mouseHand.Y - keyboardRight.Y) * blend);
            bool animal = kind == "cat" || kind == "dog" || kind == "rabbit" || kind == "bear";
            if (animal)
            {
                Arm(g, new PointF(129, 198 + breath), leftHand, shirt, hand, false, true);
                Arm(g, new PointF(230, 198 + breath), rightHand, shirt, hand, true, true);
                if (left > .42f) TapLines(g, leftHand.X - 2, leftHand.Y + 8, left);
                if (right > .42f && blend < .4f) TapLines(g, rightHand.X + 2, rightHand.Y + 8, right);
            }
            else DrawHumanArms(g, kind, hand, shirt, m, amp, breath, mx, my);
            if (blend > .6f && m.LeftClick * amp > .12f)
            {
                // Draw outside/above the hand so the feedback cannot be hidden by the palm.
                Color color = Color.FromArgb((int)(225 * Clamp(m.LeftClick * amp, 0, 1)), 206, 139, 98);
                Line(g, color, 2, mx - 20, my - 19, mx - 25, my - 24);
                Line(g, color, 2, mx - 13, my - 22, mx - 14, my - 29);
            }
            if (blend > .6f && m.RightClick * amp > .12f)
            {
                Color color = Color.FromArgb((int)(225 * Clamp(m.RightClick * amp, 0, 1)), 103, 144, 200);
                Line(g, color, 2, mx + 20, my - 10, mx + 26, my - 15);
                Line(g, color, 2, mx + 22, my - 3, mx + 29, my - 3);
            }
        }

        private static void Arm(Graphics g, PointF shoulder, PointF end, Color shirt, Color skin, bool right, bool paw)
        {
            float direction = right ? 1 : -1;
            float wristX = end.X - direction * 3, wristY = end.Y - 3;
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(shoulder.X - direction * 5, shoulder.Y - 5,
                    shoulder.X + direction * 16, shoulder.Y - 4,
                    wristX + direction * 13, wristY - 13,
                    wristX + direction * 11, wristY + 2);
                p.AddBezier(wristX + direction * 11, wristY + 2,
                    wristX + direction * 1, wristY + 12,
                    shoulder.X + direction * 4, shoulder.Y + 27,
                    shoulder.X - direction * 12, shoulder.Y + 12);
                p.AddBezier(shoulder.X - direction * 12, shoulder.Y + 12,
                    shoulder.X - direction * 15, shoulder.Y + 7,
                    shoulder.X - direction * 11, shoulder.Y,
                    shoulder.X - direction * 5, shoulder.Y - 5);
                Shape(g, p, shirt, Ink, 2.7f);
            }
            Curve(g, Shade(shirt, -24), 2, new PointF(shoulder.X + direction * 5, shoulder.Y + 7),
                new PointF(shoulder.X + direction * 8, shoulder.Y + 15),
                new PointF(wristX + direction * 2, wristY - 2), new PointF(wristX + direction * 6, wristY - 1));
            Ellipse(g, Color.FromArgb(22, 71, 48, 53), null, end.X - 17, end.Y + 6, 35, 12);
            GraphicsState state = g.Save();
            g.TranslateTransform(end.X, end.Y);
            g.RotateTransform(right ? -12 : 12);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(-17, 1, -17, -11, -5, -12, 5, -9);
                p.AddBezier(5, -9, 11, -12, 16, -9, 17, -3);
                p.AddBezier(17, -3, 21, 6, 14, 13, 1, 13);
                p.AddBezier(1, 13, -10, 14, -17, 10, -17, 1);
                Shape(g, p, skin, Ink, 2.4f);
            }
            Color detail = paw ? Shade(skin, -45) : Hex("#CD9E89");
            Line(g, detail, 1.25f, 0, 7, 0, 11);
            Line(g, detail, 1.25f, 7, 6, 8, 10);
            if (!paw) Curve(g, detail, 1.2f, new PointF(-13, 0), new PointF(-6, -1), new PointF(-5, 3), new PointF(-5, 5));
            Ellipse(g, Color.FromArgb(100, 255, 255, 255), null, -9, -6, 12, 5);
            g.Restore(state);
        }

        private static void TapLines(Graphics g, float x, float y, float strength)
        {
            Color c = Color.FromArgb((int)(155 * Clamp(strength, 0, 1)), 174, 142, 104);
            Line(g, c, 1.7f, x - 19, y - 3, x - 23, y - 6);
            Line(g, c, 1.7f, x + 19, y - 3, x + 23, y - 6);
        }

        private static void DrawPause(Graphics g)
        {
            Ellipse(g, Color.FromArgb(235, 251, 247, 238), Hex("#BDAEA3"), 290, 185, 26, 26, 1.5f);
            Rounded(g, Hex("#AB9A92"), null, 298, 193, 3.5f, 10, 1.2f, 0);
            Rounded(g, Hex("#AB9A92"), null, 305, 193, 3.5f, 10, 1.2f, 0);
        }

        private static void Ear(Graphics g, Color outer, Color inner, PointF a, PointF b, PointF c, PointF d)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(a, b, c, d); p.CloseFigure(); Shape(g, p, outer, Ink, 3);
            }
            PointF middle = new PointF((a.X + d.X) / 2, (a.Y + d.Y) / 2);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(middle.X - 5, middle.Y - 8, b.X + 11, b.Y + 18, c.X - 8, c.Y + 16, middle.X + 5, middle.Y - 8);
                p.CloseFigure(); Shape(g, p, inner, null, 0);
            }
        }

        private static void Eye(Graphics g, float x, float y, bool blink, float glance, float gazeY)
        {
            if (blink)
            {
                Curve(g, Ink, 2.8f, new PointF(x - 6, y + 3), new PointF(x - 2, y + 6), new PointF(x + 3, y + 6), new PointF(x + 7, y + 2));
                return;
            }
            Ellipse(g, Ink, null, x - 5.7f + glance, y - 8 + gazeY, 11.4f, 17);
            Ellipse(g, Hex("#986E5A"), null, x - 3.4f + glance, y + 2 + gazeY, 7, 5);
            Ellipse(g, Hex("#FFFDF5"), null, x - 3.9f + glance, y - 6 + gazeY, 4.4f, 5.1f);
            Ellipse(g, Color.FromArgb(195, 255, 253, 245), null, x + 1.8f + glance, y + .6f + gazeY, 2, 2);
        }

        private static void Bow(Graphics g, float x, float y, Color color, float scale)
        {
            GraphicsState s = g.Save(); g.TranslateTransform(x, y); g.ScaleTransform(scale, scale);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(0, -2, -28, -21, -28, 18, 0, 6);
                p.AddBezier(0, 6, 28, 18, 28, -21, 0, -2);
                Shape(g, p, color, Ink, 2);
            }
            Rounded(g, Shade(color, 15), Ink, -5, -5, 10, 12, 4, 1.6f); g.Restore(s);
        }

        private static void Star(Graphics g, Color color, float x, float y, float radius, float inner)
        {
            PointF[] points = new PointF[10];
            for (int i = 0; i < points.Length; i++)
            {
                double theta = -Math.PI / 2 + Math.PI * i / 5;
                float r = i % 2 == 0 ? radius : inner;
                points[i] = new PointF(x + (float)Math.Cos(theta) * r, y + (float)Math.Sin(theta) * r);
            }
            using (GraphicsPath p = new GraphicsPath()) { p.AddPolygon(points); Shape(g, p, color, Ink, 1.5f); }
        }

        private static void Heart(Graphics g, Color color, float x, float y, float size)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(x, y + size * .25f, x - size * .7f, y - size * .2f, x - size * .65f, y + size * .65f, x, y + size);
                p.AddBezier(x, y + size, x + size * .65f, y + size * .65f, x + size * .7f, y - size * .2f, x, y + size * .25f);
                Shape(g, p, color, null, 0);
            }
        }

        private static void Triangle(Graphics g, Color color, PointF a, PointF b, PointF c)
        { using (GraphicsPath p = new GraphicsPath()) { p.AddPolygon(new PointF[] { a, b, c }); Shape(g, p, color, null, 0); } }

        private static void Curve(Graphics g, Color color, float width, PointF a, PointF b, PointF c, PointF d)
        { using (GraphicsPath p = new GraphicsPath()) { p.AddBezier(a, b, c, d); Stroke(g, p, color, width); } }

        private static void Shape(Graphics g, GraphicsPath p, Color? fill, Color? line, float width)
        {
            if (fill.HasValue) using (Brush brush = new SolidBrush(fill.Value)) g.FillPath(brush, p);
            if (line.HasValue && width > 0) Stroke(g, p, line.Value, width);
        }

        private static void Stroke(Graphics g, GraphicsPath p, Color color, float width)
        {
            using (Pen pen = new Pen(color, width)) { pen.LineJoin = LineJoin.Round; pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; g.DrawPath(pen, p); }
        }

        private static void Ellipse(Graphics g, Color? fill, Color? line, float x, float y, float w, float h, float width = 1)
        {
            if (fill.HasValue) using (Brush b = new SolidBrush(fill.Value)) g.FillEllipse(b, x, y, w, h);
            if (line.HasValue) using (Pen p = new Pen(line.Value, width)) g.DrawEllipse(p, x, y, w, h);
        }

        private static void Rounded(Graphics g, Color fill, Color? line, float x, float y, float w, float h, float r, float width)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                float d = Math.Max(.1f, Math.Min(r * 2, Math.Min(w, h)));
                p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
                p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
                p.CloseFigure(); Shape(g, p, fill, line, width);
            }
        }

        private static void Line(Graphics g, Color color, float width, float x1, float y1, float x2, float y2)
        {
            using (Pen p = new Pen(color, width)) { p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; g.DrawLine(p, x1, y1, x2, y2); }
        }

        private static Color Hex(string color) { return ColorTranslator.FromHtml(color); }
        private static Color Parse(string color, string fallback)
        { try { return String.IsNullOrWhiteSpace(color) ? Hex(fallback) : Hex(color); } catch { return Hex(fallback); } }
        private static Color Shade(Color c, int value)
        { return Color.FromArgb(c.A, (int)Clamp(c.R + value, 0, 255), (int)Clamp(c.G + value, 0, 255), (int)Clamp(c.B + value, 0, 255)); }
        private static float Clamp(float value, float min, float max) { return Math.Max(min, Math.Min(max, value)); }

        public void Dispose()
        {
            if (disposed) return; disposed = true;
            foreach (Image img in images.Values) if (img != null) img.Dispose();
            images.Clear(); imageOrder.Clear();
            foreach (CharacterLayers layers in characterLayers.Values) layers.Dispose();
            characterLayers.Clear(); layerOrder.Clear();
            if (backgroundLayer != null) backgroundLayer.Dispose();
            if (deskLayer != null) deskLayer.Dispose();
            if (imported != null) { imported.Dispose(); imported=null; importedSource=null; }
            DisposeIllustratedModels();
        }
    }
}
