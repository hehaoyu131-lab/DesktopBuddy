using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DesktopBuddy;

// Validate the distributed executable and approved PNGs together. This neither
// records audio nor injects input; live capture remains a separate acceptance check.
internal static class AllIllustratedCharactersTests
{
    const int W=360,H=320;
    static readonly Rectangle All=new Rectangle(0,0,W,H);
    static readonly string[] Kinds={"cat","dog","rabbit","bear","boy","girl"};
    static int assertions;
    static void Check(bool result,string message){assertions++;if(!result)throw new Exception(message);}
    static byte[] Digest(Stream stream){using(SHA256 sha=SHA256.Create())return sha.ComputeHash(stream);}
    static bool Same(byte[] a,byte[] b){if(a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;return true;}
    static int[] Pixels(Bitmap bitmap)
    {
        int[] result=new int[W*H];BitmapData bits=bitmap.LockBits(All,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try {for(int y=0;y<H;y++)Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),result,y*W,W);}
        finally {bitmap.UnlockBits(bits);}return result;
    }
    static int[] Render(CharacterRenderer renderer,string kind,MotionSnapshot pose,float amplitude)
    {
        using(Bitmap bitmap=new Bitmap(W,H,PixelFormat.Format32bppPArgb))
        {using(Graphics g=Graphics.FromImage(bitmap))renderer.Render(g,new CharacterDefinition {Kind=kind,Id=kind},pose,amplitude);return Pixels(bitmap);}
    }
    static int[] Approved(string path)
    {
        using(Image original=Image.FromFile(path))using(Bitmap bitmap=new Bitmap(W,H,PixelFormat.Format32bppPArgb))
        {
            float scale=Math.Min(348f/original.Width,308f/original.Height);
            RectangleF bounds=new RectangleF((W-original.Width*scale)/2,(H-original.Height*scale)/2,original.Width*scale,original.Height*scale);
            using(Graphics g=Graphics.FromImage(bitmap))
            {
                g.CompositingMode=CompositingMode.SourceCopy;g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(original,bounds,new RectangleF(0,0,original.Width,original.Height),GraphicsUnit.Pixel);
            }
            return Pixels(bitmap);
        }
    }
    static int Alpha(int value){return (int)((uint)value>>24);}
    static int Difference(int[] a,int[] b,Rectangle area,int tolerance)
    {
        int count=0;
        for(int y=area.Top;y<area.Bottom;y++)for(int x=area.Left;x<area.Right;x++)
        {
            int left=a[y*W+x],right=b[y*W+x];if(Alpha(left)==0&&Alpha(right)==0)continue;
            int delta=Math.Abs(Alpha(left)-Alpha(right))+Math.Abs(((left>>16)&255)-((right>>16)&255))+Math.Abs(((left>>8)&255)-((right>>8)&255))+Math.Abs((left&255)-(right&255));
            if(delta>tolerance)count++;
        }
        return count;
    }
    static Rectangle TableEdge(int[] pixels)
    {
        int bottom=0;for(int y=0;y<H;y++)for(int x=0;x<W;x++)if(Alpha(pixels[y*W+x])>128)bottom=y;
        return new Rectangle(0,Math.Max(0,bottom-8),W,Math.Min(9,bottom+1));
    }
    static int NewInteriorHoles(int[] rest,int[] frame)
    {
        int holes=0;
        // A fully opaque 13 x 13 neighbourhood has no intentional transparency
        // to expose. Allow the approved six-pixel silhouette motion while
        // catching missing pixels in the solid face/torso interior.
        for(int y=6;y<H-6;y++)for(int x=6;x<W-6;x++)
        {
            if(Alpha(frame[y*W+x])>=8)continue;bool solid=true;
            for(int dy=-6;dy<=6&&solid;dy++)for(int dx=-6;dx<=6;dx++)if(Alpha(rest[(y+dy)*W+x+dx])<248){solid=false;break;}
            if(solid)holes++;
        }
        return holes;
    }
    static void CheckCharacter(CharacterRenderer renderer,string kind,string project)
    {
        Check(CharacterRenderer.IsIllustrated(kind),kind+": built-in must use the full illustrated rig.");
        Check(renderer.GetIllustratedModelStatus(kind)==null,kind+": embedded model must load.");
        string path=Path.Combine(project,"assets","models",kind+".png");
        using(Stream asset=File.OpenRead(path))using(Stream embedded=typeof(CharacterRenderer).Assembly.GetManifestResourceStream("DesktopBuddy.Models."+kind+".png"))
        {Check(embedded!=null,kind+": offline executable must embed its model.");Check(Same(Digest(asset),Digest(embedded)),kind+": compiled asset must match the distributed approved PNG byte-for-byte.");}
        int[] rest=Render(renderer,kind,new MotionSnapshot(),1),approved=Approved(path);
        Rectangle mouth=MouthRig.GetLocalBounds(kind,renderer.GetIllustratedModelBounds(kind));
        int approvedChanges=Difference(rest,approved,All,8);
        Check(approvedChanges==0,kind+": the approved closed-mouth rest artwork must remain intact (changed="+approvedChanges+").");
        int opaque=0;for(int i=0;i<rest.Length;i++)if(Alpha(rest[i])>128)opaque++;
        Check(opaque>8000&&opaque<W*H*.85,kind+": visible illustration with transparent surroundings.");
        for(int y=0;y<6;y++)for(int x=0;x<6;x++)Check(Alpha(rest[y*W+x])==0&&Alpha(rest[y*W+W-1-x])==0&&Alpha(rest[(H-1-y)*W+x])==0&&Alpha(rest[(H-1-y)*W+W-1-x])==0,kind+": canvas corners transparent.");

        MotionSnapshot[] inputs={
            new MotionSnapshot {LeftTap=1},new MotionSnapshot {RightTap=1},
            new MotionSnapshot {MouseBlend=1,MouseX=.8f,MouseY=-.6f},
            new MotionSnapshot {MouseBlend=1,LeftClick=1},new MotionSnapshot {MouseBlend=1,RightClick=1},
            new MotionSnapshot {MouseBlend=1,Wheel=1},new MotionSnapshot {MouseBlend=1,Wheel=-1},
            new MotionSnapshot {BlinkAmount=1},new MotionSnapshot {Breath=1},
            new MotionSnapshot {EyeX=-1},new MotionSnapshot {EyeX=1},
            new MotionSnapshot {HeadX=-.8f,HeadY=.65f,EyeX=-.8f,EyeY=.65f},
            new MotionSnapshot {HeadX=.8f,HeadY=-.65f,EyeX=.8f,EyeY=-.65f},
            new MotionSnapshot {MouthOpen=.22f},new MotionSnapshot {MouthOpen=.60f},
            new MotionSnapshot {LeftTap=.8f,MouseBlend=1,MouseX=.6f,LeftClick=.7f,MouthOpen=.60f,HeadX=-.4f,HeadY=.3f,EyeX=-.6f,EyeY=.3f}
        };
        string[] labels={"keyboard A","keyboard B","mouse motion","left click","right click","wheel up","wheel down","blink","breath","eyes left","eyes right","look down-left","look up-right","soft speech","normal speech","simultaneous input"};
        int[][] frames=new int[inputs.Length][];Rectangle table=TableEdge(rest);
        Console.Write(kind+" changes:");
        for(int i=0;i<inputs.Length;i++)
        {
            frames[i]=Render(renderer,kind,inputs[i],1);int changes=Difference(rest,frames[i],All,24);Console.Write(" "+changes);
            Check(changes>8,kind+": "+labels[i]+" must be visibly animated.");
            Check(Difference(rest,frames[i],table,8)==0,kind+": "+labels[i]+" must keep the table base fixed.");
            if(i>=9&&i<=14)
            {
                Check(Difference(rest,frames[i],new Rectangle(0,270,W,50),8)==0,kind+": gaze/voice must not move the desk.");
                Check(Difference(rest,frames[i],new Rectangle(145,225,85,25),8)==0,kind+": gaze/voice must not move the central torso.");
                if(i!=11&&i!=12)Check(Difference(rest,frames[i],new Rectangle(0,225,W,95),8)==0,kind+": pupils/voice must not move hands or peripherals.");
            }
            // Scan a combined extreme pose as well as each separate input. Edge
            // shifts are expected; a missing opaque interior is not.
            Check(NewInteriorHoles(rest,frames[i])==0,kind+": "+labels[i]+" must not detach solid interior pixels.");
        }
        Console.WriteLine();
        Check(Difference(frames[3],frames[4],All,24)>8,kind+": left/right buttons have distinct feedback.");
        Check(Difference(frames[5],frames[6],All,24)>8,kind+": scroll directions have distinct feedback.");
        Check(Difference(frames[9],frames[10],All,24)>8,kind+": pupils follow both directions.");
        Check(Difference(frames[13],frames[14],mouth,8)>8,kind+": quiet/normal voice have distinct mouth openings.");
        Check(Difference(rest,frames[14],All,8)==Difference(rest,frames[14],mouth,8),kind+": audio changes only the mouth region.");
        Check(Difference(rest,frames[0],new Rectangle(0,190,160,130),8)==0,kind+": keyboard pulse must not drive mouse-side hand.");
        Check(Difference(rest,frames[2],new Rectangle(200,205,160,115),8)==0,kind+": mouse motion must not drive keyboard-side hand.");

        MotionSnapshot busy=new MotionSnapshot {LeftTap=1,RightTap=1,MouseBlend=1,MouseX=1,MouseY=-1,LeftClick=1,RightClick=1,Wheel=1,Breath=1,BlinkAmount=1,EyeX=1,EyeY=-1,HeadX=.8f,HeadY=-.8f,MouthOpen=.72f,Time=100};
        Check(Difference(rest,Render(renderer,kind,busy,0),All,0)==0,kind+": zero animation amplitude restores exact rest.");
        busy.Paused=true;
        Check(Difference(rest,Render(renderer,kind,busy,1),All,0)==0,kind+": pause restores exact rest.");
        Check(Difference(rest,Render(renderer,kind,new MotionSnapshot {Time=999},1),All,0)==0,kind+": time alone does not fake keyboard, mouse or speech.");
        Check(Difference(rest,Render(renderer,kind,new MotionSnapshot(),1),All,0)==0,kind+": rest returns exactly after all motions.");
    }
    static void CheckSwitching(CharacterRenderer renderer)
    {
        using(CharacterRenderer reference=new CharacterRenderer())
        foreach(string kind in Kinds)
        {
            MotionSnapshot talk=new MotionSnapshot {MouthOpen=.6f,EyeX=-.4f,HeadX=-.2f};
            int[] speaking=Render(reference,kind,talk,1),rest=Render(reference,kind,new MotionSnapshot(),1);
            foreach(string other in Kinds)
            {
                Render(renderer,kind,talk,1);Render(renderer,other,new MotionSnapshot {MouthOpen=.72f,LeftTap=.7f},1);
                Check(Difference(rest,Render(renderer,kind,new MotionSnapshot(),1),All,0)==0,kind+": silence correct after returning from "+other);
                Check(Difference(speaking,Render(renderer,kind,talk,1),All,0)==0,kind+": voice and gaze work after returning from "+other);
            }
        }
    }
    public static int Main(string[] args)
    {
        try
        {
            if(args.Length!=1)throw new ArgumentException("Usage: AllIllustratedCharactersTests.exe <DesktopBuddy project>");
            Check(Characters.BuiltIn().Count==6,"Exactly six built-in characters.");
            Check(typeof(Characters).Assembly.GetManifestResourceNames().Length==6,"Unexpected embedded file.");
            using(CharacterRenderer renderer=new CharacterRenderer())
            {foreach(string kind in Kinds)CheckCharacter(renderer,kind,Path.GetFullPath(args[0]));CheckSwitching(renderer);}
            Console.WriteLine("PASS: "+assertions+" all-character illustration assertions.");return 0;
        }
        catch(Exception error){Console.Error.WriteLine("FAIL AllIllustratedCharactersTests: "+error);return 1;}
    }
}
