using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace VpnDesk
{
    internal sealed class ScanReport
    {
        public readonly List<VpnProfile> Profiles = new List<VpnProfile>();
        public readonly List<string> Notes = new List<string>();
    }

    internal static class FolderScanner
    {
        private static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "clash-verge.exe", "Clash Verge" }, { "ziyoumao.exe", "自由猫" }, { "v2rayN.exe", "v2rayN" },
            { "FlClash.exe", "FlClash" }, { "hiddify.exe", "Hiddify" }, { "Clash for Windows.exe", "Clash for Windows" },
            { "nekoray.exe", "NekoRay" }, { "nekobox.exe", "NekoBox" }, { "wireguard.exe", "WireGuard" },
            { "openvpn-gui.exe", "OpenVPN GUI" }, { "sing-box-client.exe", "sing-box client" }
        };
        private static readonly string[] Helpers = { "core", "service", "helper", "uninstall", "unins", "setup", "install", "update", "crash", "loopback", "elevate", "wintun", "tapinstall" };
        private static readonly string[] Cores = { "verge-mihomo.exe", "verge-mihomo-alpha.exe", "ziyoumaoCore.exe", "mihomo.exe", "clash.exe", "xray.exe", "v2ray.exe", "sing-box.exe", "nekobox_core.exe", "nekoray_core.exe" };

        public static ScanReport Scan(string directory)
        {
            var report = new ScanReport();
            directory = Path.GetFullPath(directory);
            if (!Directory.Exists(directory)) throw new DirectoryNotFoundException("扫描目录不存在：" + directory);
            if (directory.TrimEnd('\\').Equals(Path.GetPathRoot(directory).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择存放 VPN 的文件夹，不能扫描整个磁盘。");
            var files = new List<string>(); Collect(directory, 0, files, report.Notes);
            var knownMains = files.Where(f => Known.ContainsKey(Path.GetFileName(f))).ToList();
            var mains = new List<string>(knownMains);
            foreach (var group in files.Where(f => !knownMains.Any(m => Paths.IsInside(f, Path.GetDirectoryName(m)))).GroupBy(Path.GetDirectoryName, StringComparer.OrdinalIgnoreCase))
            {
                var candidates = group.Where(f => !Excluded(f) && IsGuiExecutable(f) &&
                    !Path.GetFullPath(f).Equals(System.Reflection.Assembly.GetExecutingAssembly().Location, StringComparison.OrdinalIgnoreCase) &&
                    !Path.GetFileName(f).StartsWith("VpnDesk", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).Equals("VPN Desk.exe", StringComparison.OrdinalIgnoreCase)).ToList();
                if (candidates.Count == 1) mains.Add(candidates[0]);
                else if (candidates.Count > 1) report.Notes.Add("多个可能的主程序，未擅自登记：" + group.Key + "（" + String.Join(", ", candidates.Select(Path.GetFileName)) + "）");
            }
            foreach (var main in mains.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var root = Path.GetDirectoryName(main); string name;
                    if (!Known.TryGetValue(Path.GetFileName(main), out name)) name = Path.GetFileNameWithoutExtension(main);
                    var profile = new VpnProfile { Name = name, Executable = main };
                    foreach (var core in files.Where(f => Paths.IsInside(f, root) && Cores.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)))
                        if (!String.Equals(main, core, StringComparison.OrdinalIgnoreCase)) profile.ExtraExecutables.Add(core.Substring(root.TrimEnd('\\').Length + 1));
                    profile.Services = WindowsPlatform.DiscoverServices(root, main);
                    // Service executables are also registered so a stopped service with an orphan process cannot pass verification.
                    foreach (var serviceFile in files.Where(f => Path.GetDirectoryName(f).Equals(root, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(f).IndexOf("service", StringComparison.OrdinalIgnoreCase) >= 0))
                        if (!String.Equals(main, serviceFile, StringComparison.OrdinalIgnoreCase) && !ExcludedInstaller(serviceFile)) profile.ExtraExecutables.Add(Path.GetFileName(serviceFile));
                    profile.ExtraExecutables = profile.ExtraExecutables.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    profile.Validate(); report.Profiles.Add(profile);
                }
                catch (Exception ex) { report.Notes.Add("未登记 " + main + "：" + ex.Message); }
            }
            return report;
        }

        private static bool ExcludedInstaller(string path)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            return new[] { "setup", "install", "unins", "update" }.Any(x => name.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
        }
        private static bool Excluded(string path) { var name = Path.GetFileNameWithoutExtension(path); return Helpers.Any(x => name.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0) || Cores.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase); }

        internal static bool IsGuiExecutable(string path)
        {
            try
            {
                using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new BinaryReader(stream))
                {
                    if (stream.Length < 128 || reader.ReadUInt16() != 0x5a4d) return false;
                    stream.Position = 0x3c; int offset = reader.ReadInt32();
                    if (offset < 64 || offset + 94L > stream.Length) return false;
                    stream.Position = offset; if (reader.ReadUInt32() != 0x4550) return false;
                    stream.Position = offset + 24; int magic = reader.ReadUInt16();
                    if (magic != 0x10b && magic != 0x20b) return false;
                    stream.Position = offset + 24 + 68; return reader.ReadUInt16() == 2;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static void Collect(string directory, int depth, List<string> files, List<string> notes)
        {
            if (depth > 5 || files.Count >= 3000) { notes.Add("已达到扫描深度或文件数限制：" + directory); return; }
            try
            {
                Paths.RejectLinks(directory);
                foreach (var file in Directory.GetFiles(directory, "*.exe")) { Paths.RejectLinks(file); files.Add(file); if (files.Count >= 3000) break; }
                foreach (var child in Directory.GetDirectories(directory))
                    if (!Path.GetFileName(child).EndsWith(".importing", StringComparison.OrdinalIgnoreCase)) Collect(child, depth + 1, files, notes);
            }
            catch (Exception ex) { if (!(ex is IOException) && !(ex is UnauthorizedAccessException)) throw; notes.Add("跳过无法读取的目录：" + directory); }
        }

        public static int Merge(Settings settings, ScanReport report)
        {
            int added = 0;
            foreach (var profile in report.Profiles)
            {
                if (settings.Profiles.Any(p => p.ProcessPaths.Contains(profile.Executable, StringComparer.OrdinalIgnoreCase))) continue;
                var next = new Settings { Guardian = settings.Guardian, Profiles = settings.Profiles.Concat(new[] { profile }).ToList() };
                try { next.Validate(); settings.Profiles.Add(profile); added++; }
                catch (Exception ex) { report.Notes.Add("未登记「" + profile.Name + "」：" + ex.Message); }
            }
            return added;
        }
    }
}
