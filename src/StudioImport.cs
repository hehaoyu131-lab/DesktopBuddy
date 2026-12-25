using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DesktopBuddy
{
    public sealed partial class CharacterStudio
    {
        private TabControl tabs;
        private Control importTools;
        private Label importHelp;
        private Button editArt, facePoints, scenePoints, resetPose;
        private Bitmap rawArt;
        private bool moving;
        private Point start;
        private float startX, startY;

        private TabPage BuildImportTab()
        {
            var tab = new TabPage("导入 Q 版图") { BackColor = Color.White, Padding = new Padding(17,14,12,8) };
            var flow = VerticalFlow();
            importTools=flow;
            flow.Controls.Add(Paragraph("已有插画，直接拖进来",13,true));
            importButton = MakeButton("选择图片   ·   PNG / JPG", true);
            importButton.Click += delegate { ChooseCharacter(); };
            flow.Controls.Add(importButton);
            importHelp=Paragraph("推荐正面头像或半身像。会自动处理纯色底、裁掉透明留白，再配上身体、手臂和键鼠。");
            flow.Controls.Add(importHelp);
            editArt=MakeButton("裁剪 / 去背景 / 擦除多余部分",false);
            editArt.Click += delegate { EditSource(); };
            flow.Controls.Add(editArt);
            flow.Controls.Add(Paragraph("按画面添加动作",11,true));
            facePoints=MakeButton("头像或半身   ·   点 3 处加表情",false);
            facePoints.Click += delegate { Mark(false); };
            scenePoints=MakeButton("图里已有键鼠   ·   点 5 处让双手动起来",false);
            scenePoints.Click += delegate { Mark(true); };
            resetPose=MakeButton("恢复默认大小和位置",false);
            resetPose.Click += delegate
            {
                if (candidate.Landmarks!=null) { candidate.Landmarks=null; RefreshImport(); }
                Centre();
                SetStatus("已恢复默认桌面和动作。",false);
            };
            flow.Controls.Add(facePoints);
            flow.Controls.Add(scenePoints);
            flow.Controls.Add(resetPose);
            flow.Controls.Add(Paragraph("拖动右侧预览可调整位置，滚轮可缩放。标好双眼和嘴后可跟随视线、眨眼和动嘴，声音开关在设置里。"));
            tab.Controls.Add(flow);
            return tab;
        }

        private void EnableImport()
        {
            AllowDrop=true;
            DragEnter += delegate(object sender,DragEventArgs e)
            {
                e.Effect=generating==null && e.Data.GetDataPresent(DataFormats.FileDrop)
                    ? DragDropEffects.Copy : DragDropEffects.None;
            };
            DragDrop += delegate(object sender,DragEventArgs e)
            {
                if (generating!=null) return;
                string[] files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files==null || files.Length!=1) { SetStatus("一次请只拖入一张 PNG 或 JPG 图片。",true); return; }
                tabs.SelectedIndex=0;
                LoadArtwork(files[0]);
            };
            canvas.MouseDown += delegate(object sender,MouseEventArgs e)
            {
                if (candidateImage==null || e.Button!=MouseButtons.Left || generating!=null) return;
                canvas.Focus(); canvas.Capture=true; moving=true; start=e.Location;
                startX=candidate.ImageOffsetX; startY=candidate.ImageOffsetY;
            };
            canvas.MouseMove += delegate(object sender,MouseEventArgs e)
            {
                if (!moving || !canvas.Capture) return;
                float scale=Math.Max(.01f,Math.Min(canvas.Width/360f,canvas.Height/320f));
                candidate.ImageOffsetX=Math.Max(-55,Math.Min(55,startX+(e.X-start.X)/scale));
                offsetBox.Value=(decimal)Math.Round(Math.Max(-45,Math.Min(35,startY+(e.Y-start.Y)/scale)));
                canvas.Invalidate();
            };
            canvas.MouseUp += delegate { moving=false; canvas.Capture=false; canvas.Invalidate(); };
            canvas.MouseCaptureChanged += delegate { if (!canvas.Capture) moving=false; };
            canvas.MouseWheel += delegate(object sender,MouseEventArgs e)
            {
                if (candidateImage!=null && generating==null)
                    scaleBox.Value=Math.Max(60,Math.Min(140,scaleBox.Value+Math.Sign(e.Delta)*5));
            };
            RefreshImport();
            SetStatus("导入在本机完成。原图不会被修改或上传。",false);
        }

        private void RefreshImport()
        {
            bool ready=candidateImage!=null;
            bool marked=ready && candidate.Landmarks!=null;
            editArt.Enabled=facePoints.Enabled=scenePoints.Enabled=resetPose.Enabled=ready;
            bodyButton.Enabled=handButton.Enabled=ready && !ImportedMotion.Desk(candidate);
            canvas.Cursor=ready ? Cursors.SizeAll : Cursors.Default;
            resetPose.Text=marked ? "取消标点，恢复默认桌面" : "恢复默认大小和位置";
            if (previewMode.SelectedIndex==4) previewMode.SelectedIndex=3;
            if (previewMode.Items.Count>4) previewMode.Items.RemoveAt(4);
            if (marked) previewMode.Items.Add("表情 / 模拟说话");
            previewMode.SelectedIndex=3;
            if (ready)
            {
                importButton.Text="换一张图   ·   PNG / JPG";
                importHelp.Text=ImportedMotion.Desk(candidate)
                    ? "整图模式。保留你画的桌面和双手，试试右侧的键鼠动作。点下方按钮可重新标记。"
                    : (marked ? "已绑定双眼和嘴。可在右侧切换动作，或重新标记。"
                    : "已配好键鼠，可以直接保存。全身图建议裁到肩部，多余手臂可擦掉。画里已有键鼠就选下方整图模式。");
            }
            canvas.Invalidate();
        }

        private void Centre()
        {
            candidate.ImageOffsetX=0;
            scaleBox.Value=100; offsetBox.Value=0;
            canvas.Invalidate();
        }

        private void Mark(bool scene)
        {
            if (candidateImage==null || generating!=null) return;
            using (var dialog=new SpriteEditor(candidateImage,scene ? 5 : 3,candidate.Landmarks))
            {
                if (dialog.ShowDialog(this)!=DialogResult.OK) return;
                candidate.Landmarks=dialog.Marks;
                Centre(); RefreshImport();
                if (!scene) previewMode.SelectedIndex=4;
                SetStatus("已绑定动作。说话预览用模拟音量，保存后跟随设置里的麦克风开关。",false);
            }
        }

        private void ChooseCharacter()
        {
            using (var dialog=new OpenFileDialog {Title="选择一张 Q 版图",Filter="插画 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",CheckFileExists=true})
                if (dialog.ShowDialog(this)==DialogResult.OK) LoadArtwork(dialog.FileName);
        }

        private void RememberOriginal(Bitmap source)
        {
            Bitmap copy=(Bitmap)source.Clone();
            if (rawArt!=null) rawArt.Dispose();
            rawArt=copy;
        }

        private void LoadArtwork(string path)
        {
            if (generating!=null) return;
            try
            {
                using (Bitmap source=SpriteImport.Open(path))
                using (Bitmap working=(Bitmap)source.Clone())
                {
                    bool removed=SpriteImport.RemoveBackground(working,32,null);
                    Bitmap fitted;
                    try { fitted=SpriteImport.Fit(working); }
                    catch (InvalidOperationException)
                    {
                        using (var edit=new SpriteEditor(source,0,null))
                        {
                            if (edit.ShowDialog(this)!=DialogResult.OK) return;
                            fitted=edit.TakeResult();
                        }
                    }
                    RememberOriginal(source);
                    SetCandidate(fitted);
                    SetStatus((removed ? "已自动去掉纯色背景。" : "图片已就位。")+"请预览动作，满意后起名保存。",false);
                }
            }
            catch (Exception ex) { ShowFailure("无法导入",ex); }
        }

        private void EditSource()
        {
            if (rawArt==null || candidateImage==null || generating!=null) return;
            try
            {
                using (var edit=new SpriteEditor(rawArt,0,null,candidateImage))
                {
                    if (edit.ShowDialog(this)!=DialogResult.OK) return;
                    SetCandidate(edit.TakeResult());
                    SetStatus("已更新裁剪。图片边界变化后，需要重新标点才能使用表情。",false);
                }
            }
            catch (Exception ex) { ShowFailure("无法调整素材",ex); }
        }
    }
}
