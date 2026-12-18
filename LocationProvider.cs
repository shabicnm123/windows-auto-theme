using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace AutoTheme
{
    public sealed class LocatedPosition
    {
        public double Latitude, Longitude;
        public double? Accuracy;
        public string Country = "", CountryCode = "", Warning = "", City = "", Source = "Windows";
        public bool IsApproximate, FromCache;
        public string DisplaySource
        {
            get
            {
                string label = Source == "IP" ? "IP 粗略定位（受 VPN／代理影响）"
                    : IsApproximate ? "Windows 定位（IP 粗略，受 VPN／代理影响）" : "Windows 定位（现代接口）";
                if (Source == "IP" && !String.IsNullOrEmpty(City)) label += " · " + City;
                if (!IsApproximate && Accuracy.HasValue) label += "，估计精度约 " + Math.Round(Accuracy.Value).ToString(CultureInfo.InvariantCulture) + " 米";
                if (FromCache) label += "（缓存，请核对）";
                return label;
            }
        }
    }

    public static class LocationProvider
    {
        public static LocatedPosition Locate(LocatedPosition cached)
        {
            return LocateCore(cached, LocateWindows, LocateIp, LookupCountry);
        }
        internal static LocatedPosition LocateForDiagnostics()
        {
            // 实测定位分支，但不把得到的坐标发送给地图服务。
            return LocateCore(null, LocateWindows, LocateIp, delegate { });
        }

        internal static LocatedPosition LocateCore(LocatedPosition cached, Func<LocatedPosition> windows,
            Func<LocatedPosition> ip, Action<LocatedPosition> lookupCountry)
        {
            LocatedPosition result = null;
            var errors = new List<string>();
            try { result = windows(); ValidatePosition(result); }
            catch (Exception e) { result = null; errors.Add("Windows 定位：" + e.GetBaseException().Message); }
            if (result == null)
            {
                try { result = ip(); ValidatePosition(result); result.Source = "IP"; result.IsApproximate = true; result.Accuracy = null; }
                catch (Exception e) { result = null; errors.Add("IP 定位：" + e.GetBaseException().Message); }
            }
            if (result == null)
            {
                if (cached != null)
                {
                    ValidatePosition(cached);
                    return new LocatedPosition { Latitude = cached.Latitude, Longitude = cached.Longitude, Country = cached.Country,
                        CountryCode = cached.CountryCode, Accuracy = cached.Accuracy, Source = cached.Source, City = cached.City,
                        IsApproximate = cached.IsApproximate, FromCache = true,
                        Warning = "当前定位不可用，已沿用上次缓存位置；若已移动或改变 VPN，请手动核对。\n" + String.Join("\n", errors) };
                }
                throw new InvalidOperationException("现代 Windows 定位和 IP 粗略定位均未取得有效坐标。\n"
                    + String.Join("\n", errors) + "\n请手动填写经纬度，或先使用固定时间模式。");
            }
            // 仅在用户主动确认后调用；失败不丢失已获取的坐标。
            if (result.Source == "IP")
            {
                result.Warning = "Windows 定位不可用，已使用 IP 粗略位置。它可能是网络出口或 VPN 节点的位置，并非电脑的准确位置。请核对经纬度后再保存。";
                if (String.IsNullOrWhiteSpace(result.Country)) result.Warning += "\n国家未返回，请手动填写。";
                return result;
            }
            if (result.IsApproximate) result.Warning = "Windows 返回的是 IP 粗略位置，不是 GPS 精确定位。VPN／代理可能影响结果，请核对位置后保存。";
            if (cached != null && !String.IsNullOrWhiteSpace(cached.Country) && Math.Abs(cached.Latitude - result.Latitude) < 0.00001
                && Math.Abs(cached.Longitude - result.Longitude) < 0.00001)
            {
                result.Country = cached.Country; result.CountryCode = cached.CountryCode; return result;
            }
            try { lookupCountry(result); }
            catch (Exception e) { result.Warning += (result.Warning.Length == 0 ? "" : "\n") + "坐标已获取，国家查询失败，请手动填写。" + e.GetBaseException().Message; }
            return result;
        }

        static Type WindowsType(string name)
        {
            return Type.GetType("Windows.Devices.Geolocation." + name + ", Windows.Devices.Geolocation, ContentType=WindowsRuntime", true);
        }
        static MethodInfo AsyncBridge()
        {
            var assembly = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
            foreach (MethodInfo method in assembly.GetType("System.WindowsRuntimeSystemExtensions", true).GetMethods())
            {
                ParameterInfo[] p = method.GetParameters();
                if (method.Name == "AsTask" && method.IsGenericMethodDefinition && method.GetGenericArguments().Length == 1
                    && p.Length == 2 && p[1].ParameterType == typeof(CancellationToken)
                    && p[0].ParameterType.IsGenericType && p[0].ParameterType.GetGenericTypeDefinition().FullName == "Windows.Foundation.IAsyncOperation`1")
                    return method;
            }
            throw new InvalidOperationException("缺少 Windows 异步定位桥接接口。");
        }
        internal static void VerifyModernInterface()
        {
            WindowsType("Geolocator"); WindowsType("Geoposition"); WindowsType("Geocoordinate"); AsyncBridge();
        }
        static LocatedPosition LocateWindows()
        {
            Type locatorType = WindowsType("Geolocator"), positionType = WindowsType("Geoposition");
            object locator = Activator.CreateInstance(locatorType);
            MethodInfo getPosition = locatorType.GetMethod("GetGeopositionAsync", new Type[] { typeof(TimeSpan), typeof(TimeSpan) });
            if (getPosition == null) throw new InvalidOperationException("Windows 缺少现代定位接口。");
            object operation = getPosition.Invoke(locator, new object[] { TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(12) });
            using (var cancellation = new CancellationTokenSource(12000))
            {
                var task = (Task)AsyncBridge().MakeGenericMethod(positionType).Invoke(null, new object[] { operation, cancellation.Token });
                try
                {
                    if (!task.Wait(14000)) throw new TimeoutException("等待 Windows 位置超时。");
                    object position = task.GetType().GetProperty("Result").GetValue(task, null);
                    object coordinate = positionType.GetProperty("Coordinate").GetValue(position, null);
                    Type type = WindowsType("Geocoordinate");
                    var result = new LocatedPosition { Source = "Windows", Latitude = NumberProperty(type, coordinate, "Latitude"),
                        Longitude = NumberProperty(type, coordinate, "Longitude") };
                    double precision = NumberProperty(type, coordinate, "Accuracy");
                    if (!Double.IsNaN(precision) && !Double.IsInfinity(precision) && precision >= 0) result.Accuracy = precision;
                    PropertyInfo source = type.GetProperty("PositionSource");
                    if (source != null) result.IsApproximate = String.Equals(Convert.ToString(source.GetValue(coordinate, null), CultureInfo.InvariantCulture), "IPAddress", StringComparison.OrdinalIgnoreCase);
                    ValidatePosition(result); return result;
                }
                finally { if (!task.IsCompleted) cancellation.Cancel(); }
            }
        }
        static double NumberProperty(Type type, object instance, string name)
        {
            PropertyInfo property = type.GetProperty(name);
            if (property == null || instance == null) throw new InvalidOperationException("Windows 未返回有效的 " + name + "。");
            return Convert.ToDouble(property.GetValue(instance, null), CultureInfo.InvariantCulture);
        }
        internal static void ValidatePosition(LocatedPosition position)
        {
            if (position == null || Double.IsNaN(position.Latitude) || Double.IsInfinity(position.Latitude)
                || Double.IsNaN(position.Longitude) || Double.IsInfinity(position.Longitude)
                || Math.Abs(position.Latitude) > 90 || Math.Abs(position.Longitude) > 180)
                throw new InvalidOperationException("定位服务返回的经纬度无效。");
        }
        internal static LocatedPosition CachedPosition(AppConfig config)
        {
            string source = config.LocationSource ?? "";
            if (!config.Latitude.HasValue || !config.Longitude.HasValue || (!source.StartsWith("Windows 定位", StringComparison.Ordinal)
                && !source.StartsWith("IP 粗略", StringComparison.Ordinal))) return null;
            var cached = new LocatedPosition { Latitude = config.Latitude.Value, Longitude = config.Longitude.Value,
                Country = config.Country ?? "", CountryCode = config.CountryCode ?? "", Accuracy = config.Accuracy,
                Source = source.StartsWith("IP 粗略", StringComparison.Ordinal) ? "IP" : "Windows", IsApproximate = source.Contains("IP 粗略") };
            ValidatePosition(cached); return cached;
        }
        internal static LocatedPosition LocateIp()
        {
            return ParseIpResponse(DownloadJson("https://ipwho.is/?fields=success,message,latitude,longitude,country,country_code,city"));
        }
        internal static LocatedPosition ParseIpResponse(string text)
        {
            var json = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);
            object value;
            if (json == null || !json.TryGetValue("success", out value) || !(value is bool) || !(bool)value)
                throw new InvalidOperationException("IP 服务未能定位（可能受网络、服务限额或代理影响）。");
            object lat, lon;
            if (!json.TryGetValue("latitude", out lat) || lat == null || !json.TryGetValue("longitude", out lon) || lon == null)
                throw new InvalidOperationException("IP 服务未返回经纬度。");
            var result = new LocatedPosition { Latitude = JsonCoordinate(lat),
                Longitude = JsonCoordinate(lon), Source = "IP", IsApproximate = true };
            ValidatePosition(result);
            if (json.TryGetValue("country", out value)) result.Country = ShortText(value);
            if (json.TryGetValue("country_code", out value)) result.CountryCode = ShortText(value).ToUpperInvariant();
            if (json.TryGetValue("city", out value)) result.City = ShortText(value);
            if (result.CountryCode.Length > 0)
                try { result.Country = new RegionInfo(result.CountryCode).DisplayName; } catch (ArgumentException) { }
            return result;
        }
        static double JsonCoordinate(object value)
        {
            double coordinate;
            if (!Double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float,
                CultureInfo.InvariantCulture, out coordinate)) throw new InvalidOperationException("IP 服务的经纬度不是有效数字。");
            return coordinate;
        }
        static string ShortText(object value)
        {
            string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            return text.Length <= 80 ? text : text.Substring(0, 80);
        }
        static string DownloadJson(string uri)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.UserAgent = "AutoTheme/1.1 (Windows desktop; user-initiated location lookup)";
            request.Timeout = 10000; request.ReadWriteTimeout = 10000; request.AllowAutoRedirect = false;
            using (var deadline = new Timer(delegate { request.Abort(); }, null, 10000, Timeout.Infinite))
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                // 限制响应大小，避免异常服务响应占用大量内存。
                char[] buffer = new char[65537]; int total = 0, read;
                while (total < buffer.Length && (read = reader.Read(buffer, total, buffer.Length - total)) > 0) total += read;
                if (total > 65536) throw new InvalidOperationException("定位服务响应过大。");
                return new string(buffer, 0, total);
            }
        }

        static void LookupCountry(LocatedPosition position)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string uri = "https://photon.komoot.io/reverse?lat=" + position.Latitude.ToString("R", CultureInfo.InvariantCulture)
                + "&lon=" + position.Longitude.ToString("R", CultureInfo.InvariantCulture) + "&limit=1";
            {
                var json = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(DownloadJson(uri));
                object value;
                if (json == null || !json.TryGetValue("features", out value)) throw new InvalidOperationException("地图服务未返回国家。");
                var features = value as System.Collections.IList;
                if (features == null || features.Count == 0) throw new InvalidOperationException("地图服务未找到此位置。");
                var feature = features[0] as Dictionary<string, object>;
                object properties;
                if (feature == null || !feature.TryGetValue("properties", out properties)) throw new InvalidOperationException("地图服务格式无效。");
                var p = properties as Dictionary<string, object>;
                if (p == null) throw new InvalidOperationException("地图服务格式无效。");
                if (p.TryGetValue("country", out value)) position.Country = Convert.ToString(value, CultureInfo.InvariantCulture);
                if (p.TryGetValue("countrycode", out value)) position.CountryCode = Convert.ToString(value, CultureInfo.InvariantCulture).ToUpperInvariant();
                if (position.Country.Length == 0 && position.CountryCode.Length > 0)
                    try { position.Country = new RegionInfo(position.CountryCode).DisplayName; } catch (ArgumentException) { }
                if (position.Country.Length == 0) throw new InvalidOperationException("国家字段为空。");
            }
        }
    }
}
