using System;
using System.Drawing;
using DesktopBuddy;

// Native-window integration contracts. These never acquire or inject real input.
internal static class DesktopGazeTests
{
    static int assertions, failures;
    static void Check(bool condition,string name)
    {
        assertions++;
        if(!condition) {failures++;Console.WriteLine("FAIL "+name);}
    }
    static void Near(float actual,float expected,string name)
    {
        Check(!Single.IsNaN(actual) && !Single.IsInfinity(actual) && Math.Abs(actual-expected)<.00001f,name+" actual="+actual+" expected="+expected);
    }
    static void Target(RectangleF bounds,PointF pointer,float x,float y,string name)
    {
        PointF target;
        Check(DesktopGazeDriver.TryNormalizePointer(pointer,bounds,out target),name+" valid");
        Near(target.X,x,name+" X");Near(target.Y,y,name+" Y");
    }
    static void Pose(MotionSnapshot actual,GazeSnapshot expected,string name)
    {
        Near(actual.EyeX,expected.EyeX,name+" EyeX");Near(actual.EyeY,expected.EyeY,name+" EyeY");
        Near(actual.HeadX,expected.HeadX,name+" HeadX");Near(actual.HeadY,expected.HeadY,name+" HeadY");
        Near(actual.HairX,expected.HairX,name+" HairX");Near(actual.HairY,expected.HairY,name+" HairY");
    }
    static MotionSnapshot Update(DesktopGazeDriver driver,PointF pointer,RectangleF bounds,bool valid,bool paused,float dt)
    {
        MotionSnapshot motion=new MotionSnapshot();
        driver.Update(motion,pointer,bounds,valid,paused,dt,"cat");
        return motion;
    }
    static void Coordinates()
    {
        RectangleF normal=new RectangleF(100,200,360,320);
        Target(normal,new PointF(287,342),0,0,"head anchor");
        Target(normal,new PointF(-13,342),-1,0,"left");
        Target(normal,new PointF(887,342),2,0,"far right retains direction before gaze limiting");
        Target(normal,new PointF(287,122),0,-1,"up");
        Target(normal,new PointF(287,452),0,.5f,"down");
        Target(new RectangleF(0,0,180,160),new PointF(273.5f,221),1,1,"half size denominator floors");
        Target(new RectangleF(0,0,720,640),new PointF(974,724),1,1,"double size");
        Target(new RectangleF(-1920,-1000,360,320),new PointF(-2033,-1078),-1,-1,"negative monitor origin");
        Target(new RectangleF(-100,-700,360,320),new PointF(-213,-778),-1,-1,"same relative pointer after drag");
        float sx=263/360f,sy=234/320f;
        Target(new RectangleF(-400,20,263,234),new PointF(-400+187*sx,20+142*sy),0,0,"integer-rounded native window anchor");
        PointF ignored;
        Check(!DesktopGazeDriver.TryNormalizePointer(PointF.Empty,RectangleF.Empty,out ignored),"empty client size invalid");
        Check(!DesktopGazeDriver.TryNormalizePointer(new PointF(Single.NaN,0),normal,out ignored),"NaN pointer invalid");
        Check(!DesktopGazeDriver.TryNormalizePointer(PointF.Empty,new RectangleF(0,0,Single.PositiveInfinity,320),out ignored),"infinite client size invalid");
    }
    static void PreviewParityAndPause()
    {
        RectangleF bounds=new RectangleF(-800,50,720,640);
        PointF a=CharacterRenderer.GetIllustratedFaceAnchor("cat");
        PointF anchor=new PointF(bounds.X+2*a.X,bounds.Y+2*a.Y);
        DesktopGazeDriver driver=new DesktopGazeDriver();
        GazeEngine approved=new GazeEngine();
        float[,] directions={{-1,0},{1,0},{.2f,-.4f},{0,1},{-2,1}};
        for(int i=0;i<directions.GetLength(0);i++)
        {
            float x=directions[i,0],y=directions[i,1];
            approved.SetTarget(x,y,true);
            MotionSnapshot actual=Update(driver,new PointF(anchor.X+x*600,anchor.Y+y*440),bounds,true,false,.016f);
            Pose(actual,approved.Step(.016f,false),"approved preview mapping "+i);
        }
        MotionSnapshot held=Update(driver,new PointF(anchor.X-1200,anchor.Y+440),bounds,true,false,.016f);
        for(int i=0;i<120;i++)
        {
            MotionSnapshot next=Update(driver,new PointF(anchor.X-1200,anchor.Y+440),bounds,true,false,.016f);
            Near(next.EyeX,held.EyeX,"stationary pointer hold X "+i);
            Near(next.HeadY,held.HeadY,"stationary pointer hold head Y "+i);
        }
        approved.SetTarget(0,0,false);
        MotionSnapshot lost=Update(driver,new PointF(Single.NaN,100),bounds,false,false,.016f);
        Pose(lost,approved.Step(.016f,false),"tracking loss exact preview return");
        Check(Math.Abs(lost.HeadX)>0 && Math.Abs(lost.HeadX)<Math.Abs(held.HeadX),"tracking loss returns without snapping");
        MotionSnapshot pause=new MotionSnapshot {Paused=true,LeftTap=1,RightTap=1,MouseBlend=1,MouseX=1,MouseY=1,LeftClick=1,RightClick=1,Wheel=1,Breath=1,MouthOpen=1};
        driver.Update(pause,anchor,bounds,true,true,.016f,"cat");
        approved.SetTarget(0,0,false);
        Pose(pause,approved.Step(.016f,true),"pause exact preview return");
        Check(!pause.Paused,"renderer can display gradual return while controller remains paused");
        Check(pause.LeftTap==0 && pause.RightTap==0 && pause.MouseBlend==0 && pause.MouseX==0 && pause.MouseY==0
            && pause.LeftClick==0 && pause.RightClick==0 && pause.Wheel==0 && pause.Breath==0 && pause.MouthOpen==0,"pause mutes input and audio transients");
        Check(pause.BlinkAmount==0 && !pause.Blink,"pause holds eyelids open");
        for(int i=0;i<400;i++) pause=Update(driver,anchor,bounds,true,true,.016f);
        Check(Math.Abs(pause.EyeX)<.00001 && Math.Abs(pause.HeadX)<.00001,"long pause reaches rest");
        approved.Reset();approved.SetTarget(1,0,true);
        Pose(Update(driver,new PointF(anchor.X+600,anchor.Y),bounds,true,false,.016f),approved.Step(.016f,false),"resume uses current pointer immediately");
        driver.Reset();
        MotionSnapshot reset=Update(driver,PointF.Empty,bounds,false,false,.016f);
        Check(reset.HeadX==0 && reset.EyeX==0 && reset.HeadY==0 && reset.EyeY==0,"explicit reset clears gaze");
    }
    static void BlinkAndIndependentChannels()
    {
        Near(DesktopGazeDriver.BlinkAt(0),0,"idle eye open");
        Near(DesktopGazeDriver.BlinkAt(3.69),0,"blink starts gently");
        Near(DesktopGazeDriver.BlinkAt(3.7275),.5f,"closing midpoint");
        Near(DesktopGazeDriver.BlinkAt(3.765),1,"blink maximum");
        Near(DesktopGazeDriver.BlinkAt(3.8325),.5f,"opening midpoint");
        Near(DesktopGazeDriver.BlinkAt(3.9),0,"blink finished");
        Near(DesktopGazeDriver.BlinkAt(Double.NaN),0,"invalid clock safe");
        string[] kinds={"cat","dog","rabbit","bear","boy","girl"};
        double[] offsets={.25,.90,1.55,2.20,2.85,3.50};
        for(int i=0;i<kinds.Length;i++)
        {
            DesktopGazeDriver driver=new DesktopGazeDriver();
            MotionSnapshot motion=new MotionSnapshot {Time=3.765-offsets[i],LeftTap=.7f,RightClick=.4f,MouthOpen=.6f,Breath=.3f};
            driver.Update(motion,new PointF(187,142),new RectangleF(0,0,360,320),true,false,.016f,kinds[i]);
            Near(motion.BlinkAmount,1,kinds[i]+" approved blink phase");
            Check(!motion.Blink,kinds[i]+" uses continuous eyelid");
            Near(motion.LeftTap,.7f,kinds[i]+" preserves typing");Near(motion.RightClick,.4f,kinds[i]+" preserves click");
            Near(motion.MouthOpen,.6f,kinds[i]+" preserves audio mouth");Near(motion.Breath,.3f,kinds[i]+" preserves breath");
            Near((float)DesktopGazeDriver.BlinkOffset(kinds[i]),(float)offsets[i],kinds[i]+" stable blink phase metadata");
        }
        foreach(string kind in new string[]{"custom","unknown"})
        {
            MotionSnapshot vector=new MotionSnapshot {Time=3.765,Blink=true};
            new DesktopGazeDriver().Update(vector,PointF.Empty,new RectangleF(0,0,360,320),false,false,.016f,kind);
            Check(vector.Blink,kind+" classic/imported character retains boolean blinking");
            Near(vector.BlinkAmount,0,kind+" does not get illustrated eyelid motion");
            MotionSnapshot vectorOpen=new MotionSnapshot {Time=3.765,Blink=false};
            new DesktopGazeDriver().Update(vectorOpen,PointF.Empty,new RectangleF(0,0,360,320),false,false,.016f,kind);
            Check(!vectorOpen.Blink,kind+" retains open eyelid state");
        }
    }
    static void PerCharacterFaceAnchors()
    {
        string[] kinds={"cat","dog","rabbit","bear","boy","girl"};
        RectangleF[] bounds={new RectangleF(25,50,360,320),new RectangleF(-1800,-200,720,640),new RectangleF(50,-730,263,234)};
        foreach(string kind in kinds)
        {
            PointF anchor=CharacterRenderer.GetIllustratedFaceAnchor(kind);
            Check(anchor.X>100&&anchor.X<260&&anchor.Y>60&&anchor.Y<200,kind+" has plausible face anchor within logical canvas");
            foreach(RectangleF area in bounds)
            {
                float sx=area.Width/360f,sy=area.Height/320f;
                PointF pointer=new PointF(area.X+anchor.X*sx,area.Y+anchor.Y*sy),target;
                Check(DesktopGazeDriver.TryNormalizePointer(pointer,area,anchor,out target),kind+" scaled face anchor maps");
                Near(target.X,0,kind+" own face anchor X");Near(target.Y,0,kind+" own face anchor Y");
                MotionSnapshot centered=new MotionSnapshot();
                new DesktopGazeDriver().Update(centered,pointer,area,true,false,.016f,kind);
                Near(centered.EyeX,0,kind+" own face anchor keeps pupils centered");
                Near(centered.EyeY,0,kind+" own face anchor keeps pupils level");
                Near(centered.HeadX,0,kind+" own face anchor keeps head straight");
                Near(centered.HeadY,0,kind+" own face anchor keeps head level");
                PointF moved=new PointF(pointer.X-Math.Max(180,300*sx),pointer.Y+Math.Max(150,220*sy)*.4f);
                GazeEngine expected=new GazeEngine();expected.SetTarget(-1,.4f,true);
                MotionSnapshot actual=new MotionSnapshot();
                new DesktopGazeDriver().Update(actual,moved,area,true,false,.016f,kind);
                Pose(actual,expected.Step(.016f,false),kind+" direct motion uses measured face anchor");
            }
        }
        foreach(string kind in new string[]{"custom","unknown",null})
        {
            PointF anchor=CharacterRenderer.GetIllustratedFaceAnchor(kind);
            Near(anchor.X,187,"fallback face anchor X");Near(anchor.Y,142,"fallback face anchor Y");
        }
        PointF ignored;
        Check(!DesktopGazeDriver.TryNormalizePointer(PointF.Empty,new RectangleF(0,0,360,320),new PointF(Single.NaN,142),out ignored),"invalid custom anchor is rejected");
    }
    static int Main()
    {
        Coordinates();PreviewParityAndPause();BlinkAndIndependentChannels();PerCharacterFaceAnchors();
        Console.WriteLine((failures==0 ? "PASS" : "FAIL")+" desktop gaze: "+assertions+" assertions, "+failures+" failures.");
        return failures==0 ? 0 : 1;
    }
}
