using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using DesktopBuddy;

internal static class ImportTests
{
    static int checks;
    static void Check(bool ok,string label)
    {
        checks++;
        if (!ok) throw new Exception(label);
    }
    static void Invoke(object o,string method, params object[] args)
    {
        o.GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(o,args);
    }
    static T Field<T>(object o,string field)
    {
        return (T)o.GetType().GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(o);
    }
    static int Changes(CharacterRenderer renderer,CharacterDefinition c,Bitmap image,MotionSnapshot pose)
    {
        using (Bitmap a=new Bitmap(360,320))
        using (Bitmap b=new Bitmap(360,320))
        {
            using (Graphics g=Graphics.FromImage(a)) renderer.Render(g,c,new MotionSnapshot(),1,image);
            using (Graphics g=Graphics.FromImage(b)) renderer.Render(g,c,pose,1,image);
            int different=0;
            for (int y=0;y<320;y++) for (int x=0;x<360;x++)
                if (a.GetPixel(x,y)!=b.GetPixel(x,y)) different++;
            return different;
        }
    }
    static void MaskTests(string temp)
    {
        using (var white=new Bitmap(240,220,PixelFormat.Format32bppArgb))
        {
            using (var g=Graphics.FromImage(white))
            {
                g.Clear(Color.White);
                g.FillEllipse(Brushes.DarkSlateBlue,65,80,112,120);
                g.FillEllipse(Brushes.White,95,120,27,27);
            }
            string jpg=Path.Combine(temp,"drawing.jpg");
            white.Save(jpg,ImageFormat.Jpeg);
            using (var decoded=SpriteImport.Open(jpg))
            {
                Check(SpriteImport.RemoveBackground(decoded,38,null),"JPEG mask");
                Check(decoded.GetPixel(0,0).A==0 && decoded.GetPixel(108,130).A>220,"enclosed highlights");
                using (var cropped=SpriteImport.Fit(decoded))
                {
                    Check(cropped.Width<160 && cropped.Height<155,"trim");
                    Check(cropped.GetPixel(0,0).A==0,"padding");
                    Check(!SpriteImport.RemoveBackground(cropped,32,null),"preserve alpha");
                }
            }
            Check(SpriteImport.RemoveBackground(white,10,new Point(100,130)),"wand");
            Check(white.GetPixel(100,130).A==0 && white.GetPixel(0,0).A==255,"isolated selection");
            using (Graphics g=Graphics.FromImage(white)) g.Clear(Color.White);
            Check(!SpriteImport.RemoveBackground(white,35,null),"guard against removing entire image");
            using (Graphics g=Graphics.FromImage(white)) g.Clear(Color.Transparent);
            bool rejected=false;
            try { using (SpriteImport.Fit(white)) { } } catch (InvalidOperationException) { rejected=true; }
            Check(rejected,"empty mask");
        }
    }
    [STAThread] public static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        string output=Path.Combine(args[0],"test-results","import-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        MaskTests(output);
        float[] scene={.422f,.443f,.636f,.480f,.512f,.539f,.726f,.765f,.252f,.761f};
        float[] portrait={.34f,.48f,.66f,.51f,.50f,.61f};
        Check(ImportedMotion.Valid(scene) && ImportedMotion.Valid(portrait),"valid landmarks");
        Check(!ImportedMotion.Valid(new float[4]) && !ImportedMotion.Valid(null),"short input");
        Check(!ImportedMotion.Valid(new float[]{float.NaN,.3f,.5f,.3f,.4f,.6f}),"NaN");
        Check(!ImportedMotion.Valid(new float[]{.8f,.3f,.5f,.3f,.4f,.6f}),"reversed eyes");
        Check(!ImportedMotion.Valid(new float[]{.2f,.5f,.7f,.5f,.5f,.25f}),"mouth above eyes");
        string sprite=Path.Combine(args[0],"assets","models","boy.png");
        CharacterDefinition saved=null;
        using (var studio=new CharacterStudio(output,delegate(CharacterDefinition c){ saved=c; }))
        using (var renderer=new CharacterRenderer())
        {
            Invoke(studio,"LoadArtwork",sprite);
            var c=Field<CharacterDefinition>(studio,"candidate");
            var img=Field<Bitmap>(studio,"candidateImage");
            Check(img!=null && img.Width<=1024 && img.Height<=1024,"import size");
            Check(!Directory.Exists(Path.Combine(output,"characters")),"no auto save");
            Check(Changes(renderer,c,img,new MotionSnapshot{LeftTap=1})>0,"default keyboard");
            c.Landmarks=portrait;
            Check(Changes(renderer,c,img,new MotionSnapshot{MouthOpen=.8f})>0,"portrait mouth");
            Check(Changes(renderer,c,img,new MotionSnapshot{RightClick=1,MouseBlend=1})>0,"portrait mouse");
            c.Landmarks=scene;
            Invoke(studio,"RefreshImport");
            Check(!Field<Button>(studio,"handButton").Enabled,"scene hides generated hands");
            Check(Changes(renderer,c,img,new MotionSnapshot{LeftTap=1})>80,"scene keyboard");
            Check(Changes(renderer,c,img,new MotionSnapshot{MouseX=1,MouseY=.5f})>80,"scene mouse");
            Check(Changes(renderer,c,img,new MotionSnapshot{MouthOpen=.8f})>5,"scene mouth");
            Check(Changes(renderer,c,img,new MotionSnapshot{EyeX=1,BlinkAmount=1})>40,"gaze");
            Check(Changes(renderer,c,img,new MotionSnapshot{HeadX=.7f,HeadY=.5f})>100,"head");
            c.ImageOffsetX=-12;
            Field<TextBox>(studio,"nameBox").Text="测试角色";
            Invoke(studio,"AcceptCharacter");
            Check(saved!=null && File.Exists(saved.ImagePath),"saved");
        }
        var library=CharacterStudio.LoadCustom(output);
        Check(library.Count==1 && library[0].Name=="测试角色" && library[0].ImageOffsetX==-12,"load saved");
        Check(library[0].Landmarks.Length==10 && library[0].Landmarks[2]==scene[2],"landmarks survived");
        using (var renderer=new CharacterRenderer())
            Check(Changes(renderer,library[0],null,new MotionSnapshot{LeftTap=1})>80,"saved model animates");
        string file=Path.Combine(Path.GetDirectoryName(saved.ImagePath),"character.json");
        string json=File.ReadAllText(file);
        Check(!json.Contains(sprite) && !json.Contains("ImagePath"),"no source path");
        File.WriteAllText(file,json.Replace("\"Version\":2","\"Version\":1"));
        var old=CharacterStudio.LoadCustom(output);
        Check(old.Count==1 && old[0].Landmarks==null && old[0].ImageOffsetX==0,"legacy flat sprites");
        File.WriteAllText(file,json.Replace("\"Version\":2","\"Version\":999"));
        Check(CharacterStudio.LoadCustom(output).Count==0,"unsupported version skipped");
        Console.WriteLine("PASS: "+checks+" import checks.");
        return 0;
    }
}
