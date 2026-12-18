using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace VpnDesk
{
    internal sealed class WindowsPlatform : IVpnPlatform
    {
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
        [DllImport("wininet.dll", SetLastError = true)] private static extern bool InternetSetOption(IntPtr internet, int option, IntPtr buffer, int length);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenSCManager(string machine, string database, uint access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenService(IntPtr manager, string name, uint access);
        [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(IntPtr handle);

        internal static string ErrorDetails(Exception exception)
        {
            var messages = new List<string>();
            for (var current = exception; current != null; current = current.InnerException)
            {
                var native = current as Win32Exception;
                var text = current.Message + (native == null ? "" : " [Win32 " + native.NativeErrorCode + "]");
                if(native!=null && messages.Any(m=>m.EndsWith(current.Message,StringComparison.Ordinal)))
                {
                    if(!messages.Any(m=>m.Contains("[Win32 "+native.NativeErrorCode+"]"))) messages.Add("[Win32 "+native.NativeErrorCode+"]");
                }
                else if (!messages.Any(message => message.IndexOf(text, StringComparison.Ordinal) >= 0)) messages.Add(text);
            }
            return String.Join("\n", messages);
        }

        private static void RequireServiceAccess(VpnProfile profile, string name, uint access)
        {
            using (var owned = OwnedService(profile, name)) { }
            var manager = OpenSCManager(null, null, 1);
            if (manager == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法访问 Windows 服务管理器。");
            try
            {
                var handle = OpenService(manager, name, access);
                if (handle == IntPtr.Zero) throw new InvalidOperationException("无法控制「" + profile.Name + "」的服务 " + name + "。", new Win32Exception(Marshal.GetLastWin32Error()));
                CloseServiceHandle(handle);
            }
            finally { CloseServiceHandle(manager); }
        }

        internal static void RetryDenied(string component, Action operation)
        {
            for(int retry=0;;retry++)
            {
                try { operation(); return; }
                catch(Exception ex)
                {
                    Exception cause=ex;
                    while(cause!=null)
                    {
                        var native=cause as Win32Exception;
                        if((native!=null && native.NativeErrorCode==5) || cause is UnauthorizedAccessException) break;
                        cause=cause.InnerException;
                    }
                    if(cause==null) throw;
                    if(retry==3) throw new InvalidOperationException(component+"：重试 3 次后仍被拒绝访问。",ex);
                    Thread.Sleep(200*(retry+1));
                }
            }
        }

        public void CheckStop(VpnProfile profile)
        {
            profile.Validate();
            Find(profile);
            foreach(var name in profile.Services)
                RetryDenied("检查服务 "+name,()=>{
                    using(var service=OwnedService(profile,name))
                    {
                        var status=service.Status;
                        if(status!=ServiceControllerStatus.Stopped && status!=ServiceControllerStatus.StopPending)
                            RequireServiceAccess(profile,name,0x24);
                    }
                });
        }

        internal static string ImagePath(IntPtr handle)
        {
            var buffer = new StringBuilder(32768);
            int size = buffer.Capacity;
            if (!QueryFullProcessImageName(handle, 0, buffer, ref size)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return Path.GetFullPath(buffer.ToString());
        }

        private static List<int> Find(VpnProfile profile)
        {
            List<int> ids=null;
            RetryDenied("核实 "+profile.Name+" 的进程",()=>ids=FindOnce(profile));
            return ids;
        }

        private static List<int> FindOnce(VpnProfile profile)
        {
            profile.Validate();
            var managedPaths = ManagedProcessPaths(profile);
            foreach (var path in managedPaths) Paths.RejectLinks(path);
            var wanted = new HashSet<string>(managedPaths, StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(wanted.Select(Path.GetFileNameWithoutExtension), StringComparer.OrdinalIgnoreCase);
            var ids = new List<int>();
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    try
                    {
                        if (!names.Contains(process.ProcessName)) continue;
                        var handle = OpenProcess(0x1000, false, process.Id);
                        if (handle == IntPtr.Zero)
                        {
                            int error = Marshal.GetLastWin32Error();
                            if (error == 87) continue; // Process already exited.
                            throw new InvalidOperationException("无法核实进程 " + process.ProcessName + "（PID " + process.Id + "）的完整路径。", new Win32Exception(error));
                        }
                        try { if (wanted.Contains(ImagePath(handle))) ids.Add(process.Id); }
                        finally { CloseHandle(handle); }
                    }
                    catch (InvalidOperationException) { throw; }
                    catch (Win32Exception ex) { throw new InvalidOperationException("进程路径检查失败，PID "+process.Id+"。", ex); }
                }
            }
            return ids;
        }

        public bool IsRunning(VpnProfile profile) { return Find(profile).Count > 0; }

        public void CheckStart(VpnProfile profile)
        {
            profile.Validate();
            if (!File.Exists(profile.Executable)) throw new FileNotFoundException("找不到启动程序，请编辑路径。", profile.Executable);
            foreach (var path in profile.ProcessPaths) Paths.RejectLinks(path);
            foreach (var name in profile.Services)
                using (var service = OwnedService(profile, name))
                    if (service.Status != ServiceControllerStatus.Running) RequireServiceAccess(profile, name, 0x14);
        }

        internal static string ServiceExecutable(string command)
        {
            command = Environment.ExpandEnvironmentVariables(command ?? "").Trim();
            if (command.StartsWith("\""))
            {
                var end = command.IndexOf('"', 1);
                if (end > 1) return Path.GetFullPath(command.Substring(1, end - 1));
            }
            // Windows services sometimes register an unquoted path containing spaces.
            int exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exe >= 0) return Path.GetFullPath(command.Substring(0, exe + 4));
            throw new InvalidOperationException("无法解析服务的启动路径。");
        }

        internal static string SharedClashServiceExecutable
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "clash-verge-service", "bin", "clash-verge-service.exe"); }
        }

        internal static bool IsSupportedClashService(VpnProfile profile, string serviceName, string executable)
        {
            return String.Equals(Path.GetFileName(profile.Executable), "clash-verge.exe", StringComparison.OrdinalIgnoreCase) &&
                String.Equals(serviceName, "clash_verge_service", StringComparison.OrdinalIgnoreCase) &&
                String.Equals(Path.GetFullPath(executable), Path.GetFullPath(SharedClashServiceExecutable), StringComparison.OrdinalIgnoreCase);
        }

        internal static List<string> SharedClashCorePaths(VpnProfile profile, string serviceName, string serviceExecutable)
        {
            var paths = new List<string>();
            if (!IsSupportedClashService(profile, serviceName, serviceExecutable)) return paths;
            var serviceRoot = Path.GetDirectoryName(Path.GetDirectoryName(SharedClashServiceExecutable));
            paths.Add(Path.Combine(serviceRoot, "cores", "verge-mihomo.exe"));
            paths.Add(Path.Combine(serviceRoot, "cores", "verge-mihomo-alpha.exe"));
            return paths;
        }

        internal static List<string> ManagedProcessPaths(VpnProfile profile)
        {
            var paths = profile.ProcessPaths;
            if (profile.Services.Contains("clash_verge_service", StringComparer.OrdinalIgnoreCase) &&
                String.Equals(Path.GetFileName(profile.Executable), "clash-verge.exe", StringComparison.OrdinalIgnoreCase))
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\clash_verge_service"))
                {
                    if (key != null)
                    {
                        string command = key.GetValue("ImagePath", "").ToString();
                        ValidateServiceOwner(profile, command, "clash_verge_service");
                        paths.AddRange(SharedClashCorePaths(profile, "clash_verge_service", ServiceExecutable(command)));
                    }
                }
            }
            return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal static void ValidateServiceOwner(VpnProfile profile, string command, string serviceName = null)
        {
            var exe = ServiceExecutable(command);
            Paths.RejectLinks(exe);
            if (!Paths.IsInside(exe, profile.Root) && !IsSupportedClashService(profile, serviceName, exe))
                throw new InvalidOperationException("服务路径既不在软件目录内，也不匹配该软件已识别的独立服务安装位置：" + exe);
            // Unquoted service paths with spaces can resolve to a different executable in Windows.
            if (!(command ?? "").TrimStart().StartsWith("\"") && exe.Contains(" "))
                throw new InvalidOperationException("服务路径包含空格却未加引号，请先修复服务注册路径。");
        }

        internal static List<string> DiscoverServices(string root, string mainExecutable = null)
        {
            var result = new List<string>();
            string main = mainExecutable ?? Path.Combine(root, "clash-verge.exe");
            var profile = new VpnProfile { Executable = main };
            using (var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
            {
                if (services == null) return result;
                foreach (var name in services.GetSubKeyNames())
                {
                    try
                    {
                        using (var key = services.OpenSubKey(name))
                        {
                            var command = key == null ? "" : key.GetValue("ImagePath", "").ToString();
                            string executable = ServiceExecutable(command);
                            if (Paths.IsInside(executable, root) || (File.Exists(main) && IsSupportedClashService(profile, name, executable))) result.Add(name);
                        }
                    }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
                    catch (System.Security.SecurityException) { }
                }
            }
            return result;
        }

        private static ServiceController OwnedService(VpnProfile profile, string name)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name))
            {
                if (key == null) throw new InvalidOperationException("未找到已登记的服务：" + name + "。请在编辑窗口更新配置。");
                ValidateServiceOwner(profile, key.GetValue("ImagePath", "").ToString(), name);
            }
            return new ServiceController(name);
        }

        private static void StopProcess(int pid, HashSet<string> wanted, bool graceful)
        {
            // Each retry acquires a fresh handle and checks ownership before acting.
            uint access=0x1000u | 0x100000u | (graceful?0u:1u);
            var handle=OpenProcess(access,false,pid);
            if(handle==IntPtr.Zero)
            {
                int error=Marshal.GetLastWin32Error();
                if(error==87) return;
                throw new Win32Exception(error);
            }
            try
            {
                if(WaitForSingleObject(handle,0)==0) return;
                string path=ImagePath(handle);
                if(!wanted.Contains(path)) return;
                if(graceful)
                {
                    try
                    {
                        using(var process=Process.GetProcessById(pid))
                            if(process.CloseMainWindow()) WaitForSingleObject(handle,5000);
                    }
                    catch(ArgumentException) { return; }
                    catch(InvalidOperationException) { if(WaitForSingleObject(handle,0)!=0) throw; }
                    return;
                }
                if(WaitForSingleObject(handle,200)==0) return;
                if(!TerminateProcess(handle,0))
                {
                    int code=Marshal.GetLastWin32Error();
                    if(WaitForSingleObject(handle,250)==0) return;
                    throw new Win32Exception(code,"终止 "+Path.GetFileName(path)+"（PID "+pid+"）失败。");
                }
                if(WaitForSingleObject(handle,5000)!=0)
                    throw new InvalidOperationException(Path.GetFileName(path)+"（PID "+pid+"）未能及时退出。");
            }
            finally { CloseHandle(handle); }
        }

        public void Stop(VpnProfile profile)
        {
            profile.Validate();
            CheckStop(profile);
            var proxyBefore = ReadProxy();
            var ownedProxyPorts = profile.ProxyPorts.ToList();
            if (ownedProxyPorts.Count == 0 && proxyBefore.StartsWith("1|", StringComparison.Ordinal))
            {
                var candidatePorts = ParseProxyPorts(proxyBefore.Substring(2));
                if (candidatePorts.Count > 0 && ProxyMatches(proxyBefore.Substring(2), candidatePorts))
                {
                    var processPorts = OwnedTcpPorts.ForProcesses(new HashSet<int>(Find(profile)));
                    if (candidatePorts.All(processPorts.Contains)) ownedProxyPorts = candidatePorts;
                }
            }
            var wanted=new HashSet<string>(ManagedProcessPaths(profile),StringComparer.OrdinalIgnoreCase);
            foreach(var pid in Find(profile))
                RetryDenied("请求退出 "+profile.Name+"（PID "+pid+"）",()=>StopProcess(pid,wanted,true));
            foreach(var name in profile.Services)
                RetryDenied("停止服务 "+name,()=>StopService(profile,name));
            foreach(var pid in Find(profile))
                RetryDenied("关闭 "+profile.Name+"（PID "+pid+"）",()=>StopProcess(pid,wanted,false));
            VerifyReleased(profile);
            if (ownedProxyPorts.Count > 0 && IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(p => ownedProxyPorts.Contains(p.Port)))
                throw new InvalidOperationException("原软件的本地代理端口尚未释放，已停止清理代理和后续切换。");
            CleanupProxy(ownedProxyPorts, proxyBefore);
        }

        private static void StopService(VpnProfile profile, string name)
        {
            using (var service = OwnedService(profile, name))
            {
                try
                {
                    service.Refresh();
                    if (service.Status == ServiceControllerStatus.Stopped) return;
                    if (service.Status == ServiceControllerStatus.StartPending)
                    {
                        var deadline = DateTime.UtcNow.AddSeconds(8);
                        while (service.Status == ServiceControllerStatus.StartPending && DateTime.UtcNow < deadline) { Thread.Sleep(150); service.Refresh(); }
                    }
                    if (service.Status == ServiceControllerStatus.Stopped) return;
                    if (service.Status != ServiceControllerStatus.StopPending)
                    {
                        foreach (var dependent in service.DependentServices)
                            using (dependent)
                                if (dependent.Status != ServiceControllerStatus.Stopped)
                                    throw new InvalidOperationException("仍有运行中的依赖服务：" + dependent.ServiceName);
                        try { service.Stop(); }
                        catch
                        {
                            // The client can stop its own helper between our status query and Stop().
                            service.Refresh();
                            if (service.Status == ServiceControllerStatus.Stopped) return;
                            if (service.Status != ServiceControllerStatus.StopPending) throw;
                        }
                    }
                    service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(12));
                }
                catch (Exception ex)
                {
                    service.Refresh();
                    if (service.Status == ServiceControllerStatus.Stopped) return;
                    throw new InvalidOperationException("停止「" + profile.Name + "」的服务 " + name + " 失败，当前状态：" + service.Status + "。\n" + ErrorDetails(ex), ex);
                }
            }
        }

        public void VerifyReleased(VpnProfile profile)
        {
            // Watch briefly for a supervisor restarting the process, rather than relying on one snapshot.
            for (int i = 0; i < 3; i++)
            {
                if (IsRunning(profile)) throw new InvalidOperationException(profile.Name + " 仍在运行或已自动重启，切换已停止。");
                foreach (var name in profile.Services)
                    using (var service = OwnedService(profile, name))
                        if (service.Status != ServiceControllerStatus.Stopped) throw new InvalidOperationException("服务仍在运行：" + name);
                var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                if (listeners.Any(x => profile.ProxyPorts.Contains(x.Port)))
                    throw new InvalidOperationException("已配置的本地代理端口仍被占用，切换已停止。");
                Thread.Sleep(200);
            }
        }

        public void Start(VpnProfile profile)
        {
            CheckStart(profile);
            foreach (var name in profile.Services)
            {
                using (var service = OwnedService(profile, name))
                {
                    if (service.Status == ServiceControllerStatus.Running) continue;
                    if (service.Status == ServiceControllerStatus.StopPending)
                        service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                    if (service.Status != ServiceControllerStatus.StartPending) service.Start();
                    service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(8));
                }
            }
            var info = new ProcessStartInfo(profile.Executable, profile.Arguments ?? "") { UseShellExecute = true, WorkingDirectory = profile.Root };
            if (profile.RunAsAdmin) info.Verb = "runas";
            using (var process = Process.Start(info)) { }
            for (int i = 0; i < 40; i++) { if (IsRunning(profile)) return; Thread.Sleep(200); }
            throw new InvalidOperationException("启动程序已退出或未在 8 秒内运行，请检查路径、权限与后台程序配置。");
        }

        private static string ReadProxy()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                return key == null ? "" : Convert.ToString(key.GetValue("ProxyEnable", 0)) + "|" + Convert.ToString(key.GetValue("ProxyServer", ""));
        }

        internal static bool ProxyMatches(string server, List<int> ports)
        {
            if (String.IsNullOrWhiteSpace(server) || ports.Count == 0) return false;
            var entries = server.Split(';');
            return entries.All(entry =>
            {
                var value = entry.Trim();
                int equals = value.IndexOf('=');
                if (equals >= 0) value = value.Substring(equals + 1);
                Uri uri;
                if (!Uri.TryCreate("http://" + value, UriKind.Absolute, out uri) || uri.AbsolutePath != "/" || !String.IsNullOrEmpty(uri.UserInfo)) return false;
                IPAddress ip;
                bool local = String.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                    (IPAddress.TryParse(uri.Host.Trim('[', ']'), out ip) && IPAddress.IsLoopback(ip));
                return local && ports.Contains(uri.Port);
            });
        }

        internal static List<int> ParseProxyPorts(string server)
        {
            var result = new List<int>();
            foreach (var entry in (server ?? "").Split(';'))
            {
                string value = entry.Trim(); int equals = value.IndexOf('='); if (equals >= 0) value = value.Substring(equals + 1);
                Uri uri;
                if (!Uri.TryCreate("http://" + value, UriKind.Absolute, out uri) || !String.IsNullOrEmpty(uri.UserInfo)) return new List<int>();
                result.Add(uri.Port);
            }
            return result.Distinct().ToList();
        }

        private static void CleanupProxy(List<int> ports, string before)
        {
            if (!before.StartsWith("1|", StringComparison.Ordinal) || !ProxyMatches(before.Substring(2), ports)) return;
            // Only disable an unchanged manual proxy owned by this profile. PAC, WinHTTP and bypass lists are untouched.
            if (ReadProxy() != before) return;
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", true))
            {
                if (key == null) return;
                key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
            }
            if (!InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0) || !InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "代理已关闭，但系统通知失败，请检查 Windows 代理设置。");
        }
    }
}
