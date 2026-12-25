using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace DesktopBuddy
{
    internal static class Program
    {
        [STAThread] static void Main(string[] args)
        {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                if(args.Length>0 && args[0]=="--render-previews") {RenderPreviews(args.Length>1 ? args[1] : "previews");return;}
                string data=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"UserData");
                for(int i=0;i<args.Length-1;i++) if(args[i]=="--data-dir") data=Path.GetFullPath(args[++i]);
                bool created;
                using(var mutex=new Mutex(true,"Local\\DesktopBuddy.Public.v1",out created))
                {
                    if(!created) {try {using(var signal=EventWaitHandle.OpenExisting("Local\\DesktopBuddy.Public.ShowSettings.v1"))signal.Set();}catch{}return;}
                    using(var app=new BuddyController(data,args)) Application.Run(app);
                    mutex.ReleaseMutex();
                }
            }
            catch(Exception e) {MessageBox.Show("小伙伴未能启动。请把整个文件夹解压到可写的位置后重试。\n\n"+e.Message,"桌边小伙伴",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        }
        static void RenderPreviews(string directory)
        {
            Directory.CreateDirectory(directory);
            using(var r=new CharacterRenderer())
            {
                foreach(var c in Characters.BuiltIn())
                using(var b=new Bitmap(720,640))
                using(var g=Graphics.FromImage(b))
                {g.Clear(Color.Transparent);g.ScaleTransform(2,2);r.Render(g,c,new MotionSnapshot(),1);b.Save(Path.Combine(directory,c.Id+".png"));}
                var all=Characters.BuiltIn();
                using(var b=new Bitmap(1080,((all.Count+2)/3)*346))
                using(var g=Graphics.FromImage(b))
                {g.Clear(ColorTranslator.FromHtml("#F5F3EE"));int index=0;foreach(var c in all){var s=g.Save();g.TranslateTransform((index%3)*360,(index/3)*346);r.Render(g,c,new MotionSnapshot(),1);using(var f=new Font("Microsoft YaHei UI",11))using(var brush=new SolidBrush(Color.FromArgb(55,75,67)))using(var format=new StringFormat{Alignment=StringAlignment.Center})g.DrawString(c.Name,f,brush,new RectangleF(0,312,360,30),format);g.Restore(s);index++;}b.Save(Path.Combine(directory,"all-characters.png"));}
            }
        }
    }
    public sealed class BuddyController : ApplicationContext
    {
        public BuddySettings Settings {get;private set;}
        public List<CharacterDefinition> Library {get;private set;}
        public CharacterDefinition CurrentCharacter {get {return Library.Find(c=>c.Id==Settings.CharacterId)??Library[0];}}
        public string DataDirectory {get;private set;}
        public bool InputListening {get {return listener.Running;}}
        public bool SupportsVoice {get {return CharacterRenderer.IsIllustrated(CurrentCharacter.Kind) || ImportedMotion.Valid(CurrentCharacter.Landmarks);}}
        public float VoiceLevel {get {return voice.Level;}}
        public bool VoiceCalibrating {get {return voice.IsCalibrating;}}
        public string VoiceStatus
        {
            get
            {
                if(!SupportsVoice)return "当前导入角色尚未绑定麦克风口型。\n全部 "+Characters.BuiltIn().Count+" 个内置角色支持声音互动。";
                if(Settings.Paused)return "互动已暂停 · 麦克风已停止";
                if(!Settings.MicrophoneEnabled)return "麦克风口型已关闭 · 保持闭嘴";
                if(!WantsMicrophone)return "角色已隐藏 · 麦克风已停止";
                if(voice.RetryPending)return "正在恢复默认麦克风 · 暂时保持闭嘴";
                if(!String.IsNullOrEmpty(voice.Error))return "麦克风状态异常 · 嘴型已关闭\n"+voice.Error+"\n可点击校准底噪重试。";
                if(!voice.Running)return "默认麦克风未启动，点击校准底噪可重试。";
                if(!voice.HasSample)return "等待默认麦克风输入";
                if(voice.IsCalibrating)return "正在校准底噪 · 请保持安静\n剩余 "+voice.CalibrationRemaining.ToString("F1")+" 秒";
                return "当前："+(voice.Activity<=0?"安静 / 待机":voice.Activity==1?"轻声":voice.Activity==2?"正常说话":"稍大声")+"\n仅在本机检测音量，不保存录音。";
            }
        }
        public string InputStatus {get {return listener.Running ? "正在跟随你的键盘和鼠标" : Settings.Paused ? "互动已暂停 · 监听已关闭" : "监听未启动："+listener.Error;}}
        readonly SettingsStore store;
        readonly MotionEngine engine=new MotionEngine();
        readonly GlobalInputListener listener;
        readonly VoiceSession voice=new VoiceSession(new MicrophoneLevelSource());
        readonly BuddyWindow buddy;
        readonly NotifyIcon tray;
        readonly Icon trayIcon;
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        readonly EventWaitHandle showSignal=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\DesktopBuddy.Public.ShowSettings.v1");
        SettingsWindow settingsWindow;
        ContextMenuStrip menu;
        bool savingError, exiting;
        double lastFrame;
        double liveUntil;
        string liveReport;
        int observedKeyboard,observedMouse,observedClick,observedWheel;
        bool SettingsVisible {get {return settingsWindow!=null && !settingsWindow.IsDisposed && settingsWindow.Visible && settingsWindow.WindowState!=FormWindowState.Minimized;}}
        bool WantsMicrophone {get {return Settings.MicrophoneEnabled && SupportsVoice && !Settings.Paused && (!Settings.Hidden || SettingsVisible);}}
        public BuddyController(string data,string[] args)
        {
            DataDirectory=data;store=new SettingsStore(data);Settings=store.Load();
            Library=Characters.BuiltIn();Library.AddRange(CharacterStudio.LoadCustom(data));
            if(!Library.Exists(c=>c.Id==Settings.CharacterId)) Settings.CharacterId=Library[0].Id;
            listener=new GlobalInputListener(engine);
            buddy=new BuddyWindow(this);buddy.ApplySettings();
            trayIcon=MakeIcon();
            tray=new NotifyIcon {Icon=trayIcon,Text="桌边小伙伴 · 右键打开设置",Visible=true};
            tray.DoubleClick+=delegate {ShowSettings();};BuildMenu();
            if(!Settings.Paused) listener.Start();
            for(int i=0;i<args.Length-1;i++) if(args[i]=="--verify-live") {liveReport=Path.GetFullPath(args[++i]);liveUntil=engine.NowSeconds+90;}
            timer.Interval=16;timer.Tick+=Tick;lastFrame=engine.NowSeconds;timer.Start();
            if(!Settings.HasOpened || Settings.MotionProfileVersion<1) {Settings.HasOpened=true;Settings.MotionProfileVersion=1;ShowSettings();Save();}
            else if(Array.IndexOf(args,"--settings")>=0) ShowSettings();
            SyncMicrophone(false);
            if(!String.IsNullOrEmpty(store.Warning)) tray.ShowBalloonTip(5000,"设置恢复",store.Warning,ToolTipIcon.Info);
            if(!Settings.Paused && !listener.Running) tray.ShowBalloonTip(7000,"无法监听输入",listener.Error,ToolTipIcon.Warning);
        }
        void Tick(object sender,EventArgs e)
        {
            if(exiting)return;
            if(showSignal.WaitOne(0)) ShowSettings();
            double now=engine.NowSeconds;float dt=(float)Math.Min(.1,now-lastFrame);lastFrame=now;
            var m=engine.Snapshot(now,dt,Settings.Paused);
            UpdateVoice(m,now);
            // Keep the confirmed same-frame response while the character is
            // visible; the old 90 ms idle cadence caused a delayed first glance.
            timer.Interval=Settings.Hidden && !SettingsVisible ? 150 : Settings.Paused ? 33 : 16;
            buddy.UpdateInteractivePose(m,dt);
            buddy.Render(m);
            if(settingsWindow!=null && !settingsWindow.IsDisposed) settingsWindow.UpdateLive(m);
            if(liveReport!=null)
            {
                if(m.LeftTap>.1 || m.RightTap>.1) observedKeyboard++;
                if(m.MouseBlend>.1) observedMouse++;
                if(m.LeftClick>.1 || m.RightClick>.1) observedClick++;
                if(Math.Abs(m.Wheel)>.1) observedWheel++;
                if(now>liveUntil) {WriteLiveReport();Exit();}
            }
        }
        void WriteLiveReport()
        {
            if(liveReport==null)return;
            File.WriteAllText(liveReport,"Explicit QA session; aggregate animated frame counts only.\r\nKeyboard="+observedKeyboard+"\r\nMouse="+observedMouse+"\r\nClick="+observedClick+"\r\nWheel="+observedWheel+"\r\nHookRunning="+listener.Running+"\r\n");liveReport=null;
        }
        public void Save()
        {
            try {store.Save(Settings);savingError=false;}
            catch(Exception e) {if(!savingError){savingError=true;MessageBox.Show("设置未保存，请检查程序所在文件夹是否可写。\n"+e.Message,"桌边小伙伴",MessageBoxButtons.OK,MessageBoxIcon.Warning);}}
        }
        public void Changed()
        {
            Settings.Validate();buddy.ApplySettings();SyncMicrophone(false);Save();BuildMenu();
            if(settingsWindow!=null && !settingsWindow.IsDisposed) settingsWindow.RefreshState();
        }
        public void SelectCharacter(string id) {Settings.CharacterId=id;Changed();}
        public void SetMicrophoneEnabled(bool enabled) {Settings.MicrophoneEnabled=enabled;Changed();}
        public void SetMicrophoneSensitivity(float value) {Settings.MicrophoneSensitivity=value;Changed();}
        public void CalibrateMicrophone()
        {
            if(!SupportsVoice || !Settings.MicrophoneEnabled || Settings.Paused)return;
            if(!WantsMicrophone)ShowSettings();
            SyncMicrophone(true);
        }
        void SyncMicrophone(bool calibrate)
        {
            voice.Synchronize(WantsMicrophone,engine.NowSeconds,Settings.MicrophoneSensitivity,calibrate);
        }
        void UpdateVoice(MotionSnapshot motion,double now)
        {
            motion.MouthOpen=voice.Update(WantsMicrophone,now,Settings.MicrophoneSensitivity);
        }
        public void SetPaused(bool pause)
        {
            Settings.Paused=pause;if(pause) listener.Stop();else listener.Start();engine.Reset();Changed();
            if(!pause && !listener.Running) MessageBox.Show(InputStatus,"桌边小伙伴",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        public void ResetPosition() {Settings.Hidden=false;Settings.ClickThrough=false;Settings.Locked=false;buddy.PlaceDefault();Changed();}
        public void OpenStudio()
        {
            using(var studio=new CharacterStudio(DataDirectory,delegate(CharacterDefinition c) {Library.Add(c);SelectCharacter(c.Id);if(settingsWindow!=null && !settingsWindow.IsDisposed)settingsWindow.ShowImports();}))
            {if(settingsWindow!=null && !settingsWindow.IsDisposed)studio.ShowDialog(settingsWindow);else studio.ShowDialog();}
            if(settingsWindow!=null && !settingsWindow.IsDisposed)settingsWindow.RebuildCharacters();
        }
        public void ShowSettings()
        {
            if(settingsWindow==null || settingsWindow.IsDisposed) settingsWindow=new SettingsWindow(this);
            settingsWindow.Show();if(settingsWindow.WindowState==FormWindowState.Minimized)settingsWindow.WindowState=FormWindowState.Normal;
            settingsWindow.Activate();settingsWindow.RefreshState();
        }
        void BuildMenu()
        {
            var replacement=new ContextMenuStrip {Font=new Font("Microsoft YaHei UI",10)};
            replacement.Items.Add("打开设置",null,delegate {ShowSettings();});
            var chars=new ToolStripMenuItem("选择角色");foreach(var c in Library){var copy=c;var item=new ToolStripMenuItem(c.Name,null,delegate{SelectCharacter(copy.Id);});item.Checked=c.Id==Settings.CharacterId;chars.DropDownItems.Add(item);}replacement.Items.Add(chars);
            replacement.Items.Add("导入素材 / 照片制作",null,delegate{OpenStudio();});replacement.Items.Add(new ToolStripSeparator());
            AddToggle(replacement,"暂停互动（停止监听）",Settings.Paused,delegate{SetPaused(!Settings.Paused);});
            var microphoneItem=new ToolStripMenuItem("麦克风口型",null,delegate{SetMicrophoneEnabled(!Settings.MicrophoneEnabled);}) {Checked=Settings.MicrophoneEnabled,Enabled=SupportsVoice};replacement.Items.Add(microphoneItem);
            replacement.Items.Add(new ToolStripMenuItem("校准底噪（先安静两秒）",null,delegate{CalibrateMicrophone();}) {Enabled=SupportsVoice && Settings.MicrophoneEnabled && !Settings.Paused});
            AddToggle(replacement,"鼠标穿透",Settings.ClickThrough,delegate{Settings.ClickThrough=!Settings.ClickThrough;Changed();});
            AddToggle(replacement,"锁定位置",Settings.Locked,delegate{Settings.Locked=!Settings.Locked;Changed();});
            AddToggle(replacement,"始终置顶",Settings.TopMost,delegate{Settings.TopMost=!Settings.TopMost;Changed();});
            replacement.Items.Add(Settings.Hidden ? "显示小伙伴":"隐藏小伙伴",null,delegate{Settings.Hidden=!Settings.Hidden;Changed();});
            replacement.Items.Add("找回小伙伴（重置位置和穿透）",null,delegate{ResetPosition();});
            replacement.Items.Add(new ToolStripSeparator());replacement.Items.Add("退出",null,delegate{Exit();});
            var old=menu;menu=replacement;tray.ContextMenuStrip=menu;if(old!=null)old.Dispose();
        }
        static void AddToggle(ContextMenuStrip m,string label,bool check,Action action) {m.Items.Add(new ToolStripMenuItem(label,null,delegate{action();}) {Checked=check});}
        public void ShowMenu(Point position) {menu.Show(position);}
        static Icon MakeIcon()
        {
            using(var b=new Bitmap(64,64))using(var g=Graphics.FromImage(b))
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.Transparent);
                using(var p=new SolidBrush(Color.FromArgb(74,106,92)))g.FillEllipse(p,1,1,62,62);
                using(var p=new SolidBrush(Color.FromArgb(255,226,180))){g.FillPolygon(p,new Point[]{new Point(14,28),new Point(14,10),new Point(28,21)});g.FillPolygon(p,new Point[]{new Point(37,21),new Point(51,10),new Point(51,28)});g.FillEllipse(p,12,18,42,35);}
                using(var p=new SolidBrush(Color.FromArgb(69,58,54))){g.FillEllipse(p,23,31,4,6);g.FillEllipse(p,40,31,4,6);g.FillEllipse(p,31,40,5,3);}
                IntPtr h=b.GetHicon();try{return (Icon)Icon.FromHandle(h).Clone();}finally{Native.DestroyIcon(h);}
            }
        }
        public void Exit()
        {
            if(exiting)return;exiting=true;timer.Stop();listener.Stop();voice.Stop();WriteLiveReport();Save();tray.Visible=false;
            if(settingsWindow!=null)settingsWindow.Close();buddy.Close();ExitThread();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing){timer.Dispose();listener.Dispose();voice.Dispose();tray.Dispose();trayIcon.Dispose();if(menu!=null)menu.Dispose();buddy.Dispose();if(settingsWindow!=null)settingsWindow.Dispose();showSignal.Dispose();}base.Dispose(disposing);
        }
    }
}
