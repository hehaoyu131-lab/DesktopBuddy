using System;

namespace DesktopBuddy
{
    // A fixed rounded 2.5D surface, rotated about the neck's horizontal axis.
    // This is an estimated depth surface for the existing illustration, not a
    // newly generated 3D character. Every frame projects the SAME rest surface.
    public sealed class HeadPitchRig
    {
        const int Width=360, Height=320;
        readonly int neckEnd;
        readonly float neckStart, neckSpan, pivotY;
        readonly float[] depth=new float[Width*Height];
        readonly float[] inverse=new float[Width*Height];
        readonly float[] join=new float[Height];
        float pitch=Single.NaN, sine, cosine=1;

        public HeadPitchRig() : this(181f,199f,184f,190f,106f,100f,85f,46f) { }

        // A different illustration can have a lower face (the rabbit) or a
        // shorter neck. Keep a fixed, measured rest surface for each character;
        // changing the pose never changes its depth map or stretches its face.
        public HeadPitchRig(float joinStart,float joinEnd,float pivot,
            float centerX,float centerY,float radiusX,float radiusY,float depthScale)
        {
            if(joinEnd<=joinStart || joinStart<0 || joinEnd>=Height-1 || radiusX<=0 || radiusY<=0)
                throw new ArgumentOutOfRangeException("joinEnd");
            neckStart=joinStart;neckEnd=(int)Math.Ceiling(joinEnd);neckSpan=joinEnd-joinStart;pivotY=pivot;
            for(int y=0;y<Height;y++)
            {
                join[y]=1-Smooth((y-neckStart)/neckSpan);
                for(int x=0;x<Width;x++)
                {
                    float nx=(x-centerX)/radiusX, ny=(y-centerY)/radiusY;
                    depth[y*Width+x]=depthScale*Smooth(1-nx*nx-ny*ny);
                    inverse[y*Width+x]=y;
                }
            }
            SetPitch(0);
        }

        public void SetPitch(float normalized)
        {
            if(Single.IsNaN(normalized)||Single.IsInfinity(normalized)) normalized=0;
            normalized=Math.Max(-1,Math.Min(1,normalized));
            if(normalized==pitch) return;
            pitch=normalized;
            double radians=normalized*(normalized>=0 ? 9.0 : 7.0)*Math.PI/180.0;
            sine=(float)Math.Sin(radians);cosine=(float)Math.Cos(radians);
            if(pitch==0) return;

            // Forward Y is strictly monotone in every column at these angles.
            // Sweep each column once to build its inverse, rather than doing an
            // iterative inverse solve for every rendered pixel. Rows at/below the
            // collar remain identity. Above the source edge we extrapolate into
            // transparent source pixels instead of clamping and smearing an edge.
            for(int x=0;x<Width;x++)
            {
                int source=0;
                float first=Projected(x,0), second=Projected(x,1);
                for(int destination=0;destination<neckEnd;destination++)
                {
                    while(second<destination && source<neckEnd-1)
                    {
                        source++;first=second;second=Projected(x,source+1);
                    }
                    inverse[destination*Width+x]=source+(destination-first)/(second-first);
                }
            }
        }

        float Projected(int x,int y)
        {
            return y+join[y]*((y-pivotY)*(cosine-1)+depth[y*Width+x]*sine);
        }

        public float ProjectY(float x,float sourceY)
        {
            if(pitch==0||sourceY>=neckEnd) return sourceY;
            float weight=1-Smooth((sourceY-neckStart)/neckSpan);
            return sourceY+weight*((sourceY-pivotY)*(cosine-1)+At(depth,x,sourceY,0)*sine);
        }

        public float SourceY(float x,float projectedY)
        {
            if(pitch==0||projectedY>=neckEnd) return projectedY;
            return At(inverse,x,projectedY,projectedY);
        }

        static float At(float[] data,float x,float y,float outside)
        {
            if(x<0||y<0||x>=Width-1||y>=Height-1) return outside;
            int ix=(int)x,iy=(int)y,index=iy*Width+ix;
            float fx=x-ix,fy=y-iy;
            float top=data[index]+(data[index+1]-data[index])*fx;
            float bottom=data[index+Width]+(data[index+Width+1]-data[index+Width])*fx;
            return top+(bottom-top)*fy;
        }

        static float Smooth(float value)
        {
            value=Math.Max(0,Math.Min(1,value));
            return value*value*(3-2*value);
        }
    }
}
