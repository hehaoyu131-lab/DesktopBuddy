using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DesktopBuddy
{
    public sealed partial class CharacterRenderer
    {
        private readonly Dictionary<string, IllustratedModel> illustratedModels = new Dictionary<string, IllustratedModel>();
        private readonly Dictionary<string, string> illustratedErrors = new Dictionary<string, string>();
        private readonly LinkedList<string> illustratedRecent = new LinkedList<string>();
        private const int IllustratedCacheLimit=3;

        public static bool IsIllustrated(string kind)
        {
            return IllustratedRigProfile.Find(kind) != null;
        }

        // Desktop pointer normalization and the texture rig use the same face
        // location. In particular, the rabbit's eyes sit below the other faces.
        public static PointF GetIllustratedFaceAnchor(string kind)
        {
            IllustratedRigProfile profile=IllustratedRigProfile.Find(kind);
            return profile==null ? new PointF(187f,142f) : profile.FaceAnchor;
        }

        // Null means a model is loaded. The application can surface this diagnostic
        // before showing a fallback if an installation has damaged/missing resources.
        public string GetIllustratedModelStatus(string kind)
        {
            if (!IsIllustrated(kind)) return "This character does not use an illustrated model.";
            IllustratedModel model = GetIllustratedModel(kind.ToLowerInvariant());
            return model != null ? null : illustratedErrors[kind.ToLowerInvariant()];
        }

        public RectangleF GetIllustratedModelBounds(string kind)
        {
            IllustratedModel model = IsIllustrated(kind) ? GetIllustratedModel(kind.ToLowerInvariant()) : null;
            return model == null ? RectangleF.Empty : model.Bounds;
        }

        private IllustratedModel GetIllustratedModel(string kind)
        {
            IllustratedModel model;
            if (illustratedModels.TryGetValue(kind, out model))
            {
                illustratedRecent.Remove(kind);illustratedRecent.AddLast(kind);
                return model;
            }
            if (illustratedErrors.ContainsKey(kind)) return null;
            try
            {
                using (Stream source = OpenIllustratedSource(kind))
                {
                    if (source == null) throw new FileNotFoundException("Missing illustrated model: " + kind + ".png");
                    using (Image image = Image.FromStream(source)) model = new IllustratedModel(image, kind);
                }
                if(illustratedModels.Count>=IllustratedCacheLimit)
                {
                    string oldest=illustratedRecent.First.Value;
                    illustratedRecent.RemoveFirst();illustratedModels[oldest].Dispose();illustratedModels.Remove(oldest);
                }
                illustratedModels.Add(kind, model);illustratedRecent.AddLast(kind);
                return model;
            }
            catch (Exception error)
            {
                illustratedErrors[kind] = error.GetType().Name + ": " + error.Message;
                return null;
            }
        }

        private static Stream OpenIllustratedSource(string kind)
        {
            Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("DesktopBuddy.Models." + kind + ".png");
            if (resource != null) return resource;
            string root = AppDomain.CurrentDomain.BaseDirectory;
            string file = Path.Combine(root, "assets", "models", kind + ".png");
            if (File.Exists(file)) return File.OpenRead(file);
            // Source-only regression test executables live in test-results/.
            file = Path.GetFullPath(Path.Combine(root, "..", "assets", "models", kind + ".png"));
            return File.Exists(file) ? File.OpenRead(file) : null;
        }

        private bool DrawIllustratedCharacter(Graphics graphics, string kind, MotionSnapshot motion, float amplitude)
        {
            if (!IsIllustrated(kind)) return false;
            IllustratedModel model = GetIllustratedModel(kind);
            if (model == null) return false;
            DrawLayer(graphics, model.Frame(motion, amplitude));
            return true;
        }

        private void DisposeIllustratedModels()
        {
            foreach (IllustratedModel model in illustratedModels.Values) model.Dispose();
            illustratedModels.Clear();
            illustratedErrors.Clear();
            illustratedRecent.Clear();
        }

        // This is a texture rig, not an idle video or replacement drawing. The full
        // approved source is retained. Each field deforms a small connected patch of
        // that same source; shoulders fade continuously into wrists and fingers.
        // Anchor metadata below is normalized to the complete original PNG, with
        // mouse on the VIEWER'S LEFT and keyboard on the VIEWER'S RIGHT.
        private sealed class IllustratedModel : IDisposable
        {
            private const int Width = 360, Height = 320, Count = Width * Height;
            public readonly RectangleF Bounds;
            private readonly Bitmap rest, frame;
            private readonly int[] pixels = new int[Count], mouthPixels = new int[Count], output = new int[Count];
            private readonly float[] breathing = new float[Count], keyboardArm = new float[Count];
            private readonly float[] fingerA = new float[Count], fingerB = new float[Count];
            private readonly float[] keyA = new float[Count], keyB = new float[Count];
            private readonly float[] mouseArm = new float[Count], clickA = new float[Count], clickB = new float[Count];
            private readonly float[] wheel = new float[Count], blinkY = new float[Count];
            private readonly float[] headWeight = new float[Count], irisFollow = new float[Count];
            private readonly float[] lastPose = new float[14];
            private readonly HeadPitchRig pitchRig;
            private readonly IllustratedRigProfile profile;
            private readonly MouthRig mouthRig;
            private readonly PointF[] eyeCenters = new PointF[2];
            private float eyeRadiusX, eyeRadiusY;
            private float eyeAxisCos=.9723873f, eyeAxisSin=.23337295f;
            private float headPivotX=192f,headPivotY=184f;
            private RectangleF eyeBounds=new RectangleF(132f,112f,110f,58f);
            private bool hasFrame;

            public IllustratedModel(Image original, string kind) : this(original, kind, null, RectangleF.Empty) { }

            public IllustratedModel(Image original, string kind, CharacterDefinition custom, RectangleF area)
            {
                profile=custom==null ? IllustratedRigProfile.Find(kind) : IllustratedRigProfile.Import(area,custom.Landmarks);
                pitchRig=new HeadPitchRig(profile.NeckStart,profile.NeckEnd,
                    profile.PivotY,profile.HeadCenterX,profile.HeadCenterY,100f,profile.HeadRadiusY,46f);
                float scale = Math.Min(348f / original.Width, 308f / original.Height);
                Bounds = new RectangleF((Width - original.Width * scale) / 2, (Height - original.Height * scale) / 2,
                    original.Width * scale, original.Height * scale);
                if (custom != null) Bounds = new RectangleF(6,15,348,290);
                rest = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
                frame = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
                using (Graphics graphics = Graphics.FromImage(rest))
                {
                    graphics.Clear(Color.Transparent);
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.DrawImage(original, custom == null ? Bounds : area, new RectangleF(0, 0, original.Width, original.Height), GraphicsUnit.Pixel);
                }
                BitmapData data = rest.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try { Marshal.Copy(data.Scan0, pixels, 0, Count); }
                finally { rest.UnlockBits(data); }
                // The rest frame preserves the original closed smile.
                Array.Copy(pixels, mouthPixels, Count);
                mouthRig = custom == null ? new MouthRig(pixels, Width, Height, kind, Bounds) :
                    new MouthRig(pixels,Width,Height,ImportedMotion.At(area,custom.Landmarks,2),profile.EyeSlope);
                mouthRig.Apply(mouthPixels, 0);
                data = rest.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try { Marshal.Copy(mouthPixels, 0, data.Scan0, Count); }
                finally { rest.UnlockBits(data); }
                BuildProfileFields();
            }

            private void BuildProfileFields()
            {
                eyeCenters[0]=IllustratedRigProfile.Logical(profile.LeftEye);
                eyeCenters[1]=IllustratedRigProfile.Logical(profile.RightEye);
                eyeRadiusX=profile.EyeRadiusX/1374f*Bounds.Width;
                eyeRadiusY=profile.EyeRadiusY/1145f*Bounds.Height;
                eyeAxisCos=1f/(float)Math.Sqrt(1+profile.EyeSlope*profile.EyeSlope);
                eyeAxisSin=profile.EyeSlope*eyeAxisCos;
                headPivotX=profile.PivotX;headPivotY=profile.PivotY;
                float marginX=profile.BlinkRadiusX/1374f*Bounds.Width+2;
                float marginY=profile.BlinkRadiusY/1145f*Bounds.Height+2;
                eyeBounds=RectangleF.FromLTRB(eyeCenters[0].X-marginX,
                    Math.Min(eyeCenters[0].Y,eyeCenters[1].Y)-marginY,
                    eyeCenters[1].X+marginX,Math.Max(eyeCenters[0].Y,eyeCenters[1].Y)+marginY);
                for(int y=0;y<Height;y++)
                {
                    float v=(y-Bounds.Y)/Bounds.Height,py=v*1145f;
                    for(int x=0;x<Width;x++)
                    {
                        int i=y*Width+x;
                        float u=(x-Bounds.X)/Bounds.Width,px=u*1374f;
                        breathing[i]=1-Smooth((v-.56f)/.17f);
                        headWeight[i]=1-Smooth((y-profile.NeckStart)/(profile.NeckEnd-profile.NeckStart));
                        if(profile.LongHair)
                        {
                            // Only the outer ponytail pixels continue the tiny
                            // head roll below the collar. Torso and desk stay still.
                            float outer=Smooth((Math.Abs(x-profile.PivotX)-82f)/14f);
                            // Finish before the rear table edge and the forearms:
                            // the lower tails rest quietly beside the fixed desk.
                            const float tailEnd=219f;
                            float tail=(1-Smooth((y-profile.NeckStart)/(tailEnd-profile.NeckStart)))*outer;
                            headWeight[i]=Math.Max(headWeight[i],tail);
                        }
                        irisFollow[i]=ProfileIris(px,py,profile.LeftEye)+ProfileIris(px,py,profile.RightEye);
                        PointF kp=profile.KeyboardPalm,ks=profile.KeyboardSleeve;
                        keyboardArm[i]=Math.Max(Blob(px,py,ks.X,ks.Y,123f,130f)*.60f,
                            Blob(px,py,kp.X,kp.Y,96f,84f))*(1-Smooth((py-kp.Y-35f)/32f));
                        fingerA[i]=Blob(px,py,kp.X-28f,kp.Y+20f,34f,39f);
                        fingerB[i]=Blob(px,py,kp.X+24f,kp.Y+23f,35f,39f);
                        keyA[i]=Blob(px,py,kp.X-35f,kp.Y+46f,30f,19f);
                        keyB[i]=Blob(px,py,kp.X+26f,kp.Y+50f,30f,19f);
                        PointF mp=profile.MousePalm,ms=profile.MouseSleeve,mouse=profile.Mouse;
                        mouseArm[i]=Math.Max(Blob(px,py,ms.X,ms.Y,112f,126f)*.55f,
                            Blob(px,py,mp.X,mp.Y,103f,90f));
                        mouseArm[i]=Math.Max(mouseArm[i],Blob(px,py,mouse.X,mouse.Y,100f,65f));
                        clickA[i]=Blob(px,py,mp.X-27f,mp.Y+9f,32f,43f);
                        clickB[i]=Blob(px,py,mp.X+19f,mp.Y+14f,32f,43f);
                        wheel[i]=Blob(px,py,profile.Wheel.X,profile.Wheel.Y,21f,27f);
                        blinkY[i]=EyeCompression(u,v,profile.LeftEye.X/1374f,profile.LeftEye.Y/1145f,
                            profile.BlinkRadiusX/1374f,profile.BlinkRadiusY/1145f)
                            +EyeCompression(u,v,profile.RightEye.X/1374f,profile.RightEye.Y/1145f,
                            profile.BlinkRadiusX/1374f,profile.BlinkRadiusY/1145f);
                    }
                }
            }

            private float ProfileIris(float x,float y,PointF center)
            {
                float dx=(x-center.X)/profile.EyeRadiusX;
                float dy=((y-center.Y)-(x-center.X)*profile.EyeSlope)/profile.EyeRadiusY;
                float radius=dx*dx+dy*dy;
                return 1-Smooth((radius-.16f)/.84f);
            }

            private static float Smooth(float value)
            {
                value = Math.Max(0, Math.Min(1, value));
                return value * value * (3 - 2 * value);
            }

            private static float Blob(float x, float y, float cx, float cy, float rx, float ry)
            {
                float dx = (x - cx) / rx, dy = (y - cy) / ry;
                float radius = dx * dx + dy * dy;
                if (radius >= 1) return 0;
                return Smooth(1 - radius);
            }

            private void LookHorizontally(ref float x,ref float y,float direction,float blink)
            {
                if(direction==0) return;
                float c=eyeAxisCos,s=eyeAxisSin; // Measured rest eye axis.
                for(int eye=0;eye<eyeCenters.Length;eye++)
                {
                    float dx=x-eyeCenters[eye].X,dy=y-eyeCenters[eye].Y;
                    float u=c*dx+s*dy, v=-s*dx+c*dy;
                    float nv=v/eyeRadiusY, aperture=1-nv*nv;
                    if(aperture<=0) continue;
                    float halfWidth=eyeRadiusX*(float)Math.Sqrt(aperture);
                    if(Math.Abs(u)>=halfWidth) continue;
                    float local=u/halfWidth;
                    float shift=3.8f*direction*(1-.93f*blink)*aperture/halfWidth;
                    if (profile.Kind=="custom") shift=Clamp(shift,-.70f,.70f);
                    // A monotone eye-aperture map: both eye corners stay fixed,
                    // while the iris/pupil can travel visibly inside the socket.
                    // Unlike an enlarged local feather warp, this cannot fold
                    // the texture or pull the eyelid past the iris.
                    float source=(local-shift)/(1-shift*local)*halfWidth;
                    float movement=source-u;
                    x+=c*movement;y+=s*movement;
                    return;
                }
            }

            private float EyeCompression(float x, float y, float cx, float cy, float rx, float ry)
            {
                float dx = Math.Abs((x - cx) / rx);
                float dy = (y - cy) / ry;
                float distance = Math.Abs(dy);
                if (dx >= 1 || distance >= 1) return 0;
                float strength = 5.5f * Smooth(1 - dx);
                if (strength < .001f) return 0;
                float mapped = (float)((1 - Math.Exp(-strength * distance)) / (1 - Math.Exp(-strength)));
                return Math.Sign(dy) * (mapped - distance) * ry * Bounds.Height;
            }

            public Bitmap Frame(MotionSnapshot motion, float amplitude)
            {
                // Paused/zero-amplitude rest closes the mouth and drops transient
                // input; the approved artwork outside the mouth patch is exact.
                if (motion.Paused || amplitude <= 0) return rest;
                float mouthOpen = MouthRig.NormalizeOpen(motion.MouthOpen);
                float tapA = Clamp(motion.LeftTap, 0, 1) * amplitude;
                float tapB = Clamp(motion.RightTap, 0, 1) * amplitude;
                float moveX = Clamp(motion.MouseX, -1, 1) * amplitude;
                float moveY = Clamp(motion.MouseY, -1, 1) * amplitude;
                float pressA = Clamp(motion.LeftClick, 0, 1) * amplitude;
                float pressB = Clamp(motion.RightClick, 0, 1) * amplitude;
                float scroll = Clamp(motion.Wheel, -1, 1) * amplitude;
                float breath = Clamp(motion.Breath, -1, 1) * amplitude;
                float blink = motion.Blink ? 1 : Clamp(motion.BlinkAmount, 0, 1);
                // Tracking has a strict geometric cap even if the general animation
                // amplitude setting exceeds one. Eyes are intentionally independent
                // of the smaller head pose supplied by the motion engine.
                float trackingAmplitude = Clamp(amplitude, 0, 1);
                float eyeX = Clamp(motion.EyeX, -1, 1) * trackingAmplitude;
                float eyeY = Clamp(motion.EyeY, -1, 1) * trackingAmplitude;
                float headX = Clamp(motion.HeadX, -1, 1) * trackingAmplitude;
                float headY = Clamp(motion.HeadY, -1, 1) * trackingAmplitude;
                if (tapA == 0 && tapB == 0 && moveX == 0 && moveY == 0 && pressA == 0 && pressB == 0 && scroll == 0 && breath == 0 && blink == 0
                    && eyeX == 0 && eyeY == 0 && headX == 0 && headY == 0 && mouthOpen == 0) return rest;
                if (hasFrame && lastPose[0] == tapA && lastPose[1] == tapB && lastPose[2] == moveX && lastPose[3] == moveY
                    && lastPose[4] == pressA && lastPose[5] == pressB && lastPose[6] == scroll && lastPose[7] == breath && lastPose[8] == blink
                    && lastPose[9] == eyeX && lastPose[10] == eyeY && lastPose[11] == headX && lastPose[12] == headY && lastPose[13] == mouthOpen) return frame;
                lastPose[0] = tapA; lastPose[1] = tapB; lastPose[2] = moveX; lastPose[3] = moveY;
                lastPose[4] = pressA; lastPose[5] = pressB; lastPose[6] = scroll; lastPose[7] = breath; lastPose[8] = blink;
                lastPose[9] = eyeX; lastPose[10] = eyeY; lastPose[11] = headX; lastPose[12] = headY;
                lastPose[13] = mouthOpen;
                mouthRig.Apply(mouthPixels, mouthOpen);
                float lift = -2.00f * Math.Max(tapA, tapB);
                bool eyeActive = eyeX != 0 || eyeY != 0 || blink != 0;
                bool headActive = headX != 0;
                double angle = headX * (Math.PI * 1.1 / 180.0);
                float cosine = (float)Math.Cos(angle), sine = (float)Math.Sin(angle);
                float headDX = headX * 2.2f;
                pitchRig.SetPitch(headY);
                for (int y = 0, i = 0; y < Height; y++)
                {
                    for (int x = 0; x < Width; x++, i++)
                    {
                        float shiftX = moveX * 2.2f * mouseArm[i];
                        float shiftY = breath * .55f * breathing[i] + lift * keyboardArm[i]
                            + tapA * (2.15f * fingerA[i] + .75f * keyA[i])
                            + tapB * (2.15f * fingerB[i] + .75f * keyB[i])
                            + moveY * 1.65f * mouseArm[i]
                            + pressA * 1.70f * clickA[i] + pressB * 1.70f * clickB[i]
                            - scroll * 1.5f * wheel[i];
                        float sampleX = x - shiftX;
                        float sampleY = y - shiftY;
                        if (headActive && headWeight[i] > 0)
                        {
                            // Exact inverse of a rotation plus translation: all core
                            // landmark distances and the face aspect ratio stay fixed.
                            // Sample the original pixels once, never the previous frame.
                            float relativeX = sampleX - headPivotX - headDX;
                            float relativeY = sampleY - headPivotY;
                            float rigidX = headPivotX + cosine * relativeX + sine * relativeY;
                            float rigidY = headPivotY - sine * relativeX + cosine * relativeY;
                            float weight = headWeight[i];
                            sampleX += (rigidX - sampleX) * weight;
                            sampleY += (rigidY - sampleY) * weight;
                        }
                        // Undo pitch after lateral pose, then animate the eyes in
                        // head-local texture coordinates. Pitch changes the relative
                        // eye/forehead/chin projection; there is no uniform Y drop.
                        sampleY = pitchRig.SourceY(sampleX, sampleY);
                        // Compose eye motion in HEAD-LOCAL texture coordinates. Using
                        // stationary screen masks here would pull a turning eye away
                        // from its socket or blink at the old eye position.
                        if (eyeActive && sampleX >= eyeBounds.Left && sampleX <= eyeBounds.Right
                            && sampleY >= eyeBounds.Top && sampleY <= eyeBounds.Bottom)
                        {
                            float iris = FieldAt(irisFollow, sampleX, sampleY) * (1 - .93f * blink);
                            float closure = blink == 0 ? 0 : blink * FieldAt(blinkY, sampleX, sampleY);
                            LookHorizontally(ref sampleX,ref sampleY,eyeX,blink);
                            sampleY += closure - eyeY * 1.05f * iris;
                        }
                        if (sampleX == x && sampleY == y) { output[i] = mouthPixels[i]; continue; }
                        output[i] = Sample(sampleX, sampleY);
                    }
                }
                BitmapData data = frame.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try { Marshal.Copy(output, 0, data.Scan0, Count); }
                finally { frame.UnlockBits(data); }
                hasFrame = true;
                return frame;
            }

            private static float FieldAt(float[] values, float x, float y)
            {
                if (x < 0 || y < 0 || x >= Width - 1 || y >= Height - 1) return 0;
                int ix = (int)x, iy = (int)y, at = iy * Width + ix;
                float fx = x - ix, fy = y - iy;
                float upper = values[at] + (values[at + 1] - values[at]) * fx;
                float lower = values[at + Width] + (values[at + Width + 1] - values[at + Width]) * fx;
                return upper + (lower - upper) * fy;
            }

            private int Sample(float x, float y)
            {
                if (x < 0 || y < 0 || x >= Width - 1 || y >= Height - 1) return 0;
                int ix = (int)x, iy = (int)y;
                int fx = (int)((x - ix) * 256), fy = (int)((y - iy) * 256);
                int index = iy * Width + ix;
                uint upper = Blend((uint)mouthPixels[index], (uint)mouthPixels[index + 1], fx);
                uint lower = Blend((uint)mouthPixels[index + Width], (uint)mouthPixels[index + Width + 1], fx);
                return (int)Blend(upper, lower, fy);
            }

            // Interpolate premultiplied color and alpha together, preventing dark halos.
            private static uint Blend(uint first, uint second, int amount)
            {
                uint a = (uint)amount, b = 256 - a;
                uint rb = (((first & 0x00ff00ff) * b + (second & 0x00ff00ff) * a) >> 8) & 0x00ff00ff;
                uint ag = (((((first >> 8) & 0x00ff00ff) * b + ((second >> 8) & 0x00ff00ff) * a) >> 8) & 0x00ff00ff) << 8;
                return rb | ag;
            }

            public void Dispose() { rest.Dispose(); frame.Dispose(); }
        }
    }
}
