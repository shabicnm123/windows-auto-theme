using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml.Linq;
using Microsoft.Win32;

namespace AutoTheme
{
    public sealed class ScheduleStatus
    {
        public bool Exists, Enabled;
        public int State, LastResult;
        public DateTime LastRun, NextRun;
        public AppConfig Config;
    }

    public static class TaskSchedulerService
    {
        public static string Sid { get { return WindowsIdentity.GetCurrent().User.Value; } }
        internal static bool IsolatedTestMode;
        public static string TaskName { get { return (IsolatedTestMode ? "AutoTheme-Test-" : "AutoTheme-") + Sid; } }
        public static string PowerShellPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell\\v1.0\\powershell.exe"); } }
        const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        sealed class ComSession : IDisposable
        {
            public dynamic Service, Folder;
            public ComSession()
            {
                Service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
                try { Service.Connect(); Folder = Service.GetFolder("\\"); }
                catch { TaskSchedulerService.Release((object)Service); throw; }
            }
            public void Dispose() { TaskSchedulerService.Release((object)Folder); TaskSchedulerService.Release((object)Service); }
        }
        static void Release(object value) { if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }
        static dynamic Find(ComSession session, string name)
        {
            try { return session.Folder.GetTask(name); }
            catch (FileNotFoundException) { return null; }
            catch (COMException e) { if ((uint)e.ErrorCode == 0x80070002 || (uint)e.ErrorCode == 0x8004130f) return null; throw; }
        }
        static AppConfig ReadOwned(dynamic task)
        {
            XDocument xml = XDocument.Parse((string)task.Xml);
            XElement principal = xml.Root.Element(Ns + "Principals").Element(Ns + "Principal");
            if ((string)principal.Element(Ns + "UserId") != Sid)
                throw new InvalidOperationException("同名任务不属于当前用户，不能覆盖或删除。");
            return AppConfig.FromDescription((string)xml.Root.Element(Ns + "RegistrationInfo").Element(Ns + "Description"));
        }
        public static ScheduleStatus ReadStatus()
        {
            using (var session = new ComSession())
            {
                dynamic task = Find(session, TaskName);
                if (task == null) return new ScheduleStatus();
                try
                {
                    return new ScheduleStatus { Exists = true, Config = ReadOwned(task), Enabled = task.Enabled,
                        State = (int)task.State, LastResult = (int)task.LastTaskResult,
                        LastRun = (DateTime)task.LastRunTime, NextRun = (DateTime)task.NextRunTime };
                }
                finally { Release((object)task); }
            }
        }
        static void StopAndWait(dynamic task)
        {
            task.Enabled = false;
            task.Stop(0);
            var timer = Stopwatch.StartNew();
            while ((int)task.State == 4 || (int)task.State == 2)
            {
                if (timer.ElapsedMilliseconds > 5000) throw new InvalidOperationException("旧任务未能及时停止，请稍后重试。");
                Thread.Sleep(100);
            }
        }
        public static string Save(AppConfig config)
        {
            config.Validate();
            using (var session = new ComSession())
            {
                dynamic previous = Find(session, TaskName);
                bool oldEnabled = false;
                try
                {
                    if (previous != null)
                    {
                        AppConfig saved = ReadOwned(previous);
                        oldEnabled = (bool)previous.Enabled;
                        if (saved.HasOriginalTheme)
                        {
                            config.HasOriginalTheme = true; config.OriginalApps = saved.OriginalApps; config.OriginalSystem = saved.OriginalSystem;
                        }
                    }
                    if (!config.HasOriginalTheme) CaptureOriginal(config);
                    string xml = BuildTaskXml(config, TaskName, Sid);
                    if (previous != null) StopAndWait(previous);
                    dynamic registered = null;
                    try { registered = session.Folder.RegisterTask(TaskName, xml, 6, Sid, null, 3, null); }
                    catch
                    {
                        if (previous != null) previous.Enabled = oldEnabled;
                        throw;
                    }
                    try
                    {
                        if ((string)registered.Definition.RegistrationInfo.Description != config.ToDescription())
                            throw new InvalidOperationException("任务写入校验失败。");
                        try { dynamic running = registered.Run(null); Release((object)running); }
                        catch (Exception e) { return "设置已保存，但即时校正未能启动：" + e.Message; }
                    }
                    finally { Release((object)registered); }
                }
                finally { Release((object)previous); }
            }
            return "设置已写入 Windows 计划任务。现在可以退出或删除此 EXE，自动切换仍会执行。";
        }
        public static void Disable(bool restore)
        {
            using (var session = new ComSession())
            {
                dynamic task = Find(session, TaskName);
                if (task == null) return;
                try
                {
                    AppConfig config = ReadOwned(task);
                    StopAndWait(task);
                    // 先恢复再删除，恢复失败时保留已停止的任务及备份以便重试。
                    if (restore && config.HasOriginalTheme) RestoreOriginal(config);
                    session.Folder.DeleteTask(TaskName, 0);
                }
                finally { Release((object)task); }
            }
        }
        static XElement E(string name, object content) { return new XElement(Ns + name, content); }
        static XElement Daily(string id, string time, DateTime date)
        {
            return new XElement(Ns + "CalendarTrigger", new XAttribute("id", id),
                E("StartBoundary", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T" + time + ":00"),
                E("Enabled", "true"), E("ScheduleByDay", E("DaysInterval", 1)));
        }
        static XElement Event(string id, string provider, int eventId)
        {
            string query = "<QueryList><Query Id=\"0\" Path=\"System\"><Select Path=\"System\">*[System[Provider[@Name='"
                + provider + "'] and EventID=" + eventId + "]]</Select></Query></QueryList>";
            return new XElement(Ns + "EventTrigger", new XAttribute("id", id), E("Enabled", "true"),
                E("Subscription", query), E("Delay", "PT3S"));
        }
        public static string BuildTaskXml(AppConfig config, string name, string sid)
        {
            config.Validate();
            string arguments = WorkerArguments("-TaskName '" + name + "'");
            if ((PowerShellPath.Length + arguments.Length + 3) > 30000)
                throw new InvalidOperationException("计划任务命令超过 30000 字符限制。");
            var triggers = E("Triggers", null);
            if (config.Mode == "Fixed")
            {
                triggers.Add(Daily("FixedLight", config.LightTime, DateTime.Today));
                triggers.Add(Daily("FixedDark", config.DarkTime, DateTime.Today));
            }
            else triggers.Add(Daily("DailyRefresh", "00:05", DateTime.Today));
            triggers.Add(new XElement(Ns + "LogonTrigger", new XAttribute("id", "Logon"), E("Enabled", "true"), E("Delay", "PT3S"), E("UserId", sid)));
            triggers.Add(new XElement(Ns + "SessionStateChangeTrigger", new XAttribute("id", "Unlock"), E("Enabled", "true"), E("Delay", "PT3S"), E("UserId", sid), E("StateChange", "SessionUnlock")));
            triggers.Add(Event("Resume", "Microsoft-Windows-Power-Troubleshooter", 1));
            triggers.Add(Event("TimeChanged", "Microsoft-Windows-Kernel-General", 1));
            var root = new XElement(Ns + "Task", new XAttribute("version", "1.2"),
                E("RegistrationInfo", new object[] { E("Description", config.ToDescription()), E("URI", "\\" + name) }),
                triggers,
                E("Principals", new XElement(Ns + "Principal", new XAttribute("id", "CurrentUser"),
                    E("UserId", sid), E("LogonType", "InteractiveToken"), E("RunLevel", "LeastPrivilege"))),
                E("Settings", new object[] { E("MultipleInstancesPolicy", "IgnoreNew"), E("DisallowStartIfOnBatteries", "false"),
                    E("StopIfGoingOnBatteries", "false"), E("AllowHardTerminate", "true"), E("StartWhenAvailable", "true"),
                    E("RunOnlyIfNetworkAvailable", "false"), E("IdleSettings", new object[] { E("StopOnIdleEnd", "false"), E("RestartOnIdle", "false") }),
                    E("AllowStartOnDemand", "true"), E("Enabled", "true"), E("Hidden", "false"), E("RunOnlyIfIdle", "false"),
                    E("WakeToRun", "false"), E("ExecutionTimeLimit", "PT2M"), E("Priority", 7) }),
                new XElement(Ns + "Actions", new XAttribute("Context", "CurrentUser"),
                    E("Exec", new object[] { E("Command", PowerShellPath), E("Arguments", arguments) })));
            return root.ToString(SaveOptions.DisableFormatting);
        }
        public static string WorkerSource()
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AutoTheme.Worker.ps1"))
            {
                if (stream == null) throw new InvalidOperationException("缺少内嵌执行脚本。");
                using (var reader = new StreamReader(stream, Encoding.UTF8, true)) return reader.ReadToEnd();
            }
        }
        public static string WorkerArguments(string parameters)
        {
            string command = "[Console]::OutputEncoding=[Text.Encoding]::UTF8;\n& {\n" + WorkerSource() + "\n} " + parameters;
            string args = "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand "
                + Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
            if (PowerShellPath.Length + args.Length + 3 > 30000) throw new InvalidOperationException("执行脚本超过命令长度限制。");
            return args;
        }
        public static ThemePreview Preview(AppConfig config)
        {
            config.Validate();
            var start = new ProcessStartInfo(PowerShellPath, WorkerArguments("-Preview -ConfigBase64 '" + config.ToBase64() + "'"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            using (var process = new Process { StartInfo = start })
            {
                process.Start();
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                Task<string> error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(25000)) { process.Kill(); process.WaitForExit(); throw new InvalidOperationException("预览计算超时。"); }
                Task.WaitAll(output, error);
                if (process.ExitCode != 0) throw new InvalidOperationException("预览计算失败：" + error.Result);
                ThemePreview preview = new JavaScriptSerializer().Deserialize<ThemePreview>(output.Result.Trim());
                if (preview == null) throw new InvalidOperationException("预览结果为空。");
                return preview;
            }
        }
        public static void ValidateXmlOnly(AppConfig config)
        {
            using (var session = new ComSession())
            {
                dynamic validated = session.Folder.RegisterTask("AutoTheme-Test-" + Sid,
                    BuildTaskXml(config, "AutoTheme-Test-" + Sid, Sid), 1, Sid, null, 3, null);
                Release((object)validated);
            }
        }
        static void CaptureOriginal(AppConfig config)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath))
            {
                config.OriginalApps = ReadThemeValue(key, "AppsUseLightTheme");
                config.OriginalSystem = ReadThemeValue(key, "SystemUsesLightTheme");
                config.HasOriginalTheme = true;
            }
        }
        static int? ReadThemeValue(RegistryKey key, string name)
        {
            object value = key == null ? null : key.GetValue(name);
            if (value == null) return null;
            if (!(value is int) || ((int)value != 0 && (int)value != 1)) throw new InvalidOperationException("当前主题注册表值不符合预期，未覆盖。");
            return (int)value;
        }
        static void RestoreOriginal(AppConfig config)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryPath))
            {
                RestoreValue(key, "AppsUseLightTheme", config.OriginalApps);
                RestoreValue(key, "SystemUsesLightTheme", config.OriginalSystem);
            }
            IntPtr result;
            SendMessageTimeout(new IntPtr(65535), 26, IntPtr.Zero, "ImmersiveColorSet", 2, 1000, out result);
        }
        static void RestoreValue(RegistryKey key, string name, int? value)
        {
            if (value.HasValue) key.SetValue(name, value.Value, RegistryValueKind.DWord); else key.DeleteValue(name, false);
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr parameter, string text, uint flags, uint timeout, out IntPtr result);
    }
}
