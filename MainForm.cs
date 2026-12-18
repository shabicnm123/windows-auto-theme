using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AutoTheme
{
    public sealed class MainForm : Form
    {
        readonly RadioButton solar = new RadioButton { Text = "日出日落（离线计算）", Checked = true, AutoSize = true };
        readonly RadioButton fixedMode = new RadioButton { Text = "自定义固定时间", AutoSize = true };
        readonly TextBox latitude = new TextBox { MaxLength = 24, Dock = DockStyle.Fill };
        readonly TextBox longitude = new TextBox { MaxLength = 24, Dock = DockStyle.Fill };
        readonly TextBox country = new TextBox { MaxLength = 100, Dock = DockStyle.Fill };
        readonly DateTimePicker light = Clock(7), dark = Clock(19);
        readonly Button locate = ButtonOf("自动获取位置", 130), previewButton = ButtonOf("预览时间", 100);
        readonly Button enable = ButtonOf("启用／更新", 120), disable = ButtonOf("关闭自动切换", 130), refresh = ButtonOf("刷新状态", 100);
        readonly Button sponsor = ButtonOf("赞助支持", 132);
        readonly CheckBox restore = new CheckBox { Text = "关闭时恢复启用前的主题（默认保留当前主题）", AutoSize = true };
        readonly Label locationInfo = LabelOf("尚未定位，可手动填写经纬度。"), preview = LabelOf("请选择模式并点击“预览时间”。");
        readonly TextBox status = new TextBox { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, TabStop = false };
        readonly GroupBox locationGroup = new GroupBox { Text = "位置", Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(12) };
        readonly GroupBox clockGroup = new GroupBox { Text = "固定时间", Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(12) };
        bool filling, busy;
        string countryCode = "", source = "", locatedAt = "";
        double? accuracy;
        ScheduleStatus savedStatus = new ScheduleStatus();
        LocatedPosition cachedPosition;
        internal bool IsWorking { get { return busy; } }
        internal bool SuppressDialogs { get; set; }

        public MainForm()
        {
            Text = "自动主题 · 无需常驻";
            Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(630, 795); MinimumSize = new Size(620, 830);
            StartPosition = FormStartPosition.CenterScreen;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 11 };
            for (int i = 0; i < 11; i++) root.RowStyles.Add(new RowStyle(i == 9 ? SizeType.Percent : SizeType.AutoSize, i == 9 ? 100 : 0));
            var title = LabelOf("自动主题"); title.Font = new Font(Font.FontFamily, 16F, FontStyle.Bold); title.Margin = new Padding(0, 0, 0, 8);
            var header = new TableLayoutPanel { Name = "Header", AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 0, 8) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sponsor.Name = "SponsorButton"; sponsor.Height = 40; sponsor.Font = new Font(Font.FontFamily, 10F, FontStyle.Bold);
            sponsor.BackColor = Color.FromArgb(7, 130, 65); sponsor.ForeColor = Color.White;
            sponsor.FlatStyle = FlatStyle.Flat; sponsor.FlatAppearance.BorderSize = 0; sponsor.UseVisualStyleBackColor = false;
            sponsor.AccessibleDescription = "打开微信赞助二维码；自愿支持，不影响任何功能。"; sponsor.Margin = new Padding(12, 0, 0, 0);
            header.Controls.Add(title, 0, 0); header.Controls.Add(sponsor, 1, 0); root.Controls.Add(header, 0, 0);
            root.Controls.Add(LabelOf("写入一次，由 Windows 到点执行；无需托盘或后台常驻程序。"), 0, 1);
            var modes = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(0, 12, 0, 6) };
            modes.Controls.Add(solar); modes.Controls.Add(fixedMode); root.Controls.Add(modes, 0, 2);
            BuildLocation(); root.Controls.Add(locationGroup, 0, 3);
            var clocks = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            clocks.Controls.Add(LabelOf("浅色")); clocks.Controls.Add(light); clocks.Controls.Add(LabelOf("深色")); clocks.Controls.Add(dark);
            clockGroup.Controls.Add(clocks); root.Controls.Add(clockGroup, 0, 4);
            preview.Padding = new Padding(0, 8, 0, 8); preview.MinimumSize = new Size(0, 62); root.Controls.Add(preview, 0, 5);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 4) };
            buttons.Controls.Add(previewButton); buttons.Controls.Add(enable); buttons.Controls.Add(disable); buttons.Controls.Add(refresh); root.Controls.Add(buttons, 0, 6);
            restore.Margin = new Padding(0, 5, 0, 8); root.Controls.Add(restore, 0, 7);
            root.Controls.Add(LabelOf("任务状态（点击刷新查看最新状态；修改后需保存）"), 0, 8);
            status.Text = "正在读取 Windows 计划任务……";
            status.MinimumSize = new Size(0, 70); status.Margin = new Padding(0, 4, 0, 8); root.Controls.Add(status, 0, 9);
            var note = LabelOf("保存后可以退出或删除 EXE；保留 Windows 计划任务即可继续切换。\n关闭功能请重新打开本软件。启用后会立即按当前时间校正主题。");
            note.ForeColor = SystemColors.GrayText; root.Controls.Add(note, 0, 10);
            Controls.Add(root);
            clockGroup.Enabled = false;
            solar.CheckedChanged += delegate { clockGroup.Enabled = !busy && fixedMode.Checked; Changed(false); };
            fixedMode.CheckedChanged += delegate { clockGroup.Enabled = !busy && fixedMode.Checked; Changed(false); };
            latitude.TextChanged += delegate { Changed(true); };
            longitude.TextChanged += delegate { Changed(true); };
            country.TextChanged += delegate { if (!filling) countryCode = ""; Changed(false); };
            light.ValueChanged += delegate { Changed(false); }; dark.ValueChanged += delegate { Changed(false); };
            sponsor.Click += delegate
            {
                try { using (var dialog = new SponsorForm()) dialog.ShowDialog(this); }
                catch (Exception e) { ShowError(e); }
            };
            locate.Click += async delegate { await RunOperation(LocateAsync); };
            previewButton.Click += async delegate { await RunOperation(PreviewAsync); };
            enable.Click += async delegate { await RunOperation(EnableAsync); };
            refresh.Click += async delegate
            {
                await RunOperation(async () => { savedStatus = await Task.Run(() => TaskSchedulerService.ReadStatus()); RenderStatus(); });
            };
            disable.Click += async delegate
            {
                if (MessageBox.Show(this, "关闭 Windows 自动主题切换？\n" + (restore.Checked ? "将恢复启用前的主题。" : "当前主题将保留。"),
                    "确认关闭", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    await RunOperation(DisableAsync);
            };
            Load += async delegate { await RunOperation(InitializeAsync); };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (busy) { e.Cancel = true; MessageBox.Show(this, "操作正在完成，请稍候再退出。", "自动主题", MessageBoxButtons.OK, MessageBoxIcon.Information); }
            };
        }
        static DateTimePicker Clock(int hour)
        {
            return new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true,
                Width = 100, Value = DateTime.Today.AddHours(hour) };
        }
        static Button ButtonOf(string text, int width) { return new Button { Text = text, Width = width, Height = 34, UseVisualStyleBackColor = true }; }
        static Label LabelOf(string text) { return new Label { Text = text, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 6, 4) }; }
        void BuildLocation()
        {
            var table = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 4 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 55)); table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 55)); table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            table.Controls.Add(LabelOf("纬度"), 0, 0); table.Controls.Add(latitude, 1, 0);
            table.Controls.Add(LabelOf("经度"), 2, 0); table.Controls.Add(longitude, 3, 0);
            table.Controls.Add(LabelOf("国家"), 0, 1); table.Controls.Add(country, 1, 1); table.SetColumnSpan(country, 3);
            table.Controls.Add(locationInfo, 0, 2); table.SetColumnSpan(locationInfo, 4);
            var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            row.Controls.Add(locate);
            var permissions = new LinkLabel { Text = "Windows 定位权限", AutoSize = true, Margin = new Padding(12, 9, 0, 0) };
            permissions.LinkClicked += delegate { try { Process.Start("ms-settings:privacy-location"); } catch (Exception e) { ShowError(e); } };
            row.Controls.Add(permissions);
            row.Controls.Add(new Label { Text = "© OpenStreetMap contributors", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(12, 9, 0, 0) });
            table.Controls.Add(row, 0, 3); table.SetColumnSpan(row, 4); locationGroup.Controls.Add(table);
        }
        void Changed(bool coordinates)
        {
            if (filling) return;
            if (coordinates) { source = "手动填写（国家请自行核对）"; accuracy = null; locatedAt = ""; countryCode = ""; cachedPosition = null; locationInfo.Text = source; }
            preview.Text = "设置已修改，尚未写入。点击“预览时间”检查切换时间。";
        }
        void SetBusy(bool value)
        {
            busy = value; UseWaitCursor = value; locationGroup.Enabled = !value; clockGroup.Enabled = !value && fixedMode.Checked;
            solar.Enabled = fixedMode.Enabled = locate.Enabled = previewButton.Enabled = enable.Enabled = refresh.Enabled = !value;
            disable.Enabled = !value && savedStatus.Exists; restore.Enabled = sponsor.Enabled = !value;
        }
        async Task RunOperation(Func<Task> operation)
        {
            if (busy) return;
            SetBusy(true);
            try
            {
                Exception failure = null;
                try { await operation(); } catch (Exception e) { failure = e; }
                if (failure != null)
                {
                    ShowError(failure);
                    try { savedStatus = await Task.Run(() => TaskSchedulerService.ReadStatus()); RenderStatus(); }
                    catch (Exception readError) { status.Text = "无法读取任务状态：" + readError.Message; }
                }
            }
            finally { if (!IsDisposed) SetBusy(false); }
        }
        void ShowError(Exception e)
        {
            if (SuppressDialogs) { status.Text = e.Message; return; }
            MessageBox.Show(this, e.Message, "操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        async Task InitializeAsync()
        {
            savedStatus = await Task.Run(() => TaskSchedulerService.ReadStatus());
            if (savedStatus.Exists) Fill(savedStatus.Config);
            else
            {
                filling = true;
                try { country.Text = RegionInfo.CurrentRegion.DisplayName; locationInfo.Text = "国家为系统地区建议，尚未定位；可修改。"; }
                catch (ArgumentException) { }
                finally { filling = false; }
            }
            RenderStatus();
            if (savedStatus.Exists) await PreviewAsync();
        }
        void Fill(AppConfig config)
        {
            filling = true;
            try
            {
                solar.Checked = config.Mode == "Solar"; fixedMode.Checked = config.Mode == "Fixed";
                latitude.Text = config.Latitude.HasValue ? config.Latitude.Value.ToString("R", CultureInfo.InvariantCulture) : "";
                longitude.Text = config.Longitude.HasValue ? config.Longitude.Value.ToString("R", CultureInfo.InvariantCulture) : "";
                country.Text = config.Country; countryCode = config.CountryCode; source = config.LocationSource;
                accuracy = config.Accuracy; locatedAt = config.LocatedAt;
                light.Value = DateTime.Today.Add(DateTime.ParseExact(config.LightTime, "HH:mm", CultureInfo.InvariantCulture).TimeOfDay);
                dark.Value = DateTime.Today.Add(DateTime.ParseExact(config.DarkTime, "HH:mm", CultureInfo.InvariantCulture).TimeOfDay);
                locationInfo.Text = String.IsNullOrEmpty(source) ? "未定位／手动配置" : source;
                cachedPosition = LocationProvider.CachedPosition(config);
            }
            finally { filling = false; }
        }
        static double? Coordinate(TextBox input)
        {
            if (String.IsNullOrWhiteSpace(input.Text)) return null;
            double value;
            if (!Double.TryParse(input.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                throw new InvalidOperationException("经纬度必须为数字，使用小数点，例如 39.9042。");
            return value;
        }
        AppConfig ReadForm()
        {
            var config = new AppConfig { Mode = solar.Checked ? "Solar" : "Fixed", Latitude = Coordinate(latitude), Longitude = Coordinate(longitude),
                Country = country.Text.Trim(), CountryCode = countryCode, LocationSource = source, Accuracy = accuracy, LocatedAt = locatedAt,
                LightTime = light.Value.ToString("HH:mm", CultureInfo.InvariantCulture), DarkTime = dark.Value.ToString("HH:mm", CultureInfo.InvariantCulture) };
            config.Validate(); return config;
        }
        async Task LocateAsync()
        {
            if (MessageBox.Show(this, "优先尝试现代 Windows 定位，成功后把坐标发送给 Photon 查询国家。\n"
                + "失败时向 ipwho.is 查询 IP 粗略位置，该服务会看到你的公网 IP。\n"
                + "IP 位置可能是 VPN／代理出口，不保证准确，可手动修正。\n"
                + "仅此操作联网，保存后的主题切换完全离线。是否继续？", "位置隐私确认",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            locationInfo.Text = "正在尝试 Windows 定位，失败后使用 IP 粗略定位……";
            LocatedPosition previousPosition = cachedPosition;
            LocatedPosition position = await Task.Run(() => LocationProvider.Locate(previousPosition));
            cachedPosition = position;
            filling = true;
            try
            {
                latitude.Text = position.Latitude.ToString("R", CultureInfo.InvariantCulture); longitude.Text = position.Longitude.ToString("R", CultureInfo.InvariantCulture);
                country.Text = position.Country; countryCode = position.CountryCode; accuracy = position.Accuracy;
                if (!position.FromCache) locatedAt = DateTimeOffset.Now.ToString("o");
                source = position.DisplaySource;
                locationInfo.Text = source;
            }
            finally { filling = false; }
            if (position.Warning.Length > 0) MessageBox.Show(this, position.Warning, "定位说明", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await PreviewAsync();
        }
        async Task PreviewAsync()
        {
            AppConfig config = ReadForm();
            ThemePreview result = await Task.Run(() => TaskSchedulerService.Preview(config));
            string polar = result.Polar == "PolarDay" ? "（极昼）" : result.Polar == "PolarNight" ? "（极夜）" : "";
            preview.Text = result.LocalDate + "  浅色 " + result.LightTime + " ／ 深色 " + result.DarkTime + "  " + polar
                + "\n当前应为" + (result.IsLight ? "浅色" : "深色") + "；使用电脑时区：" + result.TimeZone;
        }
        async Task EnableAsync()
        {
            AppConfig config = ReadForm();
            if (config.Mode == "Solar" && (config.LocationSource ?? "").Contains("IP 粗略")
                && MessageBox.Show(this, "当前使用 IP 粗略位置，可能是 VPN／代理出口而非你的所在地。\n"
                    + "请核对经纬度和预览时间。确认按这个位置计算日出日落并保存？", "确认粗略位置",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            await Task.Run(() => TaskSchedulerService.Preview(config));
            string message = await Task.Run(() => TaskSchedulerService.Save(config));
            savedStatus = await Task.Run(() => TaskSchedulerService.ReadStatus()); RenderStatus();
            await PreviewAsync();
            MessageBox.Show(this, message, "设置已保存", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        async Task DisableAsync()
        {
            bool requestedRestore = restore.Checked;
            await Task.Run(() => TaskSchedulerService.Disable(requestedRestore));
            savedStatus = await Task.Run(() => TaskSchedulerService.ReadStatus()); RenderStatus();
            MessageBox.Show(this, "自动切换已关闭。" + (requestedRestore ? "如有备份，已恢复启用前的主题。" : "当前主题保持不变。"), "自动主题", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        void RenderStatus()
        {
            if (!savedStatus.Exists) { status.Text = "未开启：本软件的计划任务不存在。"; return; }
            status.Text = (savedStatus.Enabled ? "已开启" : "已停止（任务和原始主题备份仍保留，可重试关闭）")
                + " · " + (savedStatus.Config.Mode == "Solar" ? "日出日落模式" : "固定时间模式")
                + "\r\n任务：" + TaskSchedulerService.TaskName;
            if (savedStatus.NextRun.Year > 2000) status.Text += "\r\n下次计划执行：" + savedStatus.NextRun.ToString("yyyy-MM-dd HH:mm:ss");
            if (savedStatus.State == 4 || savedStatus.State == 2) status.Text += "\r\n即时校正正在执行；完成后自动退出。";
            else if (savedStatus.LastRun.Year > 2000)
                status.Text += "\r\n上次执行：" + savedStatus.LastRun.ToString("yyyy-MM-dd HH:mm:ss")
                    + (savedStatus.LastResult == 0 ? "，成功" : "，结果 0x" + unchecked((uint)savedStatus.LastResult).ToString("X8"));
        }
    }

    internal sealed class SponsorForm : Form
    {
        const string ResourceName = "AutoTheme.SponsorWechat.png";
        readonly PictureBox qr = new PictureBox { Name = "SponsorQrImage", Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, Margin = new Padding(0, 12, 0, 12), TabStop = false };

        public SponsorForm()
        {
            Text = "微信赞助 · 感谢支持"; Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(550, 630);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = Color.White;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 4 };
            for (int i = 0; i < 4; i++) root.RowStyles.Add(new RowStyle(i == 2 ? SizeType.Percent : SizeType.AutoSize, i == 2 ? 100 : 0));
            var title = new Label { Text = "感谢你的赞助支持", AutoSize = true, Dock = DockStyle.Fill,
                Font = new Font(Font.FontFamily, 15F, FontStyle.Bold), ForeColor = Color.FromArgb(7, 130, 65), TextAlign = ContentAlignment.MiddleCenter };
            var note = new Label { Text = "微信扫一扫，自愿赞助支持开发。\n不赞助也能使用全部功能。", AutoSize = true,
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(0, 8, 0, 0) };
            qr.Image = LoadQrImage(); qr.AccessibleName = "微信赞助二维码";
            var close = new Button { Name = "CloseSponsor", Text = "关闭", Width = 100, Height = 34,
                DialogResult = DialogResult.Cancel, UseVisualStyleBackColor = true, Anchor = AnchorStyles.None };
            root.Controls.Add(title, 0, 0); root.Controls.Add(note, 0, 1); root.Controls.Add(qr, 0, 2); root.Controls.Add(close, 0, 3);
            Controls.Add(root); CancelButton = close;
        }

        internal static Image LoadQrImage()
        {
            using (var stream = typeof(SponsorForm).Assembly.GetManifestResourceStream(ResourceName))
            {
                if (stream == null) throw new InvalidOperationException("EXE 内缺少微信赞助二维码，请重新下载完整的软件。");
                using (var image = Image.FromStream(stream, true, true)) return new Bitmap(image);
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            var area = Screen.FromControl(Owner ?? this).WorkingArea;
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && qr.Image != null) { var image = qr.Image; qr.Image = null; image.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
