using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace DesktopBuddy
{
    public sealed partial class CharacterStudio : Form
    {
        private readonly string dataDirectory;
        private readonly Action<CharacterDefinition> onAccepted;
        private readonly CharacterRenderer renderer = new CharacterRenderer();
        private readonly CharacterDefinition candidate = new CharacterDefinition { Kind = "custom", Name = "我的小伙伴", ImageScale = 1 };
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 40 };
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private Bitmap candidateImage;
        private byte[] selectedPhoto;
        private string selectedPhotoName;
        private CancellationTokenSource generating;
        private TextBox nameBox, endpointBox, modelBox, keyBox;
        private Label status, photoLabel;
        private Button acceptButton, generateButton, cancelGeneration, importButton, choosePhotoButton, bodyButton, handButton;
        private NumericUpDown scaleBox, offsetBox;
        private ComboBox previewMode;
        private PreviewCanvas canvas;

        public CharacterStudio(string dataDirectory, Action<CharacterDefinition> onAccepted)
        {
            this.dataDirectory = Path.GetFullPath(dataDirectory);
            this.onAccepted = onAccepted;
            Text = "角色工坊 · 桌边小伙伴";
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.FromArgb(248, 249, 252);
            ForeColor = Color.FromArgb(43, 48, 67);
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(920, 692);
            MinimumSize = new Size(820, 650);
            ShowInTaskbar = false;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22, 16, 22, 16), ColumnCount = 1, RowCount = 3 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
            var heading = new Panel { Dock = DockStyle.Fill };
            heading.Controls.Add(new Label { Text = "制作你的专属小伙伴", Font = new Font(Font.FontFamily, 19F, FontStyle.Bold), AutoSize = true, Location = new Point(0, 0) });
            heading.Controls.Add(new Label { Text = "拖入一张 Q 版图，在右侧试试键鼠动作，满意后保存。", AutoSize = true, ForeColor = Color.FromArgb(113, 119, 138), Location = new Point(2, 37) });
            layout.Controls.Add(heading, 0, 0);
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 51));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 49));
            tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(16, 7), Margin = new Padding(0, 0, 14, 0) };
            tabs.TabPages.Add(BuildImportTab());
            tabs.TabPages.Add(BuildPhotoTab());
            body.Controls.Add(tabs, 0, 0);
            body.Controls.Add(BuildPreview(), 1, 0);
            layout.Controls.Add(body, 0, 1);
            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(0, 12, 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 168));
            status = new Label { Text = "离线素材导入已就绪。照片生成需要另行配置联网服务。", Dock = DockStyle.Fill, ForeColor = Color.FromArgb(103, 111, 134), TextAlign = ContentAlignment.MiddleLeft };
            acceptButton = MakeButton("确认并加入角色库", true);
            acceptButton.Dock = DockStyle.Fill;
            acceptButton.Enabled = false;
            acceptButton.Click += delegate { AcceptCharacter(); };
            footer.Controls.Add(status, 0, 0);
            footer.Controls.Add(acceptButton, 1, 0);
            layout.Controls.Add(footer, 0, 2);
            Controls.Add(layout);
            EnableImport();
            timer.Tick += delegate { if (candidateImage != null && WindowState != FormWindowState.Minimized) canvas.Invalidate(); };
            timer.Start();
        }

        private TabPage BuildPhotoTab()
        {
            var tab = new TabPage("照片转 Q 版 · 可选") { BackColor = Color.White, Padding = new Padding(18) };
            var flow = VerticalFlow();
            flow.Controls.Add(Paragraph("连接你自己的图片生成服务", 12, true));
            flow.Controls.Add(Paragraph("尚未配置服务时无法自动生成。需要有效 API 密钥、模型权限及可用额度；服务可能计费，价格和照片保留方式以提供方说明为准。"));
            flow.Controls.Add(Paragraph("HTTPS 图片编辑接口", 9, true));
            endpointBox = Field(PhotoService.DefaultEndpoint);
            flow.Controls.Add(endpointBox);
            flow.Controls.Add(Paragraph("模型名称（需支持图片编辑 / 透明 PNG）", 9, true));
            modelBox = Field(PhotoService.DefaultModel);
            flow.Controls.Add(modelBox);
            flow.Controls.Add(Paragraph("API 密钥（仅本次窗口会话，不保存）", 9, true));
            keyBox = Field("");
            keyBox.UseSystemPasswordChar = true;
            keyBox.MaxLength = 2048;
            flow.Controls.Add(keyBox);
            choosePhotoButton = MakeButton("选择自己的照片 · PNG / JPEG", false);
            choosePhotoButton.Click += delegate { ChoosePhoto(); };
            flow.Controls.Add(choosePhotoButton);
            photoLabel = Paragraph("未选择照片；此时不会发送任何请求。");
            flow.Controls.Add(photoLabel);
            generateButton = MakeButton("查看上传说明并生成", true);
            generateButton.Click += async delegate { await GeneratePhoto(); };
            flow.Controls.Add(generateButton);
            cancelGeneration = MakeButton("取消等待", false);
            cancelGeneration.Visible = false;
            cancelGeneration.Click += delegate { if (generating != null) generating.Cancel(); };
            flow.Controls.Add(cancelGeneration);
            flow.Controls.Add(Paragraph("上传前会再次列明照片及目标地址。照片先在本机缩小至最长边 1600 像素并去除 EXIF 元数据，仅发送处理后的照片和角色描述；不发送键盘输入、鼠标轨迹或本地路径。生成结果先预览，确认后才保存。"));
            var promptButton = MakeButton("查看将发送的角色描述", false);
            promptButton.Click += delegate { MessageBox.Show(this, PhotoService.CharacterPrompt, "将发送的角色描述", MessageBoxButtons.OK, MessageBoxIcon.Information); };
            flow.Controls.Add(promptButton);
            var link = new LinkLabel { Text = "OpenAI 官方使用文档及定价说明", AutoSize = true, Margin = new Padding(0, 5, 0, 12) };
            link.LinkClicked += delegate { try { System.Diagnostics.Process.Start("https://developers.openai.com/api/docs/guides/image-generation"); } catch { MessageBox.Show(this, "请在浏览器中访问 developers.openai.com 的图片生成文档。", "无法打开浏览器"); } };
            flow.Controls.Add(link);
            tab.Controls.Add(flow);
            return tab;
        }

        private Control BuildPreview()
        {
            var pane = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White, ColumnCount = 1, RowCount = 5, Padding = new Padding(12) };
            pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            pane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
            pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 99));
            pane.Controls.Add(new Label { Text = "你的角色预览", Dock = DockStyle.Fill, Font = new Font(Font.FontFamily, 12F, FontStyle.Bold) }, 0, 0);
            canvas = new PreviewCanvas { Dock = DockStyle.Fill, BackColor = Color.FromArgb(246, 248, 252) };
            canvas.Paint += PaintPreview;
            canvas.TabStop = true;
            pane.Controls.Add(canvas, 0, 1);
            var modeRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
            modeRow.Controls.Add(new Label { Text = "动作演示（预览）", AutoSize = true, Margin = new Padding(0, 5, 8, 0) });
            previewMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 144 };
            previewMode.Items.AddRange(new object[] { "待机 / 呼吸", "敲键盘", "鼠标 / 点击 / 滚轮", "键鼠同时操作" });
            previewMode.SelectedIndex = 3;
            modeRow.Controls.Add(previewMode);
            pane.Controls.Add(modeRow, 0, 2);
            var nameRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
            nameRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
            nameRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            nameRow.Controls.Add(new Label { Text = "角色名称", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            nameBox = new TextBox { Text = candidate.Name, MaxLength = 24, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
            nameRow.Controls.Add(nameBox, 1, 0);
            pane.Controls.Add(nameRow, 0, 3);
            var controls = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2 };
            controls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            controls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            controls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            controls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            controls.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
            controls.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
            controls.Controls.Add(new Label { Text = "大小 (%)", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            scaleBox = new NumericUpDown { Minimum = 60, Maximum = 140, Value = 100, Increment = 5, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 8, 0) };
            scaleBox.ValueChanged += delegate { candidate.ImageScale = (float)scaleBox.Value / 100; canvas.Invalidate(); };
            controls.Controls.Add(scaleBox, 1, 0);
            controls.Controls.Add(new Label { Text = "上下位置", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 2, 0);
            offsetBox = new NumericUpDown { Minimum = -45, Maximum = 35, Value = 0, Increment = 2, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
            offsetBox.ValueChanged += delegate { candidate.ImageOffsetY = (float)offsetBox.Value; canvas.Invalidate(); };
            controls.Controls.Add(offsetBox, 3, 0);
            bodyButton = MakeButton("袖口 / 上衣颜色", false);
            bodyButton.Dock = DockStyle.Fill;
            bodyButton.Click += delegate { ChooseColor(true); };
            handButton = MakeButton("手掌颜色", false);
            handButton.Dock = DockStyle.Fill;
            handButton.Click += delegate { ChooseColor(false); };
            controls.Controls.Add(bodyButton, 0, 1);
            controls.SetColumnSpan(bodyButton, 2);
            controls.Controls.Add(handButton, 2, 1);
            controls.SetColumnSpan(handButton, 2);
            pane.Controls.Add(controls, 0, 4);
            return pane;
        }

        private FlowLayoutPanel VerticalFlow()
        {
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            flow.SizeChanged += delegate
            {
                foreach (Control child in flow.Controls)
                {
                    int width = Math.Max(180, flow.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 5);
                    child.Width = width;
                    var label = child as Label;
                    if (label != null) label.MaximumSize = new Size(width, 0);
                }
            };
            return flow;
        }

        private Label Paragraph(string text, float size = 9, bool bold = false)
        { return new Label { Text = text, AutoSize = true, MaximumSize = new Size(350, 0), Margin = new Padding(0, 0, 0, 11), Font = new Font(Font.FontFamily, size, bold ? FontStyle.Bold : FontStyle.Regular), ForeColor = bold ? ForeColor : Color.FromArgb(104, 111, 133) }; }

        private TextBox Field(string text)
        { return new TextBox { Text = text, Width = 350, Margin = new Padding(0, 0, 0, 11), MaxLength = 512 }; }

        private Button MakeButton(string text, bool primary)
        {
            var button = new Button { Text = text, Height = 35, Width = 350, FlatStyle = FlatStyle.Flat, BackColor = primary ? Color.FromArgb(110, 102, 218) : Color.FromArgb(241, 242, 248), ForeColor = primary ? Color.White : Color.FromArgb(68, 71, 103), Margin = new Padding(0, 0, 6, 10), Cursor = Cursors.Hand };
            button.FlatAppearance.BorderSize = 0;
            return button;
        }

        private void ChoosePhoto()
        {
            using (var dialog = new OpenFileDialog { Title = "选择要转为 Q 版的本人照片", Filter = "照片 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg", CheckFileExists = true, Multiselect = false })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var bytes = CharacterImageIO.PreparePhoto(dialog.FileName);
                    if (selectedPhoto != null) Array.Clear(selectedPhoto, 0, selectedPhoto.Length);
                    selectedPhoto = bytes;
                    selectedPhotoName = Path.GetFileName(dialog.FileName);
                    photoLabel.Text = "已选：" + selectedPhotoName + "\n仅在内存中准备，尚未上传。";
                    SetStatus("照片已在本机缩小并去除元数据。点击生成后会先请求上传确认。", false);
                }
                catch (Exception ex) { ShowFailure("无法读取照片", ex); }
            }
        }

        private async System.Threading.Tasks.Task GeneratePhoto()
        {
            if (generating != null) return;
            Uri endpoint;
            try
            {
                endpoint = PhotoService.ValidateEndpoint(endpointBox.Text.Trim());
                if (String.IsNullOrWhiteSpace(keyBox.Text)) throw new InvalidOperationException("尚未配置生成服务。请填写你自己的 API 密钥，或切换到“导入 Q 版素材”离线使用。");
                if (selectedPhoto == null) throw new InvalidOperationException("请先选择一张自己的照片。此时没有上传任何内容。");
                if (String.IsNullOrWhiteSpace(modelBox.Text)) throw new InvalidOperationException("请填写服务支持的模型名称。");
            }
            catch (Exception ex) { ShowFailure("还不能生成", ex); return; }
            string notice = "即将上传照片：" + selectedPhotoName + "\n\n接收主机：" + endpoint.IdnHost + "\n完整地址：" + endpoint.AbsoluteUri +
                "\n模型：" + modelBox.Text.Trim() + "\n\n将发送：去除元数据并缩小后的照片、Q 版角色描述及服务参数。API 密钥也将发送到此地址用于认证。不会发送键盘内容、鼠标轨迹或本地文件路径。" +
                "\n\n这可能产生费用，按该服务的定价计费；照片的处理、保留及使用规则由该提供方决定。请只继续使用你信任并已了解其条款的服务。软件不保存原照片或密钥。" +
                "\n\n请求最长等待 3 分钟。取消等待无法保证服务停止生成或取消计费。是否同意本次上传并生成？";
            if (MessageBox.Show(this, notice, "确认本次照片上传与可能费用", MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            generating = new CancellationTokenSource();
            SetBusy(true);
            SetStatus("正在生成，请稍候。结果会先进入预览，不会自动加入角色库。", false);
            try
            {
                Bitmap result = await PhotoService.GenerateAsync(endpoint, modelBox.Text.Trim(), keyBox.Text, selectedPhoto, generating.Token);
                if (IsDisposed || Disposing) { result.Dispose(); return; }
                RememberOriginal(result);
                SetCandidate(result);
                SetStatus("生成完成。请检查透明背景、人物和动作衔接，确认后加入。", false);
            }
            catch (OperationCanceledException)
            { if (!IsDisposed && !Disposing) SetStatus("已取消等待；服务可能仍在处理并计费。请查看服务账户后再决定是否重试。", true); }
            catch (Exception ex) { if (!IsDisposed && !Disposing) ShowFailure("照片生成未完成", ex); }
            finally
            {
                if (generating != null) { generating.Dispose(); generating = null; }
                if (!IsDisposed && !Disposing) SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            generateButton.Enabled = !busy;
            choosePhotoButton.Enabled = !busy;
            importButton.Enabled = !busy;
            keyBox.Enabled = !busy;
            endpointBox.Enabled = !busy;
            modelBox.Enabled = !busy;
            cancelGeneration.Visible = busy;
            importTools.Enabled = !busy;
            acceptButton.Enabled = !busy && candidateImage != null;
        }

        private void SetCandidate(Bitmap bitmap)
        {
            Bitmap old = candidateImage;
            candidateImage = bitmap;
            if (old != null) old.Dispose();
            candidate.Landmarks = null;
            candidate.SpriteSize = bitmap.Size;
            candidate.ImageOffsetX = 0;
            candidate.BodyColor = SpriteImport.SuggestColour(bitmap,true);
            candidate.HandColor = SpriteImport.SuggestColour(bitmap,false);
            candidate.ImageScale = 1;
            candidate.ImageOffsetY = 0;
            scaleBox.Value = 100;
            offsetBox.Value = 0;
            acceptButton.Enabled = generating == null;
            RefreshImport();
            canvas.Invalidate();
        }

        private void ChooseColor(bool body)
        {
            using (var dialog = new ColorDialog { Color = ColorTranslator.FromHtml(body ? candidate.BodyColor : candidate.HandColor), FullOpen = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string value = "#" + dialog.Color.R.ToString("X2") + dialog.Color.G.ToString("X2") + dialog.Color.B.ToString("X2");
                if (body) candidate.BodyColor = value; else candidate.HandColor = value;
                canvas.Invalidate();
            }
        }

        private void PaintPreview(object sender, PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (candidateImage == null)
            {
                TextRenderer.DrawText(e.Graphics, "把 PNG 或 JPG 拖到这里\n\n或在左侧选择图片", Font, canvas.ClientRectangle, Color.FromArgb(152, 158, 176), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }
            double t = clock.Elapsed.TotalSeconds;
            int mode = previewMode.SelectedIndex;
            var pose = new MotionSnapshot { Time = t, Breath = (float)Math.Sin(t * 1.5) };
            if (candidate.Landmarks != null)
            {
                pose.EyeX = (float)Math.Sin(t*1.8);
                pose.EyeY = (float)Math.Cos(t);
                pose.HeadX = pose.EyeX*.5f;
                pose.HeadY = pose.EyeY*.5f;
                pose.BlinkAmount = DesktopGazeDriver.BlinkAt(t);
                if (mode==4) pose.MouthOpen = (float)Math.Max(0,Math.Sin(12*t)*.8);
            }
            if (mode == 1 || mode == 3)
            {
                pose.LeftTap = (float)Math.Max(0, Math.Sin(t * 15));
                pose.RightTap = mode == 1 ? (float)Math.Max(0, -Math.Sin(t * 15)) : 0;
            }
            if (mode == 2 || mode == 3)
            {
                pose.MouseBlend = 1;
                pose.MouseX = (float)Math.Sin(t * 1.8) * 0.8F;
                pose.MouseY = (float)Math.Cos(t * 1.3) * 0.7F;
                double cycle = t % 6;
                pose.LeftClick = cycle < 0.3 ? (float)(1 - cycle / 0.3) : 0;
                pose.RightClick = cycle > 2 && cycle < 2.3 ? (float)(1 - (cycle - 2) / 0.3) : 0;
                pose.Wheel = cycle > 4 && cycle < 4.6 ? (float)Math.Sin((cycle - 4) * 5.2) : 0;
            }
            float scale = Math.Min((float)canvas.Width / 360, (float)canvas.Height / 320);
            var state = e.Graphics.Save();
            e.Graphics.TranslateTransform((canvas.Width - 360 * scale) / 2, (canvas.Height - 320 * scale) / 2);
            e.Graphics.ScaleTransform(scale, scale);
            renderer.Render(e.Graphics, candidate, pose, moving && candidate.Landmarks!=null ? 0F : 1F, candidateImage);
            e.Graphics.Restore(state);
        }

        private void AcceptCharacter()
        {
            if (candidateImage == null || generating != null) return;
            string name = nameBox.Text.Trim();
            if (name.Length == 0) { SetStatus("请给小伙伴起一个名字。", true); nameBox.Focus(); return; }
            string createdDirectory = null;
            try
            {
                string charactersRoot = Path.Combine(dataDirectory, "characters");
                Directory.CreateDirectory(charactersRoot);
                if ((File.GetAttributes(charactersRoot) & FileAttributes.ReparsePoint) != 0) throw new IOException("角色库目录不能是符号链接。");
                if (Directory.GetDirectories(charactersRoot).Length>=128 && LoadCustom(dataDirectory).Count>=128)
                { SetStatus("角色库已满，请先备份并移出不使用的自定义角色。",true); return; }
                string id = Guid.NewGuid().ToString("N");
                createdDirectory = Path.Combine(charactersRoot, id);
                Directory.CreateDirectory(createdDirectory);
                string imagePath = Path.Combine(createdDirectory, "character.png");
                candidateImage.Save(imagePath, ImageFormat.Png);
                var manifest = new CustomManifest { Version = 2, Landmarks = candidate.Landmarks, ImageOffsetX = candidate.ImageOffsetX, Name = name, BodyColor = candidate.BodyColor, HandColor = candidate.HandColor, ImageScale = candidate.ImageScale, ImageOffsetY = candidate.ImageOffsetY };
                string temporaryManifest = Path.Combine(createdDirectory, "character.json.tmp");
                File.WriteAllText(temporaryManifest, new JavaScriptSerializer().Serialize(manifest), System.Text.Encoding.UTF8);
                File.Move(temporaryManifest, Path.Combine(createdDirectory, "character.json"));
                var saved = new CharacterDefinition { Id = "custom-" + id, Landmarks = candidate.Landmarks, SpriteSize = candidateImage.Size, ImageOffsetX = candidate.ImageOffsetX, Name = name, Kind = "custom", ImagePath = imagePath, BodyColor = candidate.BodyColor, HandColor = candidate.HandColor, ImageScale = candidate.ImageScale, ImageOffsetY = candidate.ImageOffsetY };
                createdDirectory = null;
                if (onAccepted != null) onAccepted(saved);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                if (createdDirectory != null)
                {
                    // Only clean the specific files this operation created, never recurse.
                    try
                    {
                        File.Delete(Path.Combine(createdDirectory, "character.png"));
                        File.Delete(Path.Combine(createdDirectory, "character.json.tmp"));
                        File.Delete(Path.Combine(createdDirectory, "character.json"));
                        Directory.Delete(createdDirectory, false);
                    }
                    catch { }
                }
                ShowFailure("无法保存角色", ex);
            }
        }

        public static List<CharacterDefinition> LoadCustom(string dataDirectory)
        {
            var result = new List<CharacterDefinition>();
            string root = Path.GetFullPath(Path.Combine(dataDirectory, "characters"));
            try
            {
                if (!Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return result;
                foreach (string directory in Directory.EnumerateDirectories(root))
                {
                    if (result.Count >= 128) break;
                    try
                    {
                        Guid id;
                        string folder = Path.GetFileName(directory);
                        if (!Guid.TryParseExact(folder, "N", out id) || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) continue;
                        string manifestPath = Path.Combine(directory, "character.json");
                        string imagePath = Path.Combine(directory, "character.png");
                        if (!File.Exists(manifestPath) || !File.Exists(imagePath) || new FileInfo(manifestPath).Length > 8192 || new FileInfo(imagePath).Length > 12 * 1024 * 1024) continue;
                        if ((File.GetAttributes(manifestPath) & FileAttributes.ReparsePoint) != 0 || (File.GetAttributes(imagePath) & FileAttributes.ReparsePoint) != 0) continue;
                        var manifest = new JavaScriptSerializer { MaxJsonLength = 8192, RecursionLimit = 8 }.Deserialize<CustomManifest>(File.ReadAllText(manifestPath));
                        if (manifest == null || (manifest.Version != 1 && manifest.Version != 2) || String.IsNullOrWhiteSpace(manifest.Name) || manifest.Name.Length > 24 || !ValidColor(manifest.BodyColor) || !ValidColor(manifest.HandColor)) continue;
                        if (Single.IsNaN(manifest.ImageScale) || Single.IsInfinity(manifest.ImageScale) || Single.IsNaN(manifest.ImageOffsetY) || Single.IsInfinity(manifest.ImageOffsetY)) continue;
                        if (manifest.Version == 1) { manifest.Landmarks = null; manifest.ImageOffsetX = 0; }
                        if (manifest.Landmarks != null && !ImportedMotion.Valid(manifest.Landmarks)) continue;
                        if (!(manifest.ImageOffsetX >= -55 && manifest.ImageOffsetX <= 55)) continue;
                        Size size;
                        using (var validated = CharacterImageIO.ReadCharacter(CharacterImageIO.ReadLimitedFile(imagePath, 12 * 1024 * 1024))) size = validated.Size;
                        result.Add(new CharacterDefinition { Id = "custom-" + folder, SpriteSize = size, ImageOffsetX = manifest.ImageOffsetX, Landmarks = manifest.Landmarks, Name = manifest.Name, Kind = "custom", ImagePath = imagePath, BodyColor = manifest.BodyColor, HandColor = manifest.HandColor, ImageScale = Math.Max(.6F, Math.Min(1.4F, manifest.ImageScale)), ImageOffsetY = Math.Max(-45F, Math.Min(35F, manifest.ImageOffsetY)) });
                    }
                    catch (Exception) { /* An invalid local entry does not prevent built-in characters starting. */ }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return result;
        }

        private static bool ValidColor(string value)
        {
            if (value == null || value.Length != 7 || value[0] != '#') return false;
            int parsed;
            return Int32.TryParse(value.Substring(1), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out parsed);
        }

        private void ShowFailure(string title, Exception ex)
        {
            string message = ex is InvalidOperationException ? ex.Message : ex is UnauthorizedAccessException ? "无法访问所选文件或角色保存目录，请检查文件权限。" : ex is IOException ? "文件读取或保存失败，请检查文件是否被占用，以及磁盘空间。" : "操作未完成。图片或服务响应格式可能不受支持，请检查素材及设置后重试。";
            SetStatus(title + "。" + message, true);
            MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void SetStatus(string text, bool error)
        { status.Text = text; status.ForeColor = error ? Color.FromArgb(179, 91, 84) : Color.FromArgb(103, 111, 134); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Stop();
                timer.Dispose();
                if (generating != null) generating.Cancel();
                if (selectedPhoto != null && generating == null) Array.Clear(selectedPhoto, 0, selectedPhoto.Length);
                selectedPhoto = null;
                if (keyBox != null) keyBox.Text = "";
                if (rawArt != null) { rawArt.Dispose(); rawArt=null; }
                if (candidateImage != null) { candidateImage.Dispose(); candidateImage = null; }
                renderer.Dispose();
            }
            base.Dispose(disposing);
        }

        public sealed class CustomManifest
        {
            public int Version { get; set; }
            public float[] Landmarks { get; set; }
            public float ImageOffsetX { get; set; }
            public string Name { get; set; }
            public string BodyColor { get; set; }
            public string HandColor { get; set; }
            public float ImageScale { get; set; }
            public float ImageOffsetY { get; set; }
        }

        private sealed class PreviewCanvas : Panel
        {
            public PreviewCanvas() { DoubleBuffered = true; ResizeRedraw = true; }
        }
    }
}
