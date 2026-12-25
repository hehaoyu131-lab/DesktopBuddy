using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DesktopBuddy
{
    public sealed class SettingsWindow : Form
    {
        readonly BuddyController app;
        readonly FlowLayoutPanel cards=new FlowLayoutPanel();
        readonly ComboBox category=new ComboBox();
        readonly Label status=new Label();
        readonly Label live=new Label();
        readonly Label scaleValue=new Label(),amplitudeValue=new Label();
        readonly TrackBar scale=new TrackBar(), amplitude=new TrackBar();
        readonly CheckBox top=new CheckBox(),locked=new CheckBox(),through=new CheckBox(),paused=new CheckBox(),hidden=new CheckBox();
        readonly CheckBox microphone=new CheckBox();
        readonly TrackBar microphoneSensitivity=new TrackBar();
        readonly Label microphoneSensitivityValue=new Label(),voiceStatus=new Label();
        readonly ProgressBar voiceResponse=new ProgressBar();
        readonly ToolTip voiceDetails=new ToolTip {AutoPopDelay=15000,InitialDelay=350,ReshowDelay=150};
        Button calibrate;
        string lastVoiceDetails;
        readonly CharacterView preview;
        bool refreshing;
        static readonly Color Ink=Color.FromArgb(47,62,55),Muted=Color.FromArgb(109,120,111),Paper=Color.FromArgb(248,247,242),Accent=Color.FromArgb(63,104,83);
        public SettingsWindow(BuddyController controller)
        {
            app=controller;Text="桌边小伙伴 · 设置";Font=new Font("Microsoft YaHei UI",9.5f);BackColor=Paper;ForeColor=Ink;
            AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(900,690);MinimumSize=new Size(840,650);StartPosition=FormStartPosition.CenterScreen;
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Padding=new Padding(28)};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,275));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,84));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));Controls.Add(layout);
            var header=new Panel {Dock=DockStyle.Fill};layout.Controls.Add(header,0,0);layout.SetColumnSpan(header,2);
            header.Controls.Add(new Label {Text="桌边小伙伴",Font=new Font("Microsoft YaHei UI",23,FontStyle.Bold),AutoSize=true,Location=new Point(0,0)});
            header.Controls.Add(new Label {Text="DESK BUDDY    /    让每一次敲击，都有陪伴。",AutoSize=true,ForeColor=Muted,Location=new Point(2,49)});
            var left=new Panel {Dock=DockStyle.Fill,BackColor=Color.FromArgb(232,237,227),Margin=new Padding(0,0,22,0)};layout.Controls.Add(left,0,1);
            var leftLayout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(13,22,13,12)};
            leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,32));leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,235));leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,60));leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,54));leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,42));left.Controls.Add(leftLayout);
            leftLayout.Controls.Add(new Label {Text="你的桌边搭子",AutoSize=true,Font=new Font(Font,FontStyle.Bold)},0,0);
            preview=new CharacterView {Dock=DockStyle.Fill,Character=app.CurrentCharacter,BackColor=Color.Transparent};leftLayout.Controls.Add(preview,0,1);
            status.Dock=DockStyle.Fill;status.Font=new Font(Font,FontStyle.Bold);status.TextAlign=ContentAlignment.MiddleCenter;leftLayout.Controls.Add(status,0,2);
            live.Dock=DockStyle.Fill;live.ForeColor=Muted;live.TextAlign=ContentAlignment.TopCenter;leftLayout.Controls.Add(live,0,3);
            leftLayout.Controls.Add(new Label {Text="左侧预览与桌面小人同步响应。\n\n拖动小人即可换位置。\n右键小人或托盘图标打开菜单。\n关闭设置后，小伙伴会继续陪伴。",Dock=DockStyle.Fill,ForeColor=Muted},0,4);
            var restore=Button("找回桌面小伙伴",delegate{app.ResetPosition();});restore.Dock=DockStyle.Fill;leftLayout.Controls.Add(restore,0,5);
            var tabs=new TabControl {Dock=DockStyle.Fill,Font=new Font("Microsoft YaHei UI",10),Padding=new Point(18,9)};layout.Controls.Add(tabs,1,1);
            var characters=Page("角色");var desktop=Page("桌面");var sound=Page("声音");var privacy=Page("隐私与帮助");tabs.TabPages.AddRange(new[]{characters,desktop,sound,privacy});
            var characterLayout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(12)};
            characterLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,34));characterLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));characterLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,55));characters.Controls.Add(characterLayout);
            category.DropDownStyle=ComboBoxStyle.DropDownList;category.Dock=DockStyle.Fill;category.AccessibleName="角色分类";
            category.Items.AddRange(new object[]{"全部角色","内置伙伴 · 6 个","我的角色"});
            category.SelectedIndex=0;
            category.SelectedIndexChanged+=delegate {RebuildCharacters();};
            characterLayout.Controls.Add(category,0,0);
            cards.Dock=DockStyle.Fill;cards.AutoScroll=true;cards.WrapContents=true;characterLayout.Controls.Add(cards,0,1);
            var import=Button("＋  导入 Q 版素材 / 用照片制作",delegate{app.OpenStudio();});import.Dock=DockStyle.Fill;characterLayout.Controls.Add(import,0,2);
            BuildDesktop(desktop);BuildSound(sound);BuildPrivacy(privacy);RebuildCharacters();RefreshState();
        }
        static TabPage Page(string text){return new TabPage(text){BackColor=Paper,Padding=new Padding(4)};}
        static Button Button(string label,Action action)
        {
            var b=new Button {Text=label,Height=38,FlatStyle=FlatStyle.Flat,BackColor=Color.White,ForeColor=Accent,Cursor=Cursors.Hand,Margin=new Padding(3,7,3,7)};
            b.FlatAppearance.BorderColor=Color.FromArgb(203,214,203);b.Click+=delegate{action();};return b;
        }
        void BuildDesktop(TabPage page)
        {
            var panel=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(18,14,14,8)};page.Controls.Add(panel);
            scale.Minimum=55;scale.Maximum=170;scale.TickFrequency=25;scale.Width=400;scale.Height=40;scale.AccessibleName="小伙伴大小";
            amplitude.Minimum=20;amplitude.Maximum=180;amplitude.TickFrequency=40;amplitude.Width=400;amplitude.Height=40;amplitude.AccessibleName="动画幅度";
            scaleValue.AutoSize=true;amplitudeValue.AutoSize=true;panel.Controls.Add(scaleValue);panel.Controls.Add(scale);panel.Controls.Add(amplitudeValue);panel.Controls.Add(amplitude);
            scale.ValueChanged+=delegate{if(refreshing)return;app.Settings.Scale=scale.Value/100f;app.Changed();};
            amplitude.ValueChanged+=delegate{if(refreshing)return;app.Settings.Amplitude=amplitude.Value/100f;app.Changed();};
            Configure(top,"始终置顶",panel,delegate{app.Settings.TopMost=top.Checked;app.Changed();});
            Configure(locked,"锁定位置（禁止拖动）",panel,delegate{app.Settings.Locked=locked.Checked;app.Changed();});
            Configure(through,"鼠标穿透（点击可穿过角色）",panel,delegate{app.Settings.ClickThrough=through.Checked;app.Changed();});
            Configure(paused,"暂停互动，并停止键鼠和麦克风监听",panel,delegate{app.SetPaused(paused.Checked);});
            Configure(hidden,"隐藏桌面小伙伴",panel,delegate{app.Settings.Hidden=hidden.Checked;app.Changed();});
            panel.Controls.Add(new Label {Text="开启穿透后，可从任务栏右侧托盘打开设置。\n若图标被折叠，请展开托盘的 ˄。",ForeColor=Muted,Size=new Size(405,58),Margin=new Padding(3,18,3,0)});
        }
        void Configure(CheckBox control,string label,FlowLayoutPanel panel,Action action)
        {control.Text=label;control.AutoSize=true;control.Margin=new Padding(3,10,3,4);control.CheckedChanged+=delegate{if(!refreshing)action();};panel.Controls.Add(control);}
        void BuildSound(TabPage page)
        {
            var scroll=new Panel {Dock=DockStyle.Fill,AutoScroll=true};page.Controls.Add(scroll);
            var panel=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,RowCount=9,Padding=new Padding(16)};
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<9;i++)panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            scroll.Controls.Add(panel);
            var introduction=new Label {Text="用声音带动嘴型\n全部 "+Characters.BuiltIn().Count+" 个内置角色支持连续口型。",AutoSize=true,Dock=DockStyle.Fill,ForeColor=Muted,Margin=new Padding(3,0,3,12)};
            panel.Controls.Add(introduction,0,0);
            microphone.Text="启用默认麦克风口型";microphone.AutoSize=true;microphone.AccessibleName="启用默认麦克风口型";microphone.Margin=new Padding(3,3,3,12);
            microphone.CheckedChanged+=delegate{if(!refreshing)app.SetMicrophoneEnabled(microphone.Checked);};panel.Controls.Add(microphone,0,1);
            microphoneSensitivityValue.AutoSize=true;microphoneSensitivityValue.Dock=DockStyle.Fill;panel.Controls.Add(microphoneSensitivityValue,0,2);
            microphoneSensitivity.Minimum=0;microphoneSensitivity.Maximum=100;microphoneSensitivity.TickFrequency=25;microphoneSensitivity.Height=40;microphoneSensitivity.Dock=DockStyle.Fill;microphoneSensitivity.AccessibleName="麦克风口型灵敏度";
            microphoneSensitivity.ValueChanged+=delegate{if(refreshing)return;app.SetMicrophoneSensitivity(microphoneSensitivity.Value/100f);};panel.Controls.Add(microphoneSensitivity,0,3);
            panel.Controls.Add(new Label {Text="口型响应",AutoSize=true,Dock=DockStyle.Fill,ForeColor=Muted,Margin=new Padding(3,5,3,6)},0,4);
            voiceResponse.Minimum=0;voiceResponse.Maximum=100;voiceResponse.Height=18;voiceResponse.Dock=DockStyle.Fill;voiceResponse.AccessibleName="麦克风口型响应";voiceResponse.Margin=new Padding(3,0,3,12);panel.Controls.Add(voiceResponse,0,5);
            voiceStatus.AutoSize=true;voiceStatus.Dock=DockStyle.Fill;voiceStatus.ForeColor=Muted;voiceStatus.AccessibleName="麦克风状态";voiceStatus.Margin=new Padding(3,3,3,10);panel.Controls.Add(voiceStatus,0,6);
            calibrate=Button("校准底噪（保持安静 2 秒）",delegate{app.CalibrateMicrophone();});calibrate.Dock=DockStyle.Fill;calibrate.AccessibleName="校准麦克风底噪";panel.Controls.Add(calibrate,0,7);
            var guidance=new Label {Text="每次启动程序首次启用麦克风时，请先安静 2 秒完成校准。切换角色或恢复互动会沿用已调好的参数。轻声不明显时提高灵敏度；环境变吵或更换麦克风后可重新校准。\n\n只在内存中处理音量统计，不识别内容、不保存录音、不上传声音。关闭麦克风或暂停互动即可停止监听。",AutoSize=true,Dock=DockStyle.Fill,ForeColor=Muted,Margin=new Padding(3,12,3,3)};
            panel.Controls.Add(guidance,0,8);
            panel.SizeChanged+=delegate {
                int width=Math.Max(120,panel.ClientSize.Width-panel.Padding.Horizontal-6);
                introduction.MaximumSize=new Size(width,0);voiceStatus.MaximumSize=new Size(width,0);guidance.MaximumSize=new Size(width,0);
            };
        }
        void BuildPrivacy(TabPage page)
        {
            var scroll=new Panel {Dock=DockStyle.Fill,AutoScroll=true};page.Controls.Add(scroll);
            var text=new Label {Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(18),ForeColor=Ink,Text=
                "只感知动作，不读取文字\n\n"+
                "• 按键事件只触发敲击，不读取按键码或输入文字。\n• 鼠标位移、点击与滚轮只用于短暂动画状态。\n• 不记录输入内容、密码、聊天或鼠标轨迹。\n• 不发送输入数据，不含遥测，也不控制真实光标。\n\n"+
                "麦克风只驱动嘴型\n\n"+
                "只在内存中计算音量和底噪统计，不识别内容、不保存录音、不上传声音。启动后请安静 2 秒完成校准。关闭麦克风或暂停互动会停止监听；暂停同时停止键鼠监听。\n\n"+
                "基础功能完全离线\n\n"+
                Characters.BuiltIn().Count+" 个内置角色和所有基础互动不需要网络。设置与自定义角色保存在程序旁的 UserData 文件夹。\n\n"+
                "角色工坊能离线导入 PNG 或 JPG 插画，自动处理简单底色。照片转 Q 版需要自备 API 密钥，每次上传前会请求确认，服务可能收费。"};scroll.Controls.Add(text);
            scroll.SizeChanged+=delegate{text.MaximumSize=new Size(Math.Max(160,scroll.ClientSize.Width-SystemInformation.VerticalScrollBarWidth),0);};
            var bottom=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=100,Padding=new Padding(16),FlowDirection=FlowDirection.TopDown};page.Controls.Add(bottom);
            bottom.Controls.Add(new Label {Text="Windows 11 优先 · 原生桌面版 1.6.0\n不支持锁屏、安全桌面或其他用户会话。",AutoSize=true,ForeColor=Muted});
            bottom.Controls.Add(Button("退出小伙伴",delegate{app.Exit();}));
        }
        public void ShowImports() { category.SelectedIndex=2; }
        public void RebuildCharacters()
        {
            while(cards.Controls.Count>0) cards.Controls[0].Dispose();
            foreach(var c in app.Library)
            {
            if((category.SelectedIndex==1 && c.Kind=="custom") || (category.SelectedIndex==2 && c.Kind!="custom")) continue;
                var copy=c;
                var card=new CharacterCard(c){Width=141,Height=162,Margin=new Padding(3,3,8,9),Selected=c.Id==app.Settings.CharacterId,AccessibleName=c.Name};
                card.Click+=delegate{app.SelectCharacter(copy.Id);};cards.Controls.Add(card);
            }
        }
        public void RefreshState()
        {
            refreshing=true;var s=app.Settings;top.Checked=s.TopMost;locked.Checked=s.Locked;through.Checked=s.ClickThrough;paused.Checked=s.Paused;hidden.Checked=s.Hidden;
            scale.Value=(int)(s.Scale*100);amplitude.Value=(int)(s.Amplitude*100);scaleValue.Text="显示大小    "+scale.Value+"%";amplitudeValue.Text="动作幅度    "+amplitude.Value+"%";
            microphone.Checked=s.MicrophoneEnabled;microphoneSensitivity.Value=(int)Math.Round(s.MicrophoneSensitivity*100);microphoneSensitivityValue.Text="灵敏度    "+microphoneSensitivity.Value+"%";
            status.Text=app.InputStatus;preview.Character=app.CurrentCharacter;
            foreach(CharacterCard card in cards.Controls){card.Selected=card.Character.Id==s.CharacterId;card.Invalidate();}
            refreshing=false;
            UpdateVoiceState();
        }
        public void UpdateLive(MotionSnapshot m)
        {
            preview.Motion=m;preview.Amplitude=app.Settings.Amplitude;preview.Invalidate();
            string label=app.Settings.Paused ? "已暂停" : m.MouthOpen>.02 ? "声音正在带动嘴型" : m.LeftTap>.04 || m.RightTap>.04 ? "正在敲键盘" : Math.Abs(m.Wheel)>.05 ? "正在滚动" : m.LeftClick>.05 ? "左键点击" : m.RightClick>.05 ? "右键点击" : m.MouseBlend>.15 ? "正在操作鼠标" : "安静待机 · 等你下一次敲击";
            if(live.Text!=label)live.Text=label;
            UpdateVoiceState();
        }
        void UpdateVoiceState()
        {
            bool supported=app.SupportsVoice;
            string detail=supported ? app.VoiceStatus : "当前导入角色尚未绑定麦克风口型。\n导入时点选双眼和嘴，或选择内置角色。";
            if(voiceStatus.Text!=detail)voiceStatus.Text=detail;
            if(lastVoiceDetails!=detail){lastVoiceDetails=detail;voiceDetails.SetToolTip(voiceStatus,detail);voiceStatus.AccessibleDescription=detail;}
            float value=app.VoiceLevel;
            if(Single.IsNaN(value)||Single.IsInfinity(value))value=0;
            voiceResponse.Value=supported?(int)Math.Round(Math.Max(0,Math.Min(1,value))*100):0;
            microphoneSensitivity.Enabled=supported&&app.Settings.MicrophoneEnabled;
            calibrate.Enabled=supported&&app.Settings.MicrophoneEnabled&&!app.Settings.Paused&&!app.VoiceCalibrating;
            calibrate.Text=app.VoiceCalibrating ? "正在校准 · 请保持安静" : "校准底噪（保持安静 2 秒）";
        }
        protected override void Dispose(bool disposing){if(disposing)voiceDetails.Dispose();base.Dispose(disposing);}
    }
    public class CharacterView : Control
    {
        protected readonly CharacterRenderer Renderer=new CharacterRenderer();
        public CharacterDefinition Character;
        public MotionSnapshot Motion=new MotionSnapshot();
        public float Amplitude=1;
        public CharacterView(){SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);}
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);if(Character==null)return;var state=e.Graphics.Save();float scale=Math.Min(Width/360f,Height/320f);e.Graphics.TranslateTransform((Width-360*scale)/2,(Height-320*scale)/2);e.Graphics.ScaleTransform(scale,scale);Renderer.Render(e.Graphics,Character,Motion,Amplitude);e.Graphics.Restore(state);
        }
        protected override void Dispose(bool disposing){if(disposing)Renderer.Dispose();base.Dispose(disposing);}
    }
    public sealed class CharacterCard : Control
    {
        Bitmap thumbnail;
        CharacterDefinition thumbnailCharacter;
        public CharacterDefinition Character;
        public bool Selected;
        public CharacterCard(CharacterDefinition c){Character=c;Cursor=Cursors.Hand;TabStop=true;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Selectable,true);}
        protected override void OnKeyDown(KeyEventArgs e){if(e.KeyCode==Keys.Space||e.KeyCode==Keys.Enter){OnClick(EventArgs.Empty);e.Handled=true;}base.OnKeyDown(e);}
        protected override void OnPaint(PaintEventArgs e)
        {
            // Selection cards need a static thumbnail, not multiple resident animated
            // rigs. Keep the same renderer output, then release its heavy fields.
            if(thumbnail==null || !Object.ReferenceEquals(thumbnailCharacter,Character))
            {
                if(thumbnail!=null)thumbnail.Dispose();
                thumbnail=new Bitmap(360,320,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using(var renderer=new CharacterRenderer())using(var picture=Graphics.FromImage(thumbnail))
                    renderer.Render(picture,Character,new MotionSnapshot(),1);
                thumbnailCharacter=Character;
            }
            var g=e.Graphics;g.Clear(Selected?Color.FromArgb(226,236,223):Color.White);
            using(var p=new Pen(Selected?Color.FromArgb(78,120,91):Color.FromArgb(224,227,218),Selected?2:1))g.DrawRectangle(p,1,1,Width-3,Height-3);
            float s=Math.Min((Width-8)/360f,(Height-28)/320f);
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(thumbnail,new RectangleF((Width-360*s)/2,1,360*s,320*s));
            TextRenderer.DrawText(g,Character.Name,Font,new Rectangle(3,Height-29,Width-6,25),Color.FromArgb(47,62,55),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            if(Focused)ControlPaint.DrawFocusRectangle(g,new Rectangle(5,5,Width-10,Height-10));
        }
        protected override void Dispose(bool disposing){if(disposing && thumbnail!=null)thumbnail.Dispose();base.Dispose(disposing);}
    }
}
