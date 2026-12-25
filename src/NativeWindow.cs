using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DesktopBuddy
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; public Point(int x,int y) {X=x;Y=y;} }
        [StructLayout(LayoutKind.Sequential)] public struct Size { public int X,Y; public Size(int x,int y) {X=x;Y=y;} }
        [StructLayout(LayoutKind.Sequential,Pack=1)] public struct Blend { public byte Op,Flags,Alpha,Format; }
        [StructLayout(LayoutKind.Sequential)] public struct BitmapInfo { public uint Size; public int Width,Height; public ushort Planes,BitCount; public uint Compression,SizeImage; public int XPels,YPels; public uint Used,Important,Colors; }
        [DllImport("user32.dll",SetLastError=true)] public static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr dst,ref Point position,ref Size size,IntPtr source,ref Point origin,int key,ref Blend blend,int flags);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfo info,uint usage,out IntPtr bits,IntPtr section,uint offset);
        [DllImport("user32.dll",EntryPoint="GetWindowLong")] static extern int GetLong32(IntPtr hwnd,int index);
        [DllImport("user32.dll",EntryPoint="GetWindowLongPtr")] static extern IntPtr GetLong64(IntPtr hwnd,int index);
        [DllImport("user32.dll",EntryPoint="SetWindowLong")] static extern int SetLong32(IntPtr hwnd,int index,int value);
        [DllImport("user32.dll",EntryPoint="SetWindowLongPtr")] static extern IntPtr SetLong64(IntPtr hwnd,int index,IntPtr value);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
        public static long GetStyle(IntPtr h) { return IntPtr.Size == 8 ? GetLong64(h,-20).ToInt64() : GetLong32(h,-20); }
        public static void SetStyle(IntPtr h,long value) { if(IntPtr.Size==8) SetLong64(h,-20,new IntPtr(value)); else SetLong32(h,-20,(int)value); }
    }
    internal sealed class LayerSurface : IDisposable
    {
        public Bitmap Bitmap;
        public Graphics Graphics;
        IntPtr dc,dib,old;
        readonly int width,height;
        public LayerSurface(int w,int h)
        {
            width=w;height=h; dc=Native.CreateCompatibleDC(IntPtr.Zero);
            var info=new Native.BitmapInfo { Size=40,Width=w,Height=-h,Planes=1,BitCount=32 };
            IntPtr bits; dib=Native.CreateDIBSection(dc,ref info,0,out bits,IntPtr.Zero,0);
            if(dib==IntPtr.Zero || bits==IntPtr.Zero) {Dispose();throw new Win32Exception();}
            old=Native.SelectObject(dc,dib);
            Bitmap=new Bitmap(w,h,w*4,PixelFormat.Format32bppPArgb,bits);
            Graphics=Graphics.FromImage(Bitmap);
        }
        public void Present(IntPtr h, System.Drawing.Point position)
        {
            Graphics.Flush();
            var p=new Native.Point(position.X,position.Y); var size=new Native.Size(width,height);var origin=new Native.Point(0,0);
            var blend=new Native.Blend { Op=0,Alpha=255,Format=1 };
            if(!Native.UpdateLayeredWindow(h,IntPtr.Zero,ref p,ref size,dc,ref origin,0,ref blend,2)) throw new Win32Exception();
        }
        public void Dispose()
        {
            if(Graphics!=null) {Graphics.Dispose();Graphics=null;} if(Bitmap!=null) {Bitmap.Dispose();Bitmap=null;}
            if(old!=IntPtr.Zero && dc!=IntPtr.Zero) Native.SelectObject(dc,old);
            if(dib!=IntPtr.Zero) {Native.DeleteObject(dib);dib=IntPtr.Zero;}
            if(dc!=IntPtr.Zero) {Native.DeleteDC(dc);dc=IntPtr.Zero;}
        }
    }
    public sealed class BuddyWindow : Form
    {
        readonly BuddyController app;
        readonly CharacterRenderer renderer=new CharacterRenderer();
        readonly DesktopGazeDriver interactivePose=new DesktopGazeDriver();
        LayerSurface surface;
        Point dragOrigin,windowOrigin;
        bool dragging;
        public BuddyWindow(BuddyController owner)
        {
            app=owner;Text="桌边小伙伴 · 悬浮角色";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
        }
        protected override bool ShowWithoutActivation { get {return true;} }
        protected override CreateParams CreateParams
        {
            get {var p=base.CreateParams;p.ExStyle |= 0x80000|0x80|0x08000000;if(app!=null && app.Settings.ClickThrough)p.ExStyle|=0x20;return p;}
        }
        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        public void ApplySettings()
        {
            var s=app.Settings;
            Size wanted=new Size((int)(360*s.Scale),(int)(320*s.Scale));
            if(Size!=wanted) {Size=wanted;if(surface!=null){surface.Dispose();surface=null;}}
            if(!s.HasPosition) PlaceDefault(); else Location=new Point(s.X,s.Y);
            EnsureOnScreen();
            long style=Native.GetStyle(Handle);
            Native.SetStyle(Handle,s.ClickThrough ? style|0x20 : style & ~0x20L);
            Native.SetWindowPos(Handle,s.TopMost ? new IntPtr(-1):new IntPtr(-2),0,0,0,0,0x13);
            if(s.Hidden) Hide(); else if(!Visible) Show();
        }
        public void PlaceDefault()
        {
            Rectangle area=Screen.PrimaryScreen.WorkingArea;
            Location=new Point(area.Right-Width-36,area.Bottom-Height-18);RememberPosition();
        }
        public void EnsureOnScreen()
        {
            Rectangle area=Screen.FromRectangle(Bounds).WorkingArea;
            int x=Math.Max(area.Left,Math.Min(Left,area.Right-Width));
            int y=Math.Max(area.Top,Math.Min(Top,area.Bottom-Height));
            Location=new Point(x,y);RememberPosition();
        }
        void RememberPosition() {app.Settings.X=Left;app.Settings.Y=Top;app.Settings.HasPosition=true;}
        public void UpdateInteractivePose(MotionSnapshot motion,float dt)
        {
            bool paused=app.Settings.Paused;
            Point pointer=Point.Empty;
            bool valid=!paused && app.InputListening && IsHandleCreated && GlobalPointerReader.TryRead(out pointer);
            Point origin=IsHandleCreated ? PointToScreen(Point.Empty) : Location;
            CharacterDefinition current=app.CurrentCharacter;
            PointF? face = current.Landmarks==null ? (PointF?)null : ImportedMotion.Eyes(current);
            interactivePose.Update(motion,pointer,new RectangleF(origin.X,origin.Y,ClientSize.Width,ClientSize.Height),
                valid,paused,dt,current.Kind,face);
        }
        public void Render(MotionSnapshot motion)
        {
            if(!Visible) return;
            if(surface==null) surface=new LayerSurface(Width,Height);
            var g=surface.Graphics;g.ResetTransform();g.Clear(Color.Transparent);
            g.ScaleTransform(Width/360f,Height/320f);
            renderer.Render(g,app.CurrentCharacter,motion,app.Settings.Amplitude);
            g.ResetTransform();surface.Present(Handle,Location);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(e.Button==MouseButtons.Left && !app.Settings.Locked) {dragging=true;dragOrigin=Cursor.Position;windowOrigin=Location;Capture=true;}
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if(dragging) {Point p=Cursor.Position;Location=new Point(windowOrigin.X+p.X-dragOrigin.X,windowOrigin.Y+p.Y-dragOrigin.Y);}
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(dragging) {dragging=false;Capture=false;EnsureOnScreen();app.Save();}
            if(e.Button==MouseButtons.Right) app.ShowMenu(Cursor.Position);
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x21) {m.Result=new IntPtr(3);return;}
            if(m.Msg==0x7E && IsHandleCreated) BeginInvoke((Action)delegate {EnsureOnScreen();app.Save();});
            base.WndProc(ref m);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing) {if(surface!=null)surface.Dispose();renderer.Dispose();}base.Dispose(disposing);
        }
    }
}
