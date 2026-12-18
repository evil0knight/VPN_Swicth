using System;
using System.IO;
using System.Linq;

namespace VpnDesk
{
    internal static class PortableImport
    {
        public static VpnProfile Copy(VpnProfile source, string appsRoot, IVpnPlatform platform)
        {
            source.Validate();
            if (source.Services.Count > 0 || WindowsPlatform.DiscoverServices(source.Root, source.Executable).Count > 0)
                throw new InvalidOperationException("这款软件注册了系统服务，不能直接搬迁。请使用原安装器重新安装到 apps 子目录，再编辑启动路径；现有入口可以继续使用。");
            if (platform.IsRunning(source)) throw new InvalidOperationException("请先停止这款 VPN，再收纳副本。");
            Paths.RejectLinks(source.Root); Paths.RejectLinks(appsRoot);
            var destination = Path.Combine(Path.GetFullPath(appsRoot), source.Id);
            if (!Paths.IsInside(destination, appsRoot) || Paths.IsInside(appsRoot, source.Root) || Paths.IsInside(source.Root, appsRoot) ||
                String.Equals(Path.GetFullPath(appsRoot), source.Root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("源目录与收纳目录不能重叠。");
            if (Directory.Exists(destination)) throw new IOException("目标目录已经存在，请先检查 apps 中的旧副本。");
            // A completed copy is moved atomically into place. The source is never deleted.
            var staging = destination + ".importing";
            if (Directory.Exists(staging)) throw new IOException("发现未完成的副本，请先检查：" + staging);
            Directory.CreateDirectory(appsRoot);
            CopyTree(source.Root, staging);
            Directory.Move(staging, destination);
            return new VpnProfile { Id = source.Id, Website=source.Website, SubscriptionWebsites=source.SubscriptionWebsites, IpQuality = source.IpQuality, SubscriptionQualities=source.SubscriptionQualities, Name = source.Name, Executable = Path.Combine(destination, Path.GetFileName(source.Executable)),
                Arguments = source.Arguments, ExtraExecutables = source.ExtraExecutables.ToList(), Services = source.Services.ToList(),
                ProxyPorts = source.ProxyPorts.ToList(), RunAsAdmin = source.RunAsAdmin };
        }

        private static void CopyTree(string source, string destination)
        {
            Paths.RejectLinks(source);
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.GetFiles(source)) { Paths.RejectLinks(file); File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), false); }
            foreach (var folder in Directory.GetDirectories(source)) CopyTree(folder, Path.Combine(destination, Path.GetFileName(folder)));
        }
    }
}
