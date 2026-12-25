using System;
using DesktopBuddy;

// Black-box acceptance: spatial shaping is allowed, temporal pursuit is not.
// First-frame poses are checked against held poses, not a copied mapping formula.
internal static class GazeEngineTests
{
    const float Frame = 1f / 60f, Epsilon = .00001f;
    static int checks, scenarios, failures;
    static void Require(bool ok, string message) { checks++; if(!ok) throw new Exception(message); }
    static float[] Values(GazeSnapshot s) { return new float[] {s.EyeX,s.EyeY,s.HeadX,s.HeadY,s.HairX,s.HairY}; }
    static float Radius(float x,float y) { return (float)Math.Sqrt((double)x*x+(double)y*y); }
    static void Safe(GazeSnapshot s,string context)
    {
        foreach(float v in Values(s))
            Require(!float.IsNaN(v)&&!float.IsInfinity(v)&&Math.Abs(v)<=1.00001f,context+": finite bounded components.");
        Require(Radius(s.EyeX,s.EyeY)<=1.00001f,context+": diagonal eyes stay inside their elliptical limit.");
        Require(Math.Abs(s.HairX-s.HeadX)<Epsilon&&Math.Abs(s.HairY-s.HeadY)<Epsilon,context+": head and hair share one pose.");
    }
    static void Same(GazeSnapshot a,GazeSnapshot b,string context)
    {
        float[] av=Values(a),bv=Values(b);
        for(int i=0;i<av.Length;i++) Require(Math.Abs(av[i]-bv[i])<=Epsilon,context+": component "+i+" changed.");
    }
    static void Neutral(GazeSnapshot s,float tolerance,string context)
    {
        Safe(s,context);
        foreach(float v in Values(s)) Require(Math.Abs(v)<=tolerance,context+": expected neutral pose.");
    }
    static GazeSnapshot Advance(GazeEngine e,float seconds,bool paused)
    {
        GazeSnapshot s=e.Step(0,paused);
        int count=(int)Math.Ceiling(seconds/Frame);
        for(int i=0;i<count;i++) s=e.Step(seconds/count,paused);
        Safe(s,"Advance");return s;
    }
    static GazeSnapshot Probe(float x,float y,float dt)
    {
        var e=new GazeEngine();e.SetTarget(x,y,true);
        GazeSnapshot s=e.Step(dt,false);Safe(s,"Fresh target");return s;
    }
    static GazeSnapshot Probe(float x,float y) { return Probe(x,y,Frame); }
    static void Direction(GazeSnapshot s,float x,float y,string context)
    {
        Safe(s,context);
        if(x!=0) Require(s.EyeX*Math.Sign(x)>0&&s.HeadX*Math.Sign(x)>0,context+": immediate horizontal response.");
        else Require(Math.Abs(s.EyeX)<Epsilon&&Math.Abs(s.HeadX)<Epsilon,context+": no invented horizontal motion.");
        if(y!=0) Require(s.EyeY*Math.Sign(y)>0&&s.HeadY*Math.Sign(y)>0,context+": immediate vertical response.");
        else Require(Math.Abs(s.EyeY)<Epsilon&&Math.Abs(s.HeadY)<Epsilon,context+": no invented vertical motion.");
        if(x!=0||y!=0)
        {
            double length=Math.Sqrt((double)x*x+(double)y*y);
            Require(Math.Abs(s.EyeX*(y/length)-s.EyeY*(x/length))<.00003,context+": preserve pointer direction.");
        }
    }
    static void ImmediateAndHeld(float x,float y)
    {
        var e=new GazeEngine();e.SetTarget(x,y,true);
        GazeSnapshot first=e.Step(Frame,false);Direction(first,x,y,"Initial response");
        Same(first,Advance(e,3,false),"First frame already equals the held mapped pose");
    }
    static void ReversalAndLatestTarget()
    {
        var e=new GazeEngine();
        for(int i=0;i<12;i++)
        {
            float x=i%2==0?-2.4f:2.4f,y=-x*.45f;
            e.SetTarget(-x,-y,true);e.SetTarget(0,0,false);e.SetTarget(x,y,true);
            GazeSnapshot s=e.Step(Frame,false);Direction(s,x,y,"Immediate reversal");
            Same(Probe(x,y),s,"Latest target wins without pursuit or old-pose memory");
        }
    }
    static void HoldWithoutTail()
    {
        var e=new GazeEngine();e.SetTarget(-.82f,.61f,true);
        GazeSnapshot first=e.Step(Frame,false);
        Same(first,e.Step(Frame,false),"Frame after stopping");
        Same(first,Advance(e,30,false),"Stationary pointer retains its pose");
    }
    static void TimerIndependence()
    {
        GazeSnapshot expected=Probe(.95f,-.77f);
        foreach(float dt in new float[] {.0005f,1f/240f,1f/120f,Frame,1f/30f,.1f,60})
            Same(expected,Probe(.95f,-.77f,dt),"First-frame pose independent of timer cadence");
    }
    static void EyeHeadCoordination()
    {
        float previous=0;
        foreach(float distance in new float[] {.1f,.25f,.45f,.7f,1f,1.7f})
        {
            GazeSnapshot s=Probe(distance,0);float ratio=s.HeadX/s.EyeX;
            Require(ratio>previous,"Head support grows gradually with larger glances.");
            Require(ratio<1.00001f,"Head does not exceed normalized eye motion.");previous=ratio;
        }
        GazeSnapshot near=Probe(.1f,0),far=Probe(1.7f,0);
        Require(near.HeadX<near.EyeX*.6f,"Small glances use eyes more than head instead of lockstep motion.");
        Require(far.HeadX>far.EyeX*.85f,"Large glances receive visible head support.");
        GazeSnapshot horizontal=Probe(.5f,0),vertical=Probe(0,.5f);
        Require(vertical.HeadY<horizontal.HeadX&&vertical.HeadY>horizontal.HeadX*.65f,"Vertical head movement is gentler but present.");
    }
    static void CenterAndSlowMotion()
    {
        var e=new GazeEngine();e.SetTarget(-.2f,.15f,true);
        GazeSnapshot previous=e.Step(Frame,false);int changes=0;
        for(int i=1;i<=400;i++)
        {
            float x=-.2f+.001f*i,y=.15f-.00075f*i;
            e.SetTarget(x,y,true);GazeSnapshot s=e.Step(Frame,false);Safe(s,"Slow deliberate movement");
            Require(Math.Abs(s.EyeX-x)<.0041f&&Math.Abs(s.EyeY-y)<.0041f,"Slow motion accumulates through the raw-sample deadband.");
            Require(s.EyeX>=previous.EyeX-Epsilon&&s.EyeY<=previous.EyeY+Epsilon,"Steady movement remains monotone across center.");
            if(s.EyeX>previous.EyeX+Epsilon) changes++;previous=s;
        }
        Require(changes>60,"Slow gestures continue updating without sticking.");
        foreach(float x in new float[] {-.04f,-.02f,-.008f,.008f,.02f,.04f})
            Direction(Probe(x,0),x,0,"Small glance around center");
    }
    static void JitterInRawSpace()
    {
        foreach(float x in new float[] {.45f,1.8f})
        {
            var e=new GazeEngine();e.SetTarget(x,-.2f,true);GazeSnapshot anchor=e.Step(Frame,false);
            for(int i=0;i<120;i++)
            {
                float noise=i%2==0?.001f:-.001f;e.SetTarget(x+noise,-.2f-noise,true);
                Same(anchor,e.Step(Frame,false),"Subpixel raw-target noise cannot cause drift");
            }
        }
    }
    static void DiagonalAndDistantDirection()
    {
        foreach(float distance in new float[] {.1f,.7f,1,2,20,float.MaxValue/4})
            for(int i=0;i<16;i++)
            {
                double angle=(i+.25)*Math.PI/8;
                float x=(float)(distance*Math.Cos(angle)),y=(float)(distance*Math.Sin(angle));
                Direction(Probe(x,y),x,y,"Diagonal or far-screen target");
            }
        GazeSnapshot far=Probe(8,2);
        Require(far.EyeX>far.EyeY*3.99f&&far.EyeX<far.EyeY*4.01f,"Far coordinates retain direction instead of clipping both axes.");
    }
    static float EyeRadiusAt(float radius) { GazeSnapshot s=Probe(radius*.6f,radius*.8f);return Radius(s.EyeX,s.EyeY); }
    static void SoftBoundary()
    {
        float a=EyeRadiusAt(.69f),b=EyeRadiusAt(.70f),c=EyeRadiusAt(.71f);
        float left=(b-a)/.01f,right=(c-b)/.01f;
        Require(left>.9f&&left<1.1f,"Small glances retain useful spatial sensitivity.");
        Require(right>.85f&&right<1.1f&&Math.Abs(left-right)<.08f,"Soft-limit transition has no sharp speed kink.");
        float previousRadius=0,previousIncrement=.0251f;
        for(int i=1;i<=80;i++)
        {
            float radius=EyeRadiusAt(i*.025f),increment=radius-previousRadius;
            Require(increment>=-Epsilon&&increment<=.0251f,"Outward movement stays monotone, continuous and bounded in sensitivity.");
            if(i>30) Require(increment<=previousIncrement+.00002f,"Outer sensitivity decreases smoothly.");
            previousRadius=radius;previousIncrement=increment;
        }
        Require(EyeRadiusAt(1.5f)>EyeRadiusAt(1f)+.02f,"One normalized unit does not create a hard stop.");
        Require(EyeRadiusAt(20)<=1.00001f,"Very distant targets remain bounded.");
    }
    static void MonotoneReturn(bool paused)
    {
        foreach(float size in new float[] {.22f,1.7f})
        {
            var e=new GazeEngine();e.SetTarget(-size,size*.7f,true);
            GazeSnapshot original=e.Step(Frame,false),before=original;
            if(!paused)e.SetTarget(0,0,false);
            for(int i=0;i<240;i++)
            {
                GazeSnapshot after=e.Step(Frame,paused);Safe(after,"Return to rest");
                float[] av=Values(after),bv=Values(before),ov=Values(original);
                for(int j=0;j<av.Length;j++)
                {
                    Require(Math.Abs(av[j])<=Math.Abs(bv[j])+Epsilon,"All return frames move inward, including the first head frame.");
                    Require(av[j]*ov[j]>=0,"Return never overshoots or flips.");
                    if(i==0) Require(Math.Abs(av[j])>Math.Abs(ov[j])*.85f,"Pause/loss starts gently rather than snapping.");
                }
                before=after;
            }
            Neutral(before,.01f,"Returned pose");e.SetTarget(.8f,-.55f,true);
            if(paused) Neutral(Advance(e,1,true),.01f,"New input does not wake paused gaze");
            GazeSnapshot resumed=e.Step(Frame,false);Direction(resumed,.8f,-.55f,"First resume frame");
            Same(Probe(.8f,-.55f),resumed,"Resume immediately reaches the current mapped pose");
        }
    }
    static void InvalidHugeAndZeroTime()
    {
        GazeSnapshot huge=Probe(float.MaxValue,-float.MaxValue*.5f);
        Direction(huge,float.MaxValue,-float.MaxValue*.5f,"Huge finite coordinates");
        Require(Radius(huge.EyeX,huge.EyeY)>.95f,"Huge finite target remains tracked instead of becoming neutral.");
        var e=new GazeEngine();e.SetTarget(.8f,-.6f,true);
        Neutral(e.Step(0,false),Epsilon,"Initial zero-time frame");GazeSnapshot before=e.Step(Frame,false);
        e.SetTarget(-.9f,.7f,true);
        foreach(float dt in new float[] {0,-1,float.NaN,float.PositiveInfinity,float.NegativeInfinity})
            Same(before,e.Step(dt,false),"Invalid/zero elapsed time cannot advance the pose");
        Same(before,e.Step(0,true),"Zero-time pause");
        Same(Probe(-.9f,.7f),e.Step(Frame,false),"Pending target after positive elapsed time");
        foreach(float bad in new float[] {float.NaN,float.PositiveInfinity,float.NegativeInfinity})
        {
            e.SetTarget(.5f,-.4f,true);before=e.Step(Frame,false);e.SetTarget(bad,.2f,true);
            GazeSnapshot invalid=e.Step(Frame,false);Safe(invalid,"Invalid X");
            Require(Math.Abs(invalid.EyeX)<Math.Abs(before.EyeX),"Invalid X begins return to rest.");
            e.SetTarget(.2f,bad,true);Safe(e.Step(Frame,false),"Invalid Y");
        }
    }
    static void SymmetryAndReset()
    {
        for(int i=1;i<=40;i++)
        {
            float x=(float)Math.Sin(i)*2,y=(float)Math.Cos(i)*2;
            float[] a=Values(Probe(x,y)),b=Values(Probe(-x,-y));
            for(int j=0;j<a.Length;j++) Require(Math.Abs(a[j]+b[j])<Epsilon,"Opposite directions mirror one another.");
        }
        var e=new GazeEngine();e.SetTarget(.8f,-.7f,true);e.Step(Frame,false);e.Reset();
        Neutral(e.Step(0,false),Epsilon,"Reset");
        Neutral(Advance(e,3,false),Epsilon,"Reset clears stored raw target and pose");
    }
    static void Run(string name,Action test)
    {
        scenarios++;
        try {test();Console.WriteLine("PASS: "+name);}
        catch(Exception ex) {failures++;Console.Error.WriteLine("FAIL: "+name+": "+ex.Message);}
    }
    public static int Main()
    {
        Run("Immediate left and held pose",delegate {ImmediateAndHeld(-1,0);});
        Run("Immediate right and held pose",delegate {ImmediateAndHeld(1,0);});
        Run("Immediate up and held pose",delegate {ImmediateAndHeld(0,-1);});
        Run("Immediate down and held pose",delegate {ImmediateAndHeld(0,1);});
        Run("Immediate diagonal and held pose",delegate {ImmediateAndHeld(-.8f,.7f);});
        Run("Immediate reversal and latest sample",ReversalAndLatestTarget);
        Run("Stationary gaze has no tail",HoldWithoutTail);
        Run("First-frame timing independence",TimerIndependence);
        Run("Eye-led glances and gradual head support",EyeHeadCoordination);
        Run("Slow movement and center crossing",CenterAndSlowMotion);
        Run("Raw-space jitter suppression",JitterInRawSpace);
        Run("Bounded diagonals and distant direction",DiagonalAndDistantDirection);
        Run("Smooth monotone spatial boundary",SoftBoundary);
        Run("Monotone loss and immediate reacquisition",delegate {MonotoneReturn(false);});
        Run("Monotone pause and immediate resume",delegate {MonotoneReturn(true);});
        Run("Invalid, huge finite, and zero-time input",InvalidHugeAndZeroTime);
        Run("Symmetry and reset",SymmetryAndReset);
        Console.WriteLine((failures==0?"PASS":"FAIL")+": "+checks+" assertions across "+scenarios+" natural-and-immediate motion scenarios; "+failures+" failed scenarios.");
        return failures==0?0:1;
    }
}
