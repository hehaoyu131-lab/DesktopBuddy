using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace DesktopBuddy
{
    internal sealed class SpriteEditor : Form
    {
        sealed class Surface : Panel
        {
            public Surface() { DoubleBuffered=true; ResizeRedraw=true; Dock=DockStyle.Fill; Cursor=Cursors.Cross; }
        }

        readonly Surface surface=new Surface();
        readonly Label hint=new Label { AutoSize=false, Dock=DockStyle.Fill, TextAlign=ContentAlignment.MiddleLeft };
        readonly Button done=new Button { Width=132, Height=34, FlatStyle=FlatStyle.Flat, ForeColor=Color.White, BackColor=Color.FromArgb(95,87,195) };
        readonly List<Bitmap> undo=new List<Bitmap>();
        readonly List<PointF> marks=new List<PointF>();
        readonly Stack<PointF[]> history=new Stack<PointF[]>();
        readonly Bitmap original;
        readonly int count;
        readonly string[] labels={"画面左边的瞳孔","画面右边的瞳孔","嘴巴中心","敲键盘的手掌","握鼠标的手掌"};
        readonly ComboBox tool=new ComboBox { Width=136, DropDownStyle=ComboBoxStyle.DropDownList };
        readonly NumericUpDown amount=new NumericUpDown { Minimum=3,Maximum=110,Value=32,Width=68 };
        readonly Label sizeLabel=new Label { AutoSize=true,Margin=new Padding(6,7,2,2) };
        readonly Button back=new Button { Text="撤销", Width=66, Height=29 };
        Bitmap image, result;
        Point start, previous;
        Rectangle crop;
        bool dragging;
        int selected=-1;
        public float[] Marks { get; private set; }
        public Bitmap TakeResult() { Bitmap value=result; result=null; return value; }

        public SpriteEditor(Bitmap source,int required,float[] preset,Bitmap current=null)
        {
            original=source; count=required;
            image=(Bitmap)(current ?? source).Clone();
            Text=count>0 ? "标记动作位置" : "调整插画";
            Font=new Font("Microsoft YaHei UI",9.5f);
            AutoScaleMode=AutoScaleMode.Dpi;
            StartPosition=FormStartPosition.CenterParent;
            BackColor=Color.White; ForeColor=Color.FromArgb(49,57,80);
            ClientSize=new Size(740,605); MinimumSize=new Size(535,390);
            ShowInTaskbar=false; KeyPreview=true;
            var grid=new TableLayoutPanel { Dock=DockStyle.Fill, Padding=new Padding(14), RowCount=3,ColumnCount=1 };
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute,50));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute,60));
            var top=new FlowLayoutPanel { Dock=DockStyle.Fill,WrapContents=false,AutoScroll=true };
            if (count==0)
            {
                tool.Items.AddRange(new object[]{"点去底色","框选保留区域","橡皮擦"});
                tool.SelectedIndexChanged+=delegate { UpdateHint(); };
                tool.SelectedIndex=0;
                top.Controls.Add(tool); top.Controls.Add(sizeLabel); top.Controls.Add(amount);
                var auto=new Button{Text="自动去底",Width=98,Height=29};
                auto.Click+=delegate { SaveStep(); if (!SpriteImport.RemoveBackground(image,(int)amount.Value,null))
                    { Undo(); hint.Text="未识别出统一底色。请选择「点去底色」并点击背景。"; } surface.Invalidate(); };
                top.Controls.Add(auto);
            }
            else
            {
                if (preset!=null && preset.Length==count*2)
                    for(int i=0;i<preset.Length;i+=2) marks.Add(new PointF(preset[i],preset[i+1]));
                top.Controls.Add(new Label { Text=count==5 ? "双眼  →  嘴巴  →  键盘手  →  鼠标手" : "按画面从左到右点双眼，再点嘴巴",
                    AutoSize=true, Font=new Font(Font.FontFamily,11,FontStyle.Bold), Margin=new Padding(2,5,18,0) });
            }
            back.Click+=delegate { Undo(); };
            var reset=new Button{Text=count==0?"恢复原图":"重新标点",Width=98,Height=29};
            reset.Click+=delegate
            {
                if (count==0) { SaveStep(); image.Dispose(); image=(Bitmap)original.Clone(); }
                else if(marks.Count>0) { history.Push(marks.ToArray()); marks.Clear(); }
                surface.Invalidate(); UpdateHint();
            };
            top.Controls.Add(back); top.Controls.Add(reset);
            grid.Controls.Add(top,0,0);
            grid.Controls.Add(surface,0,1);
            surface.Paint+=PaintSurface;
            surface.MouseDown+=BeginEdit;
            surface.MouseMove+=UpdateEdit;
            surface.MouseUp+=EndEdit;
            surface.MouseCaptureChanged+=delegate { if(!surface.Capture){dragging=false;selected=-1;crop=Rectangle.Empty;surface.Invalidate();} };
            var bottom=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Padding=new Padding(0,6,0,0) };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,146));
            done.Text=count==0 ? "应用并预览" : "试试动作";
            done.Click+=delegate { Finish(); };
            bottom.Controls.Add(hint,0,0); bottom.Controls.Add(done,1,0);
            grid.Controls.Add(bottom,0,2); Controls.Add(grid);
            KeyDown+=delegate(object sender,KeyEventArgs e)
            {
                if (e.KeyCode==Keys.Escape) DialogResult=DialogResult.Cancel;
                if (e.Control && e.KeyCode==Keys.Z) { Undo(); e.SuppressKeyPress=true; }
            };
            UpdateHint();
        }

        void UpdateHint()
        {
            back.Enabled=count>0 ? history.Count>0 || marks.Count>0 : undo.Count>0;
            done.Enabled=count==0 || marks.Count==count;
            if (count>0)
            {
                hint.Text=marks.Count<count ? String.Format("第 {0} / {1} 步    点击{2}。标错了可以拖动圆点。",marks.Count+1,count,labels[marks.Count])
                    : "拖动圆点微调位置。确认后可在右侧预览动作。";
                return;
            }
            amount.Enabled=tool.SelectedIndex!=1;
            sizeLabel.Text=tool.SelectedIndex==2 ? "笔刷大小" : "颜色容差";
            hint.Text=tool.SelectedIndex==0 ? "点击要去掉的背景。颜色相近时调低容差，残留较多时调高。"
                : tool.SelectedIndex==1 ? "拖出一个框，仅保留框内的部分。头像建议框到脖子或肩膀。"
                : "按住鼠标擦掉多余部分。Ctrl + Z 可撤销，原始文件不会被修改。";
        }
        void Finish()
        {
            if (count==0)
            {
                try { result=SpriteImport.Fit(image); }
                catch(InvalidOperationException ex) { hint.Text=ex.Message; return; }
            }
            else
            {
                Marks=new float[count*2];
                for(int i=0;i<count;i++) { Marks[2*i]=marks[i].X; Marks[2*i+1]=marks[i].Y; }
                if (!ImportedMotion.Valid(Marks))
                {
                    hint.Text="请检查左右眼顺序、嘴巴是否在眼睛下方，双手是否分开。拖动标点可修正。";
                    return;
                }
            }
            DialogResult=DialogResult.OK;
        }

        void SaveStep()
        {
            if (undo.Count>=10) { undo[0].Dispose(); undo.RemoveAt(0); }
            undo.Add((Bitmap)image.Clone()); back.Enabled=true;
        }
        void Undo()
        {
            if (count>0 && history.Count>0) { marks.Clear(); marks.AddRange(history.Pop()); }
            else if (count>0 && marks.Count>0) marks.RemoveAt(marks.Count-1);
            if (count==0 && undo.Count>0) { image.Dispose(); image=undo[undo.Count-1]; undo.RemoveAt(undo.Count-1); }
            UpdateHint(); surface.Invalidate();
        }
        Rectangle Area()
        {
            float scale=Math.Max(.01f,Math.Min((surface.Width-16f)/image.Width,(surface.Height-16f)/image.Height));
            int w=Math.Max(1,(int)(image.Width*scale)), h=Math.Max(1,(int)(image.Height*scale));
            return new Rectangle((surface.Width-w)/2,(surface.Height-h)/2,w,h);
        }
        Point Pixel(Point at)
        {
            Rectangle r=Area();
            return new Point(Math.Max(0,Math.Min(image.Width-1,(at.X-r.Left)*image.Width/r.Width)),
                Math.Max(0,Math.Min(image.Height-1,(at.Y-r.Top)*image.Height/r.Height)));
        }
        PointF Fraction(Point p) { return new PointF((p.X+.5f)/image.Width,(p.Y+.5f)/image.Height); }
        Point LocationOf(PointF f)
        {
            Rectangle r=Area();
            return new Point((int)(r.X+f.X*r.Width),(int)(r.Y+f.Y*r.Height));
        }

        void BeginEdit(object sender,MouseEventArgs e)
        {
            if (e.Button!=MouseButtons.Left || !Area().Contains(e.Location)) return;
            Point p=Pixel(e.Location);
            if (count>0)
            {
                selected=-1;
                for(int i=0;i<marks.Count;i++)
                {
                    Point at=LocationOf(marks[i]);
                    if (Math.Abs(at.X-e.X)<10 && Math.Abs(at.Y-e.Y)<10) { selected=i; break; }
                }
                if (selected>=0 || marks.Count<count) history.Push(marks.ToArray());
                if (selected<0 && marks.Count<count) { selected=marks.Count; marks.Add(Fraction(p)); }
                if (selected<0) return;
            }
            else if (tool.SelectedIndex==0)
            {
                SaveStep();
                if(!SpriteImport.RemoveBackground(image,(int)amount.Value,p)) Undo();
                surface.Invalidate(); return;
            }
            else if (tool.SelectedIndex==2) { SaveStep(); Erase(p,p); }
            start=previous=p;
            surface.Capture=true; dragging=true; UpdateHint(); surface.Invalidate();
        }
        void Erase(Point a,Point b)
        {
            int d=(int)amount.Value;
            using (Graphics g=Graphics.FromImage(image))
            using (var pen=new Pen(Color.Transparent,d))
            {
                g.CompositingMode=CompositingMode.SourceCopy; g.SmoothingMode=SmoothingMode.AntiAlias;
                pen.StartCap=pen.EndCap=LineCap.Round;
                g.DrawLine(pen,a,b);
                g.FillEllipse(Brushes.Transparent,b.X-d/2,b.Y-d/2,d,d);
            }
        }
        void UpdateEdit(object sender,MouseEventArgs e)
        {
            if (!dragging) return;
            Point p=Pixel(e.Location);
            if (count>0) marks[selected]=Fraction(p);
            else if(tool.SelectedIndex==1) crop=Rectangle.FromLTRB(Math.Min(start.X,p.X),Math.Min(start.Y,p.Y),Math.Max(start.X,p.X)+1,Math.Max(start.Y,p.Y)+1);
            else if(tool.SelectedIndex==2) Erase(previous,p);
            previous=p; surface.Invalidate();
        }
        void EndEdit(object sender,MouseEventArgs e)
        {
            if (!dragging) return;
            UpdateEdit(sender,e);
            dragging=false;
            if (count==0 && tool.SelectedIndex==1 && crop.Width>=32 && crop.Height>=32)
            {
                SaveStep(); Bitmap next=image.Clone(crop,PixelFormat.Format32bppArgb);
                image.Dispose(); image=next;
            }
            crop=Rectangle.Empty; surface.Capture=false; selected=-1;
            UpdateHint(); surface.Invalidate();
        }
        void PaintSurface(object sender,PaintEventArgs e)
        {
            Graphics g=e.Graphics; g.Clear(Color.FromArgb(239,242,248)); Rectangle r=Area();
            using (var brush=new HatchBrush(HatchStyle.LargeCheckerBoard,Color.FromArgb(237,239,245),Color.White)) g.FillRectangle(brush,r);
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(image,r);
            if (!crop.IsEmpty)
            {
                var select=new Rectangle(r.X+crop.X*r.Width/image.Width,r.Y+crop.Y*r.Height/image.Height,
                    crop.Width*r.Width/image.Width,crop.Height*r.Height/image.Height);
                using (var outside=new Region(r))
                using (var shade=new SolidBrush(Color.FromArgb(110,21,23,43)))
                { outside.Exclude(select); g.FillRegion(shade,outside); }
                g.DrawRectangle(Pens.MediumSlateBlue,select);
            }
            g.SmoothingMode=SmoothingMode.AntiAlias;
            for (int i=0;i<marks.Count;i++)
            {
                Point c=LocationOf(marks[i]);
                g.FillEllipse(Brushes.White,c.X-10,c.Y-10,20,20);
                g.FillEllipse(Brushes.DarkSlateBlue,c.X-9,c.Y-9,18,18);
                TextRenderer.DrawText(g,(i+1).ToString(),Font,new Rectangle(c.X-11,c.Y-11,22,22),
                    Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach(Bitmap b in undo) b.Dispose();
                undo.Clear();
                if (image!=null) { image.Dispose(); image=null; }
                if (result!=null) { result.Dispose(); result=null; }
            }
            base.Dispose(disposing);
        }
    }
}
