using System;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

namespace AutoTheme
{
    public sealed class AppConfig
    {
        public const string Marker = "AutoTheme/v1:";
        public int Version { get; set; }
        public string Mode { get; set; }
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public string Country { get; set; }
        public string CountryCode { get; set; }
        public string LocationSource { get; set; }
        public double? Accuracy { get; set; }
        public string LocatedAt { get; set; }
        public string LightTime { get; set; }
        public string DarkTime { get; set; }
        public bool HasOriginalTheme { get; set; }
        public int? OriginalApps { get; set; }
        public int? OriginalSystem { get; set; }

        public AppConfig()
        {
            Version = 1; Mode = "Solar"; LightTime = "07:00"; DarkTime = "19:00";
            Country = ""; CountryCode = ""; LocationSource = ""; LocatedAt = "";
        }

        public void Validate()
        {
            if (Version != 1 || (Mode != "Solar" && Mode != "Fixed"))
                throw new InvalidOperationException("配置版本或模式无效。");
            DateTime light, dark;
            if (!DateTime.TryParseExact(LightTime, "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out light) || !DateTime.TryParseExact(DarkTime, "HH:mm",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out dark))
                throw new InvalidOperationException("时间格式必须为 HH:mm。");
            if (LightTime == DarkTime) throw new InvalidOperationException("浅色和深色时间不能相同。");
            if ((Latitude.HasValue && (!Finite(Latitude.Value) || Math.Abs(Latitude.Value) > 90)) ||
                (Longitude.HasValue && (!Finite(Longitude.Value) || Math.Abs(Longitude.Value) > 180)))
                throw new InvalidOperationException("纬度范围为 -90～90，经度范围为 -180～180。");
            if (Mode == "Solar" && (!Latitude.HasValue || !Longitude.HasValue))
                throw new InvalidOperationException("日出日落模式需要经纬度，请自动获取或手动填写。");
            if ((OriginalApps.HasValue && OriginalApps != 0 && OriginalApps != 1) ||
                (OriginalSystem.HasValue && OriginalSystem != 0 && OriginalSystem != 1))
                throw new InvalidOperationException("原始主题备份无效。");
            if ((Country ?? "").Length > 100 || (LocationSource ?? "").Length > 300)
                throw new InvalidOperationException("位置说明过长。");
        }

        static bool Finite(double value) { return !Double.IsNaN(value) && !Double.IsInfinity(value); }
        public string ToBase64()
        {
            Validate();
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this)));
        }
        public string ToDescription() { return Marker + ToBase64(); }
        public static AppConfig FromDescription(string value)
        {
            if (value == null || !value.StartsWith(Marker, StringComparison.Ordinal) || value.Length > 16000)
                throw new InvalidOperationException("该任务不是本软件的配置，不能覆盖或删除。");
            AppConfig config = new JavaScriptSerializer().Deserialize<AppConfig>(
                Encoding.UTF8.GetString(Convert.FromBase64String(value.Substring(Marker.Length))));
            if (config == null) throw new InvalidOperationException("任务配置为空。");
            config.Validate(); return config;
        }
    }

    public sealed class ThemePreview
    {
        public bool IsLight { get; set; }
        public string LightTime { get; set; }
        public string DarkTime { get; set; }
        public string Polar { get; set; }
        public string LocalDate { get; set; }
        public string TimeZone { get; set; }
        public string NextRiseUtc { get; set; }
        public string NextSetUtc { get; set; }
    }
}
