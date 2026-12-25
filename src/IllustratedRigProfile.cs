using System;
using System.Drawing;

namespace DesktopBuddy
{
    // Landmarks measured on the APPROVED 1374 x 1145 textures. They describe
    // movement of those same pixels; they do not replace or redraw any artwork.
    internal sealed class IllustratedRigProfile
    {
        public readonly string Kind;
        public readonly PointF LeftEye, RightEye, KeyboardSleeve, KeyboardPalm, MouseSleeve, MousePalm, Mouse, Wheel;
        public readonly float EyeRadiusX, EyeRadiusY, EyeSlope, BlinkRadiusX, BlinkRadiusY;
        public readonly float NeckStart, NeckEnd, PivotY, HeadCenterY, HeadRadiusY;
        public readonly bool LongHair;
        public PointF FaceAnchor { get { return Logical(new PointF((LeftEye.X+RightEye.X)*.5f,(LeftEye.Y+RightEye.Y)*.5f)); } }
        public float HeadCenterX { get { return FaceAnchor.X; } }
        public float PivotX { get { return HeadCenterX; } }

        IllustratedRigProfile(string kind, float lx,float ly,float rx,float ry,
            float eyeRX,float eyeRY,float slope,float blinkRX,float blinkRY,
            float neckStart,float neckEnd,float pivot,float headCY,float headRY,
            float ksx,float ksy,float kpx,float kpy,float msx,float msy,float mpx,float mpy,
            float mx,float my,float wx,float wy,bool longHair)
        {
            Kind=kind;LeftEye=new PointF(lx,ly);RightEye=new PointF(rx,ry);
            EyeRadiusX=eyeRX;EyeRadiusY=eyeRY;EyeSlope=slope;
            BlinkRadiusX=blinkRX;BlinkRadiusY=blinkRY;
            NeckStart=neckStart;NeckEnd=neckEnd;PivotY=pivot;HeadCenterY=headCY;HeadRadiusY=headRY;
            KeyboardSleeve=new PointF(ksx,ksy);KeyboardPalm=new PointF(kpx,kpy);
            MouseSleeve=new PointF(msx,msy);MousePalm=new PointF(mpx,mpy);
            Mouse=new PointF(mx,my);Wheel=new PointF(wx,wy);LongHair=longHair;
        }

        // Convert a point on the 360 x 320 canvas into the rig's common texture coordinates.
        static PointF Native(PointF p)
        {
            return new PointF((p.X-6)*1374/348f, (p.Y-15)*1374/348f);
        }

        public static IllustratedRigProfile Import(RectangleF area, float[] points)
        {
            PointF left=Native(ImportedMotion.At(area,points,0)), right=Native(ImportedMotion.At(area,points,1));
            PointF lip=ImportedMotion.At(area,points,2);
            PointF keys=points.Length==10 ? Native(ImportedMotion.At(area,points,3)) : new PointF(-800,-800);
            PointF mouse=points.Length==10 ? Native(ImportedMotion.At(area,points,4)) : new PointF(-800,-800);
            float gap=Math.Max(60,right.X-left.X);
            float rx=Math.Max(22,Math.Min(78,gap*.21f)), ry=Math.Max(18,rx*.82f);
            float tilt=Math.Max(-.42f,Math.Min(.42f,(right.Y-left.Y)/gap));
            float neck=Math.Max(24,Math.Min(295,lip.Y+gap*.12f));
            float faceY=Logical(new PointF(0,(left.Y+right.Y)/2)).Y;
            return new IllustratedRigProfile("custom",left.X,left.Y,right.X,right.Y,
                rx,ry,tilt,rx*1.38f,ry*1.6f,neck,neck+16,neck+4,faceY-12,Math.Max(45,neck-faceY+35),
                keys.X,keys.Y-70,keys.X,keys.Y,mouse.X,mouse.Y-70,mouse.X,mouse.Y,
                mouse.X,mouse.Y+48,mouse.X-20,mouse.Y+48,false);
        }

        static readonly IllustratedRigProfile[] Profiles={
            new IllustratedRigProfile("cat",565,480,832,534,54,43,.20f,71,63,188,205,194,119,91,951,768,932,866,461,764,411,862,389,932,357,934,false),
            new IllustratedRigProfile("dog",594,481,847,532,53,41,.20f,71,62,186,204,192,117,91,944,767,939,871,460,763,431,850,405,930,374,921,false),
            new IllustratedRigProfile("rabbit",591,613,818,655,51,40,.19f,67,58,207,222,211,160,64,944,826,950,920,461,827,430,900,414,966,382,961,false),
            new IllustratedRigProfile("bear",595,454,856,518,49,44,.24f,64,62,186,204,192,112,91,964,761,948,862,462,741,429,830,407,921,373,902,false),
            new IllustratedRigProfile("boy",600,512,833,553,48,36,.18f,72,64,186,204,193,112,91,972,802,941,884,466,798,404,866,390,941,352,938,false),
            new IllustratedRigProfile("girl",610,501,842,552,47,35,.22f,69,61,187,205,193,113,91,944,789,922,872,461,782,402,865,399,936,358,934,true),
        };

        public static IllustratedRigProfile Find(string kind)
        {
            foreach(var profile in Profiles)if(String.Equals(kind,profile.Kind,StringComparison.OrdinalIgnoreCase))return profile;
            return null;
        }
        public static PointF Logical(PointF native)
        {
            const float scale=348f/1374f;
            return new PointF(6f+native.X*scale,(320f-1145f*scale)*.5f+native.Y*scale);
        }
    }
}
