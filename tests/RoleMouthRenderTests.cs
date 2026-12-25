using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using DesktopBuddy;

// Exercise the distributed renderer across real character changes. This tests
// cache ownership and the mouth signal after a return, independent of capture.
internal static class RoleMouthRenderTests
{
    static int assertions;
    static void Check(bool value,string message)
    {
        assertions++;
        if(!value)throw new Exception(message);
    }
    static int[] Render(CharacterRenderer renderer,CharacterDefinition character,MotionSnapshot motion)
    {
        using(Bitmap image=new Bitmap(360,320,PixelFormat.Format32bppPArgb))
        {
            using(Graphics graphics=Graphics.FromImage(image))renderer.Render(graphics,character,motion,1);
            BitmapData data=image.LockBits(new Rectangle(0,0,360,320),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            try
            {
                int[] result=new int[360*320];
                Marshal.Copy(data.Scan0,result,0,result.Length);
                return result;
            }
            finally {image.UnlockBits(data);}
        }
    }
    static bool Same(int[] first,int[] second)
    {
        for(int i=0;i<first.Length;i++)if(first[i]!=second[i])return false;
        return true;
    }
    public static int Main()
    {
        try
        {
            using(CharacterRenderer shared=new CharacterRenderer())
            using(CharacterRenderer direct=new CharacterRenderer())
            {
                foreach(CharacterDefinition original in Characters.BuiltIn())
                {
                    if(!CharacterRenderer.IsIllustrated(original.Kind))continue;
                    int[] rest=Render(direct,original,new MotionSnapshot());
                    int[] soft=Render(direct,original,new MotionSnapshot {MouthOpen=.24f});
                    int[] normal=Render(direct,original,new MotionSnapshot {MouthOpen=.60f});
                    int[] following=Render(direct,original,new MotionSnapshot {MouthOpen=.60f,HeadX=-.4f,HeadY=.3f,EyeX=-.65f,EyeY=.2f});
                    Check(!Same(rest,soft)&&!Same(soft,normal),original.Kind+" has distinct quiet, soft and normal mouth poses");
                    foreach(CharacterDefinition alternate in Characters.BuiltIn())
                    {
                        // Leave with an open mouth, switch away (including unsupported
                        // models), then resume through several real voice values.
                        Render(shared,original,new MotionSnapshot {MouthOpen=.60f});
                        Render(shared,alternate,new MotionSnapshot {MouthOpen=.60f,LeftTap=.7f});
                        Check(Same(rest,Render(shared,original,new MotionSnapshot())),original.Kind+" returns closed after "+alternate.Kind);
                        Check(Same(soft,Render(shared,original,new MotionSnapshot {MouthOpen=.24f})),original.Kind+" soft voice resumes after "+alternate.Kind);
                        Check(Same(normal,Render(shared,original,new MotionSnapshot {MouthOpen=.60f})),original.Kind+" normal voice resumes after "+alternate.Kind);
                        Check(Same(normal,Render(shared,original,new MotionSnapshot {MouthOpen=.60f})),original.Kind+" cached voice remains correct after "+alternate.Kind);
                        Check(Same(following,Render(shared,original,new MotionSnapshot {MouthOpen=.60f,HeadX=-.4f,HeadY=.3f,EyeX=-.65f,EyeY=.2f})),original.Kind+" speaking while following remains correct after "+alternate.Kind);
                        Check(Same(rest,Render(shared,original,new MotionSnapshot {MouthOpen=.60f,Paused=true})),original.Kind+" pause closes mouth after "+alternate.Kind);
                        Check(Same(normal,Render(shared,original,new MotionSnapshot {MouthOpen=.60f})),original.Kind+" unpause restores mouth after "+alternate.Kind);
                        Check(Same(rest,Render(shared,original,new MotionSnapshot())),original.Kind+" silence restores rest after "+alternate.Kind);
                    }
                }
            }
            Console.WriteLine("PASS RoleMouthRenderTests: "+assertions+" actual-render switch/return assertions.");
            return 0;
        }
        catch(Exception error){Console.Error.WriteLine("FAIL RoleMouthRenderTests: "+error);return 1;}
    }
}
