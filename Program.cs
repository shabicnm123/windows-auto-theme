using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

namespace AutoTheme
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                SetProcessDPIAware();
                if (args.Length == 1 && args[0] == "--self-test") { SelfTest(); return 0; }
                if (args.Length == 1 && args[0] == "--location-check")
                {
                    LocatedPosition position = LocationProvider.LocateForDiagnostics();
                    Console.WriteLine("定位实测成功：来源=" + position.Source + "，粗略=" + position.IsApproximate
                        + "。未将坐标发送给地图服务，未修改主题或任务设置。"); return 0;
                }
                if (args.Length == 1 && args[0] == "--ip-check")
                {
                    LocatedPosition position = LocationProvider.LocateIp();
                    Check(position.Source == "IP" && position.IsApproximate && !String.IsNullOrWhiteSpace(position.Country), "真实 IP 服务返回有效粗略位置和国家");
                    Console.WriteLine("IP 查询服务实测成功：已获取有效坐标和国家信息，明确标注为粗略位置。未保存设置，不输出 IP 或经纬度。"); return 0;
                }
                if (args.Length == 2 && args[0] == "--render-ui") { RenderUi(args[1]); return 0; }
                if (args.Length == 1 && args[0] == "--integration-settings") { IntegrationSettings(); return 0; }
                if (args.Length == 1 && args[0] == "--validate-task")
                {
                    TaskSchedulerService.ValidateXmlOnly(new AppConfig { Mode = "Fixed" });
                    TaskSchedulerService.ValidateXmlOnly(new AppConfig { Latitude = 39.9042, Longitude = 116.4074 });
                    Console.WriteLine("两种模式的任务通过 Windows XML 验证，未注册任务。"); return 0;
                }
                bool created;
                using (var mutex = new Mutex(true, "Local\\AutoTheme.Gui-" + TaskSchedulerService.Sid, out created))
                {
                    if (!created) { MessageBox.Show("软件已经打开，请使用现有窗口。", "自动主题"); return 0; }
                    try { Application.Run(new MainForm()); }
                    finally { mutex.ReleaseMutex(); }
                }
                return 0;
            }
            catch (Exception e)
            {
                if (args.Length > 0) Console.Error.WriteLine(e.ToString());
                else MessageBox.Show(e.Message, "自动主题启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
        static void IntegrationSettings()
        {
            TaskSchedulerService.IsolatedTestMode = true;
            if (TaskSchedulerService.ReadStatus().Exists) throw new InvalidOperationException("已有同名隔离任务，未覆盖。");
            var config = new AppConfig { Mode = "Fixed", Country = "测试坐标（非本机位置）" };
            try
            {
                TaskSchedulerService.Save(config);
                WaitForTask();
                var saved = TaskSchedulerService.ReadStatus();
                Check(saved.Exists && saved.Enabled && saved.Config.Mode == "Fixed", "启用并读回设置");
                Check(saved.Config.HasOriginalTheme, "首次启用备份原主题");
                var updated = new AppConfig { Latitude = 39.9042, Longitude = 116.4074, Country = "测试坐标（非本机位置）" };
                TaskSchedulerService.Save(updated);
                WaitForTask();
                var second = TaskSchedulerService.ReadStatus();
                Check(second.Config.Mode == "Solar" && second.Config.Latitude == 39.9042, "更新并恢复配置");
                Check(second.Config.OriginalApps == saved.Config.OriginalApps && second.Config.OriginalSystem == saved.Config.OriginalSystem, "更新不覆盖原始备份");
                TaskSchedulerService.Disable(true);
                Check(!TaskSchedulerService.ReadStatus().Exists, "关闭并删除自有任务");
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object apps = key == null ? null : key.GetValue("AppsUseLightTheme");
                    object system = key == null ? null : key.GetValue("SystemUsesLightTheme");
                    Check(Object.Equals(apps, saved.Config.OriginalApps) && Object.Equals(system, saved.Config.OriginalSystem), "恢复原主题");
                }
                Console.WriteLine("隔离测试通过：启用、读回、更新、保留原始备份、关闭和恢复。未开启正式计划。");
            }
            finally
            {
                if (TaskSchedulerService.ReadStatus().Exists) TaskSchedulerService.Disable(true);
                TaskSchedulerService.IsolatedTestMode = false;
            }
        }
        static void WaitForTask()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ScheduleStatus status;
            do
            {
                Thread.Sleep(200); status = TaskSchedulerService.ReadStatus();
                if (watch.ElapsedMilliseconds > 60000) throw new InvalidOperationException("隔离任务执行超时。");
            }
            while (status.State == 2 || status.State == 4 || status.LastRun.Year < 2000);
            Check(status.LastResult == 0, "即时校正成功，结果=" + status.LastResult);
        }
        static void RenderUi(string path)
        {
            using (var form = new MainForm { SuppressDialogs = true })
            {
                form.Show();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (form.IsWorking && timer.ElapsedMilliseconds < 30000) { Application.DoEvents(); Thread.Sleep(20); }
                Check(!form.IsWorking, "GUI 初始化完成");
                form.PerformLayout(); Application.DoEvents();
                using (var bitmap = new System.Drawing.Bitmap(form.Width, form.Height))
                { form.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, form.Width, form.Height)); bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png); }
                Control previous = null;
                foreach (Control child in form.Controls[0].Controls)
                {
                    if (previous != null) Check(previous.Bottom <= child.Top, "控件不重叠：" + child.Text);
                    previous = child;
                    Check(child.Bottom <= form.Controls[0].ClientSize.Height, "控件未溢出：" + child.Text);
                    Check(child.Height > 0, "控件高度：" + child.Text);
                }
                var sponsorControls = form.Controls.Find("SponsorButton", true);
                Check(sponsorControls.Length == 1, "主窗口提供唯一赞助入口");
                var sponsor = (Button)sponsorControls[0];
                Check(sponsor.Visible && sponsor.Enabled && sponsor.Height >= 34 && sponsor.Text == "赞助支持", "醒目且可点击的赞助按钮");
                Check(sponsor.Parent.Name == "Header" && sponsor.Right <= sponsor.Parent.ClientSize.Width, "赞助按钮位于顶部且未溢出");
                Check(sponsor.Parent.Controls[0].Right <= sponsor.Left, "标题与赞助按钮不重叠");
                bool sponsorChecked = false; Exception sponsorFailure = null;
                using (var closeTimer = new System.Windows.Forms.Timer { Interval = 100 })
                {
                    closeTimer.Tick += delegate
                    {
                        SponsorForm dialog = null;
                        foreach (Form open in Application.OpenForms) if (open is SponsorForm) { dialog = (SponsorForm)open; break; }
                        if (dialog == null) return;
                        closeTimer.Stop();
                        try
                        {
                            Check(dialog.Modal && dialog.Owner == form, "赞助按钮打开独立模态窗口");
                            var qrControls = dialog.Controls.Find("SponsorQrImage", true);
                            Check(qrControls.Length == 1, "赞助窗口显示内嵌图片");
                            var qr = (PictureBox)qrControls[0];
                            Check(qr.Image != null && qr.Image.Width > 100 && qr.Image.Height > 100 && qr.Height > 100, "二维码清晰可用且未被挤压");
                            Check(qr.SizeMode == PictureBoxSizeMode.Zoom, "二维码完整等比例显示、不裁剪");
                            Control previousRow = null;
                            foreach (Control child in dialog.Controls[0].Controls)
                            {
                                if (previousRow != null) Check(previousRow.Bottom <= child.Top, "赞助窗口控件不重叠");
                                Check(child.Bottom <= dialog.Controls[0].ClientSize.Height, "赞助窗口控件未溢出"); previousRow = child;
                            }
                            Check(Screen.FromControl(dialog).WorkingArea.Contains(dialog.Bounds), "赞助窗口完整位于可用屏幕内");
                            using (var bitmap = new System.Drawing.Bitmap(dialog.Width, dialog.Height))
                            {
                                dialog.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, dialog.Width, dialog.Height));
                                bitmap.Save(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)), "sponsor-preview.png"), System.Drawing.Imaging.ImageFormat.Png);
                            }
                            sponsorChecked = true;
                        }
                        catch (Exception e) { sponsorFailure = e; }
                        finally { dialog.Close(); }
                    };
                    closeTimer.Start(); sponsor.PerformClick(); closeTimer.Stop();
                }
                if (sponsorFailure != null) throw sponsorFailure;
                Check(sponsorChecked, "赞助按钮点击、二维码弹窗和关闭流程通过");
                Console.WriteLine("GUI 初始化、主界面与赞助窗口布局检查通过，界面预览已保存。");
            }
        }
        static void Check(bool condition, string message) { if (!condition) throw new Exception("检查失败：" + message); }
        static void SelfTest()
        {
            LocationTests();
            using (var image = SponsorForm.LoadQrImage())
            {
                Check(image.Width > 100 && image.Height > 100, "赞助原图从 EXE 资源加载");
                Check(((System.Drawing.Bitmap)image).GetPixel(image.Width / 2, image.Height / 2).A > 0, "资源流关闭后图片仍可使用");
            }
            using (var dialog = new SponsorForm())
            {
                Check(dialog.CancelButton != null && dialog.FormBorderStyle == FormBorderStyle.FixedDialog, "赞助弹窗可关闭，不新增常驻程序");
            }
            var c = new AppConfig { Mode = "Fixed", Country = "中国", HasOriginalTheme = true, OriginalApps = 0, OriginalSystem = 1 };
            var restored = AppConfig.FromDescription(c.ToDescription());
            Check(restored.Country == "中国" && restored.OriginalApps == 0 && restored.OriginalSystem == 1, "配置往返与备份");
            var ns = (XNamespace)"http://schemas.microsoft.com/windows/2004/02/mit/task";
            string xml = TaskSchedulerService.BuildTaskXml(c, TaskSchedulerService.TaskName, TaskSchedulerService.Sid);
            var doc = XDocument.Parse(xml); var root = doc.Root;
            Check((string)root.Element(ns + "Principals").Element(ns + "Principal").Element(ns + "LogonType") == "InteractiveToken", "当前交互会话");
            Check((string)root.Element(ns + "Settings").Element(ns + "WakeToRun") == "false", "不主动唤醒");
            Check((string)root.Element(ns + "Settings").Element(ns + "RunOnlyIfNetworkAvailable") == "false", "无需网络");
            Check((string)root.Element(ns + "Settings").Element(ns + "MultipleInstancesPolicy") == "IgnoreNew", "禁止并行");
            Check(root.Element(ns + "Triggers").Elements(ns + "CalendarTrigger").CountElements() == 2, "固定模式两次每日触发");
            string command = (string)root.Element(ns + "Actions").Element(ns + "Exec").Element(ns + "Command");
            string arguments = (string)root.Element(ns + "Actions").Element(ns + "Exec").Element(ns + "Arguments");
            Check(command == TaskSchedulerService.PowerShellPath && command.Length + arguments.Length + 3 <= 30000, "独立动作与命令长度");
            Check(!xml.Contains("AutoTheme.exe") && !xml.Contains(AppDomain.CurrentDomain.BaseDirectory), "不依赖 GUI 文件");
            string decoded = System.Text.Encoding.Unicode.GetString(Convert.FromBase64String(arguments.Substring(arguments.IndexOf("-EncodedCommand ", StringComparison.Ordinal) + 16)));
            Check(decoded.Contains("function Get-Plan") && decoded.Contains("-TaskName '" + TaskSchedulerService.TaskName + "'"), "执行逻辑内嵌");
            var solar = new AppConfig { Latitude = 39.9042, Longitude = 116.4074 };
            var solarXml = XDocument.Parse(TaskSchedulerService.BuildTaskXml(solar, TaskSchedulerService.TaskName, TaskSchedulerService.Sid));
            Check(solarXml.Root.Element(ns + "Triggers").Elements(ns + "CalendarTrigger").CountElements() == 1, "太阳模式每日刷新");
            ThemePreview fixedPreview = TaskSchedulerService.Preview(c);
            Check(fixedPreview.LightTime == "07:00" && fixedPreview.DarkTime == "19:00", "内嵌预览只读执行");
            ThemePreview solarPreview = TaskSchedulerService.Preview(solar);
            Check(!String.IsNullOrEmpty(solarPreview.LightTime) && !String.IsNullOrEmpty(solarPreview.TimeZone), "太阳模式内嵌计算");
            using (var form = new MainForm()) { IntPtr handle = form.Handle; Check(handle != IntPtr.Zero && form.Controls.Count > 0, "GUI 构造和句柄创建"); }
            Console.WriteLine("配置、任务定义、内嵌预览与 GUI 冒烟检查通过。命令长度：" + (command.Length + arguments.Length + 3));
        }
        static void LocationTests()
        {
            int count = 0;
            Action<bool, string> test = delegate(bool condition, string label) { Check(condition, "定位：" + label); count++; };
            const string response = "{\"success\":true,\"latitude\":39.9042,\"longitude\":116.4074,\"country\":\"China\",\"country_code\":\"CN\",\"city\":\"Beijing\"}";
            Func<LocatedPosition> ip = () => LocationProvider.ParseIpResponse(response);
            Func<LocatedPosition> windows = () => new LocatedPosition { Latitude = 39.9042, Longitude = 116.4074, Source = "Windows", Accuracy = 50 };
            Func<LocatedPosition> failure = delegate { throw new InvalidOperationException("测试定位不可用"); };
            int ipCalls = 0, countryCalls = 0;
            Action<LocatedPosition> country = delegate(LocatedPosition p) { countryCalls++; p.Country = "中国"; p.CountryCode = "CN"; };
            var result = LocationProvider.LocateCore(null, windows, delegate { ipCalls++; return ip(); }, country);
            test(result.Source == "Windows" && ipCalls == 0 && countryCalls == 1, "Windows 成功不查询 IP");
            test(!result.IsApproximate && result.Accuracy == 50 && result.DisplaySource.Contains("现代接口"), "精度和现代来源");
            result = LocationProvider.LocateCore(null, () => new LocatedPosition { Latitude = 39, Longitude = 116, IsApproximate = true }, ip, country);
            test(result.IsApproximate && result.Warning.Contains("IP 粗略") && result.DisplaySource.Contains("VPN"), "Windows 自身的 IP 位置也标明粗略");
            result = LocationProvider.LocateCore(null, () => new LocatedPosition { Latitude = Double.NaN, Longitude = 0 }, ip, country);
            test(result.Source == "IP" && result.IsApproximate, "Windows 无效坐标也触发兜底");
            countryCalls = 0;
            result = LocationProvider.LocateCore(null, failure, delegate { ipCalls++; return ip(); }, country);
            test(result.Source == "IP" && result.IsApproximate && ipCalls == 1 && countryCalls == 0, "失败降级 IP，国家直接使用 IP 响应");
            test(result.Accuracy == null && result.DisplaySource.Contains("IP 粗略") && result.DisplaySource.Contains("VPN"), "IP 不冒充 GPS 精度");
            test(result.Warning.Contains("网络出口") && result.CountryCode == "CN" && result.Country.Length > 0, "粗略警告和国家");
            var cached = result;
            result = LocationProvider.LocateCore(cached, failure, failure, country);
            test(result.FromCache && result.IsApproximate && result.Longitude == cached.Longitude, "断网沿用缓存");
            test(result.Warning.Contains("缓存") && result.DisplaySource.Contains("核对"), "缓存不冒充新定位");
            bool rejected = false;
            try { LocationProvider.LocateCore(null, failure, failure, country); } catch (InvalidOperationException e) { rejected = e.Message.Contains("手动") && e.Message.Contains("IP"); }
            test(rejected, "无可用位置时显示真实原因，不默认虚假坐标");
            countryCalls = 0;
            result = LocationProvider.LocateCore(cached, windows, ip, country);
            test(countryCalls == 0 && result.CountryCode == "CN", "相同坐标使用国家缓存");
            result = LocationProvider.LocateCore(null, windows, ip, delegate { throw new InvalidOperationException("测试地图不可用"); });
            test(result.Source == "Windows" && result.Warning.Contains("国家查询失败"), "国家失败不丢失坐标");
            var config = new AppConfig { Latitude = cached.Latitude, Longitude = cached.Longitude, Country = cached.Country,
                CountryCode = cached.CountryCode, LocationSource = cached.DisplaySource };
            var restored = LocationProvider.CachedPosition(AppConfig.FromDescription(config.ToDescription()));
            test(restored != null && restored.Source == "IP" && restored.IsApproximate, "IP 来源随任务配置往返");
            config.LocationSource = "Windows 定位，估计精度约 50 米";
            test(LocationProvider.CachedPosition(config).Source == "Windows", "兼容旧版本定位缓存");
            config.LocationSource = "手动填写";
            test(LocationProvider.CachedPosition(config) == null, "手动位置不冒充自动定位");
            foreach (string bad in new string[] { "{}", "{\"success\":false}", "{\"success\":\"true\"}",
                "{\"success\":true,\"latitude\":null,\"longitude\":0}", "{\"success\":true,\"latitude\":91,\"longitude\":0}",
                "{\"success\":true,\"latitude\":0,\"longitude\":181}", "{\"success\":true,\"latitude\":\"NaN\",\"longitude\":0}",
                "{\"success\":true,\"latitude\":true,\"longitude\":false}" })
            {
                rejected = false; try { LocationProvider.ParseIpResponse(bad); } catch (Exception) { rejected = true; }
                test(rejected, "拒绝异常 IP 服务响应");
            }
            result = LocationProvider.ParseIpResponse("{\"success\":true,\"latitude\":0,\"longitude\":0}");
            test(result.Latitude == 0 && result.Longitude == 0 && result.IsApproximate, "零坐标合法但保持粗略标注");
            LocationProvider.VerifyModernInterface();
            test(true, "现代 Windows 类型和异步桥接可加载（未请求位置）");
            Console.WriteLine("通过 " + count + " 项定位分支、缓存和异常响应检查（不联网、不获取本机位置）。");
        }
        static int CountElements(this System.Collections.Generic.IEnumerable<XElement> source)
        {
            int count = 0; foreach (var item in source) count++; return count;
        }
    }
}
