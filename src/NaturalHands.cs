using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace DesktopBuddy
{
    public sealed partial class CharacterRenderer
    {
        // Human hands are drawn from the back: a narrow wrist, a palm, and
        // relaxed fingers reaching toward the keys. The thumb is on the inside.
        private static void DrawHumanArms(Graphics g, string kind, Color skin, Color shirt,
            MotionSnapshot m, float amp, float breath, float mx, float my)
        {
            float blend = Clamp(m.MouseBlend, 0, 1);
            float left = Clamp(m.LeftTap, 0, 1) * amp;
            float right = Clamp(m.RightTap, 0, 1) * amp;
            PointF leftWrist = new PointF(128 + left * .45f, 218 - left * 1.5f);
            PointF keysWrist = new PointF(208 - right * .45f, 218 - right * 1.5f);
            PointF mouseWrist = new PointF(mx - 3, my - 15);
            PointF rightWrist = new PointF(keysWrist.X + (mouseWrist.X - keysWrist.X) * blend,
                keysWrist.Y + (mouseWrist.Y - keysWrist.Y) * blend);

            HumanSleeve(g, kind, new PointF(130, 196 + breath), leftWrist, shirt, false, 0);
            HumanSleeve(g, kind, new PointF(229, 196 + breath), rightWrist, shirt, true, blend);

            // Very small contact shadows keep the fingers connected to the desk.
            Ellipse(g, Color.FromArgb(17, 65, 48, 47), null, leftWrist.X - 11, 238, 28, 6);
            Ellipse(g, Color.FromArgb(17, 65, 48, 47), null, rightWrist.X - 15,
                238 + (my + 4 - 238) * blend, 27, 6);

            HumanHand(g, leftWrist, skin, false, left, 0, 0, 0, 0);
            HumanHand(g, rightWrist, skin, true, right, blend,
                Clamp(m.LeftClick, 0, 1) * amp, Clamp(m.RightClick, 0, 1) * amp,
                Clamp(m.Wheel, -1, 1) * amp);
        }

        private static void HumanSleeve(Graphics g, string kind, PointF shoulder,
            PointF wrist, Color shirt, bool right, float mouse)
        {
            float side = right ? 1 : -1;
            PointF c1 = new PointF(shoulder.X + side * (13 + mouse * 3), shoulder.Y + 15);
            PointF c2 = new PointF(wrist.X + side * 2 - mouse * 17, wrist.Y - 10 + mouse * 3);
            float dx = wrist.X - c2.X, dy = wrist.Y - c2.Y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            float nx = side * dy / length, ny = -side * dx / length;
            PointF outer = new PointF(wrist.X + nx * 6.2f, wrist.Y + ny * 6.2f);
            PointF inner = new PointF(wrist.X - nx * 6.2f, wrist.Y - ny * 6.2f);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(shoulder.X + side * 8.5f, shoulder.Y - 3,
                    c1.X + side * 8, c1.Y, c2.X + nx * 7, c2.Y + ny * 7, outer.X, outer.Y);
                p.AddLine(outer, inner);
                p.AddBezier(inner.X, inner.Y, c2.X - nx * 6, c2.Y - ny * 6,
                    c1.X - side * 7, c1.Y - 5, shoulder.X - side * 8, shoulder.Y + 3);
                p.AddBezier(shoulder.X - side * 8, shoulder.Y + 3,
                    shoulder.X - side * 7, shoulder.Y - 5,
                    shoulder.X + side * 3, shoulder.Y - 8,
                    shoulder.X + side * 8.5f, shoulder.Y - 3);
                p.CloseFigure();
                Shape(g, p, shirt, Ink, 1.8f);
            }
            // One broad fold describes the elbow without outlining a second arm.
            Curve(g, Shade(shirt, 19), 1.5f,
                new PointF(shoulder.X + side * 5, shoulder.Y + 3),
                new PointF(c1.X + side * 3, c1.Y - 1),
                new PointF(c2.X + nx * 2, c2.Y + ny * 2),
                new PointF(wrist.X - dx * .45f + nx * 2, wrist.Y - dy * .45f + ny * 2));

            Color cuff = Shade(shirt, 18);
            Color trim = Shade(shirt, -23);
            float ux = dx / length, uy = dy / length;
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddPolygon(new PointF[] {
                    new PointF(outer.X - ux * 4, outer.Y - uy * 4),
                    new PointF(inner.X - ux * 4, inner.Y - uy * 4),
                    new PointF(inner.X + ux * .5f, inner.Y + uy * .5f),
                    new PointF(outer.X + ux * .5f, outer.Y + uy * .5f)
                });
                Shape(g, p, cuff, Ink, 1.25f);
            }
            Line(g, trim, 1.1f, outer.X - ux * 2, outer.Y - uy * 2,
                inner.X - ux * 2, inner.Y - uy * 2);
        }

        private static void HumanHand(Graphics g, PointF wrist, Color skin, bool right,
            float tap, float mouse, float leftClick, float rightClick, float wheel)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(wrist.X, wrist.Y);
            // A mouse grip is smaller and more gathered than a typing hand.
            g.RotateTransform((right ? 7 : -7) * (1 - mouse));
            g.ScaleTransform((right ? -1 : 1) * (1 - mouse * .12f), 1 - mouse * .19f);

            float index = tap * 3.7f * (1 - mouse) + leftClick * 2 * mouse;
            float middle = tap * 2.6f * (1 - mouse) + rightClick * 2 * mouse + wheel * 1.1f * mouse;
            float ring = tap * .6f * (1 - mouse);
            // The fingertips form separate, shallow arcs in the silhouette;
            // the long palm-to-finger shape is deliberately not an oval fist.
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(-5.4f, -.8f, -5.8f, 3, -7.8f, 5.2f, -8.7f, 10.4f);
                p.AddBezier(-8.7f, 10.4f, -9.5f, 13.6f, -10.1f, 17.7f, -9.3f, 19.4f);
                p.AddBezier(-9.3f, 19.4f, -8.5f, 21.2f, -6.8f, 21.2f, -6.1f, 19.3f);
                p.AddLine(-6.1f, 19.3f, -5.7f, 17);
                p.AddBezier(-5.7f, 17, -6.1f, 21 + ring, -5.7f, 24.2f + ring, -3.8f, 24.4f + ring);
                p.AddBezier(-3.8f, 24.4f + ring, -1.8f, 24.6f + ring, -1.5f, 22 + ring, -1.1f, 18.2f);
                p.AddBezier(-1.1f, 18.2f, -1.7f, 23.4f + middle, -.5f, 26.7f + middle, 1.4f, 26.6f + middle);
                p.AddBezier(1.4f, 26.6f + middle, 3.4f, 26.5f + middle, 3.6f, 23.3f + middle, 3.6f, 18.1f);
                p.AddBezier(3.6f, 18.1f, 3.5f, 23.4f + index, 4.9f, 25.1f + index, 6.7f, 24.6f + index);
                p.AddBezier(6.7f, 24.6f + index, 8.6f, 24.1f + index, 8.4f, 20 + index, 8.2f, 16);
                p.AddBezier(8.2f, 16, 8.4f, 12.9f, 7.8f, 11, 7.1f, 9.5f);
                // The thumb rests to the inside rather than across the knuckles.
                p.AddBezier(7.1f, 9.5f, 9.1f, 10.6f, 10.8f, 13.8f, 12.6f, 13.2f);
                p.AddBezier(12.6f, 13.2f, 15.3f, 12.2f, 12.5f, 8, 10.3f, 6.3f);
                p.AddBezier(10.3f, 6.3f, 8.3f, 4.6f, 6.7f, 2.4f, 5.4f, -.8f);
                p.CloseFigure();
                Shape(g, p, skin, Ink, 1.65f);
            }
            // Restrained dorsal shading; no palm creases or closed-fist marks.
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(-5, 1, -7, 5, -8.4f, 12, -8.2f, 17.7f);
                p.AddBezier(-8.2f, 17.7f, -6.6f, 16.4f, -5, 11, -3.1f, 8.7f);
                p.AddBezier(-3.1f, 8.7f, -1, 5.8f, 1.7f, 4.3f, 4.5f, 2);
                p.AddLine(4.5f, 2, -5, 1);
                Shape(g, p, Color.FromArgb(30, 181, 113, 94), null, 0);
            }
            Color detail = Color.FromArgb(160, Shade(skin, -43));
            Curve(g, detail, .95f, new PointF(7.1f, 9.5f), new PointF(6.6f, 8.3f),
                new PointF(5.7f, 7.4f), new PointF(4.7f, 7.1f));
            Curve(g, Color.FromArgb(85, 255, 255, 255), 1.7f,
                new PointF(-1.8f, 4), new PointF(.3f, 3.6f), new PointF(2.6f, 5), new PointF(3.8f, 6.9f));
            g.Restore(state);
        }
    }
}
