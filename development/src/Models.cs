using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace VpnDesk
{
    [DataContract]
    public sealed class VpnProfile
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Name = "";
        [DataMember] public string Executable = "";
        [DataMember] public string Arguments = "";
        [DataMember] public List<string> ExtraExecutables = new List<string>();
        [DataMember] public List<string> Services = new List<string>();
        [DataMember] public List<int> ProxyPorts = new List<int>();
        [DataMember] public bool RunAsAdmin;
        [DataMember(EmitDefaultValue = false)] public string IpQuality;
        [DataMember(EmitDefaultValue=false)] public Dictionary<string,string> SubscriptionQualities;
        [DataMember(EmitDefaultValue=false)] public string Website;
        [DataMember(EmitDefaultValue=false)] public Dictionary<string,string> SubscriptionWebsites;
        internal static string ValidWebsite(string value)
        {
            Uri uri;
            if(!Uri.TryCreate(value,UriKind.Absolute,out uri) ||
                (uri.Scheme!=Uri.UriSchemeHttp && uri.Scheme!=Uri.UriSchemeHttps) ||
                uri.UserInfo.Length!=0 || uri.Host.Length==0) return null;
            return uri.AbsoluteUri;
        }
        public string WebsiteFor(string uid)
        {
            string value;
            if(uid!=null)
                return SubscriptionWebsites!=null && SubscriptionWebsites.TryGetValue(uid,out value)?ValidWebsite(value):null;
            if(Website==null && (String.Equals(Path.GetFileName(Executable),"ziyoumao.exe",StringComparison.OrdinalIgnoreCase) || Name=="自由猫"))
                return "https://ziyoumao.cloud/";
            return ValidWebsite(Website);
        }
        internal string QualityFor(string uid)
        {
            string label;
            if(uid!=null && SubscriptionQualities!=null && SubscriptionQualities.TryGetValue(uid,out label))
                return QualityOptions.Contains(label)?label:QualityOptions[0];
            return QualityLabel;
        }
        internal static readonly string[] QualityOptions = {
            "未设置", "静态住宅IP", "动态住宅IP", "动态移动IP", "动态不限量代理",
            "短效住宅代理", "直播专线", "数据中心代理"
        };
        internal string QualityLabel { get { return QualityOptions.Contains(IpQuality) ? IpQuality : QualityOptions[0]; } }

        public string Root { get { return Path.GetDirectoryName(Path.GetFullPath(Executable)); } }
        public List<string> ProcessPaths
        {
            get
            {
                var paths = new List<string> { Path.GetFullPath(Executable) };
                paths.AddRange(ExtraExecutables.Select(x => Path.GetFullPath(Path.Combine(Root, x))));
                return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        public void Validate()
        {
            Guid parsedId;
            if (!Guid.TryParseExact(Id, "N", out parsedId) || String.IsNullOrWhiteSpace(Name)) throw new InvalidDataException("名称不能为空，ID 必须为 32 位 GUID。");
            if (Name.Length > 80) throw new InvalidDataException("名称最多 80 个字符。");
            if (String.IsNullOrWhiteSpace(Executable) || !Path.IsPathRooted(Executable) ||
                !String.Equals(Path.GetExtension(Executable), ".exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择绝对路径的 .exe 启动程序。");
            if (ExtraExecutables == null || Services == null || ProxyPorts == null) throw new InvalidDataException("配置列表不能为空值。");
            if (String.Equals(Root.TrimEnd('\\'), Path.GetPathRoot(Root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请把软件放在独立目录内，不能使用磁盘根目录。");
            foreach (var relative in ExtraExecutables)
            {
                if (String.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.IndexOf(':') >= 0 ||
                    !String.Equals(Path.GetExtension(relative), ".exe", StringComparison.OrdinalIgnoreCase) ||
                    !Paths.IsInside(Path.GetFullPath(Path.Combine(Root, relative)), Root))
                    throw new InvalidDataException("后台程序必须是软件目录内的相对 .exe 路径。");
            }
            if (Services.Any(x => String.IsNullOrWhiteSpace(x) || x.Contains("/") || x.Contains("\\")))
                throw new InvalidDataException("服务名称格式不正确。");
            if (ProxyPorts.Any(p => p < 1 || p > 65535)) throw new InvalidDataException("端口范围必须为 1–65535。");
            if (ProcessPaths.Any(p => String.Equals(p, System.Reflection.Assembly.GetExecutingAssembly().Location, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("不能把管理器自身登记为 VPN 或后台程序。");
        }
    }

    [DataContract]
    public sealed class Settings
    {
        [DataMember] public int Version = 1;
        [DataMember] public bool AutoCheckIp;
        [DataMember] public bool Guardian = true;
        [DataMember] public List<VpnProfile> Profiles = new List<VpnProfile>();

        public void Validate()
        {
            if (Version != 1 || Profiles == null) throw new InvalidDataException("不支持的配置版本或格式。");
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var processes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var services = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ports = new HashSet<int>();
            foreach (var profile in Profiles)
            {
                if (profile == null) throw new InvalidDataException("VPN 配置不能为空。");
                profile.Validate();
                if (!ids.Add(profile.Id)) throw new InvalidDataException("VPN ID 重复。");
                foreach (var path in profile.ProcessPaths)
                    if (!processes.Add(path)) throw new InvalidDataException("不同 VPN 不能管理同一个程序：" + path);
                foreach (var service in profile.Services.Distinct(StringComparer.OrdinalIgnoreCase))
                    if (!services.Add(service)) throw new InvalidDataException("不同 VPN 不能管理同一个服务：" + service);
                foreach (var port in profile.ProxyPorts.Distinct())
                    if (!ports.Add(port)) throw new InvalidDataException("不同 VPN 不能声明同一个代理端口。共享端口请留空，避免清理另一款软件的代理：" + port);
            }
        }
    }

    internal static class Paths
    {
        public static string AppRoot(string executableDirectory)
        {
            var directory = Path.GetFullPath(executableDirectory).TrimEnd(Path.DirectorySeparatorChar);
            if (String.Equals(Path.GetFileName(directory), "bin", StringComparison.OrdinalIgnoreCase)) directory = Path.GetDirectoryName(directory);
            if (String.Equals(Path.GetFileName(directory), "development", StringComparison.OrdinalIgnoreCase)) directory = Path.GetDirectoryName(directory);
            return directory;
        }
        public static bool IsInside(string path, string root)
        {
            return Path.GetFullPath(path).StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        public static void RejectLinks(string path)
        {
            var current = Path.GetFullPath(path);
            while (!String.IsNullOrEmpty(current))
            {
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("请使用真实目录，不能通过符号链接或目录联接管理进程：" + current);
                current = Path.GetDirectoryName(current);
            }
        }
    }

    internal sealed class ConfigStore
    {
        public readonly string FilePath;
        public ConfigStore(string filePath) { FilePath = filePath; }
        public string BackupPath
        {
            get
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath));
                var parent = String.Equals(Path.GetFileName(directory), "data", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(directory) : directory;
                return Path.Combine(parent, "backups", "configuration", Path.GetFileName(FilePath) + ".bak");
            }
        }

        public Settings Load()
        {
            if (!File.Exists(FilePath)) return new Settings();
            try
            {
                using (var stream = File.OpenRead(FilePath))
                {
                    var result = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(stream);
                    if (result == null) throw new InvalidDataException("配置为空。");
                    result.Validate();
                    return result;
                }
            }
            catch (Exception ex) { throw new InvalidDataException("配置无法读取，原文件已保留。请修复配置或从 .bak 恢复。\n" + FilePath, ex); }
        }

        public void Save(Settings settings)
        {
            settings.Validate();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath)));
            var temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(Settings)).WriteObject(stream, settings);
                    stream.Flush(true);
                }
                if (File.Exists(FilePath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(BackupPath));
                    File.Replace(temp, FilePath, BackupPath);
                }
                else File.Move(temp, FilePath);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
