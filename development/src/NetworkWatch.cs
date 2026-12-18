using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using Microsoft.Win32;

namespace VpnDesk
{
    // Read-only observations. No learned values enter the process/service termination lists.
    internal sealed class NetworkWatch
    {
        internal sealed class Snapshot
        {
            internal readonly Dictionary<string,HashSet<string>> Parts=new Dictionary<string,HashSet<string>>();
            internal readonly List<string> Missing=new List<string>();
            internal void Collect(string key,Func<IEnumerable<string>> read)
            {
                try { Parts[key]=new HashSet<string>(read(),StringComparer.OrdinalIgnoreCase); }
                catch(Exception) { Missing.Add(key); }
            }
            internal IEnumerable<string> Changes(Snapshot before)
            {
                foreach(var pair in Parts)
                {
                    HashSet<string> previous;
                    if(!before.Parts.TryGetValue(pair.Key,out previous) || previous.SetEquals(pair.Value)) continue;
                    if(pair.Key=="后台" || pair.Key=="服务" || pair.Key=="TCP")
                    {
                        foreach(var item in pair.Value.Where(x=>!previous.Contains(x))) yield return pair.Key+" "+item;
                    }
                    else yield return pair.Key;
                }
            }
        }
        private sealed class Session
        {
            internal Snapshot Before;
            internal readonly Dictionary<int,string> Children=new Dictionary<int,string>();
            internal readonly HashSet<int> LivePorts=new HashSet<int>();
            internal readonly HashSet<string> Ports=new HashSet<string>();
            internal readonly HashSet<string> Seen=new HashSet<string>();
            internal string Last;
        }
        private readonly Dictionary<string,Session> sessions=new Dictionary<string,Session>();
        private readonly Action<string> report;
        internal NetworkWatch(Action<string> report) { this.report=report; }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct Entry
        {
            public uint size,usage,pid;
            public IntPtr heap;
            public uint module,threads,parent,priority,flags;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string name;
        }
        [DllImport("kernel32.dll")] private static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool Process32First(IntPtr h,ref Entry entry);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool Process32Next(IntPtr h,ref Entry entry);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        private static void Processes(Action<int,int,string> visit)
        {
            var h=CreateToolhelp32Snapshot(2,0);
            if(h==new IntPtr(-1)) throw new InvalidOperationException();
            try
            {
                var item=new Entry {size=(uint)Marshal.SizeOf(typeof(Entry))};
                if(!Process32First(h,ref item)) throw new InvalidOperationException();
                do
                {
                    var process=OpenProcess(0x1000,false,(int)item.pid);
                    if(process==IntPtr.Zero) continue;
                    string path;
                    try { path=WindowsPlatform.ImagePath(process); }
                    catch(Exception) { continue; }
                    finally { CloseHandle(process); }
                    visit((int)item.pid,(int)item.parent,path);
                } while(Process32Next(h,ref item));
                if(Marshal.GetLastWin32Error()!=18) throw new InvalidOperationException();
            }
            finally { CloseHandle(h); }
        }
        [DllImport("iphlpapi.dll")] private static extern uint GetIpForwardTable2(ushort family,out IntPtr table);
        [DllImport("iphlpapi.dll")] private static extern void FreeMibTable(IntPtr table);
        private static IEnumerable<string> Routes()
        {
            IntPtr table;
            if(GetIpForwardTable2(0,out table)!=0) throw new InvalidOperationException();
            try
            {
                int count=Marshal.ReadInt32(table);
                if(count<0 || count>100000) throw new InvalidDataException();
                // MIB_IPFORWARD_ROW2: LUID, index, destination prefix and next hop.
                // Exclude dynamic lifetimes and age so unchanged routes remain stable.
                var bytes=new byte[72];
                for(int i=0;i<count;i++)
                {
                    var row=IntPtr.Add(table,8+i*104);
                    Marshal.Copy(row,bytes,0,bytes.Length);
                    yield return Convert.ToBase64String(bytes)+"|"+Marshal.ReadInt32(row,84);
                }
            }
            finally { FreeMibTable(table); }
        }
        internal static void AddProxy(Snapshot snapshot,bool enabled,string server)
        {
            var hosts=new List<string>();
            var ports=new List<string>();
            foreach(var part in server.Split(new[]{';'},StringSplitOptions.RemoveEmptyEntries))
            {
                int i=part.IndexOf('=');
                string scheme=part.Substring(0,i+1);
                string address=part.Substring(i+1).Trim();
                Uri uri;
                if(Uri.TryCreate(address.Contains("://")?address:"http://"+address,UriKind.Absolute,out uri))
                {
                    hosts.Add(scheme+uri.Scheme+"://"+uri.Host);
                    ports.Add(scheme+uri.Port);
                }
                else hosts.Add(part);
            }
            snapshot.Collect("手动代理开关",()=>new[]{enabled?"开启":"关闭"});
            snapshot.Collect("代理地址",()=>hosts);
            snapshot.Collect("代理端口",()=>ports);
        }

        private static Snapshot Capture(VpnProfile profile,Session session)
        {
            var result=new Snapshot();
            var pids=new HashSet<int>();
            result.Collect("后台",()=>{
                var files=new Dictionary<int,string>();
                var parents=new Dictionary<int,int>();
                // Include validated service-hosted cores outside the UI installation folder.
                var known=new HashSet<string>(WindowsPlatform.ManagedProcessPaths(profile),StringComparer.OrdinalIgnoreCase);
                foreach(var file in known) Paths.RejectLinks(file);
                Processes((pid,parent,path)=>{
                    if(known.Contains(path)) pids.Add(pid);
                    else if(Paths.IsInside(path,profile.Root))
                    {
                        files[pid]=path;
                        parents[pid]=parent;
                    }
                });
                var children=new List<string>();
                // After the parent exits, require the same PID and executable path.
                foreach(var old in session.Children.ToArray())
                {
                    string path;
                    if(files.TryGetValue(old.Key,out path) && String.Equals(path,old.Value,StringComparison.OrdinalIgnoreCase))
                    {
                        pids.Add(old.Key);
                        children.Add(path.Substring(profile.Root.TrimEnd('\\').Length+1));
                    }
                    else session.Children.Remove(old.Key);
                }
                bool added;
                do
                {
                    added=false;
                    foreach(var pair in parents)
                        if(pids.Contains(pair.Value) && pids.Add(pair.Key))
                        {
                            session.Children[pair.Key]=files[pair.Key];
                            children.Add(files[pair.Key].Substring(profile.Root.TrimEnd('\\').Length+1));
                            added=true;
                        }
                } while(added);
                return children;
            });
            result.Collect("服务",()=>{
                var names=new List<string>();
                foreach(string name in WindowsPlatform.DiscoverServices(profile.Root,profile.Executable))
                    using(var service=new ServiceController(name))
                        if(service.Status!=ServiceControllerStatus.Stopped) names.Add(name);
                return names;
            });
            result.Collect("TCP",()=>{
                if(!result.Parts.ContainsKey("后台")) throw new InvalidOperationException();
                session.LivePorts.Clear();
                session.LivePorts.UnionWith(OwnedTcpPorts.ForProcesses(pids));
                var owned=session.LivePorts.Select(port=>port.ToString()).ToList();
                var listeners=IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(ep=>ep.Port.ToString()).ToList();
                if(session.Before==null) return listeners;
                session.Ports.UnionWith(owned);
                return listeners.Where(session.Ports.Contains);
            });
            try
            {
                using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                {
                    AddProxy(result,Convert.ToString(key.GetValue("ProxyEnable",0))=="1",
                        Convert.ToString(key.GetValue("ProxyServer","")));
                    result.Collect("代理例外",()=>new[]{Convert.ToString(key.GetValue("ProxyOverride",""))});
                    result.Collect("自动代理脚本",()=>new[]{Convert.ToString(key.GetValue("AutoConfigURL",""))});
                }
            }
            catch(Exception) { result.Missing.Add("系统代理"); }
            result.Collect("网卡",()=>NetworkInterface.GetAllNetworkInterfaces().Select(n=>n.Id+"="+n.OperationalStatus));
            result.Collect("DNS",()=>NetworkInterface.GetAllNetworkInterfaces().Select(n=>n.Id+"="+String.Join(",",n.GetIPProperties().DnsAddresses.Select(a=>a.ToString()))));
            result.Collect("路由",Routes);
            return result;
        }

        private static string Summary(IEnumerable<string> changes)
        {
            var items=changes.OrderBy(x=>x).ToList();
            return items.Count==0?"无":String.Join("、",items.Take(20))+(items.Count>20?" 等":"");
        }
        private static string Missing(Snapshot a,Snapshot b)
        {
            var missing=a.Missing.Union(b.Missing).ToList();
            return missing.Count==0?"":"。未能对比："+Summary(missing);
        }
        private static string History(VpnProfile p)
        {
            return Path.Combine(Paths.AppRoot(AppDomain.CurrentDomain.BaseDirectory),"data","observations",p.Id+".txt");
        }
        internal static string Evaluate(bool proxy,bool owned,bool tunnel,bool available)
        {
            if(proxy && owned) return "网络已就绪";
            if(!proxy && tunnel && available) return "网络已就绪";
            if(proxy && !owned || !available) return "网络异常";
            return "待确认";
        }

        internal string Readiness(VpnProfile profile)
        {
            Session session;
            try
            {
                if(!sessions.TryGetValue(profile.Id,out session)) session=new Session();
                var current=Capture(profile,session);
                if(current.Missing.Contains("系统代理") || current.Missing.Contains("TCP")) return "待确认";
                bool proxy=current.Parts["手动代理开关"].Contains("开启");
                bool owned=false;
                if(proxy)
                {
                    using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                    {
                        string server=Convert.ToString(key.GetValue("ProxyServer",""));
                        var ports=WindowsPlatform.ParseProxyPorts(server);
                        if(!WindowsPlatform.ProxyMatches(server,ports)) return "待确认";
                        owned=ports.All(n=>session.LivePorts.Contains(n));
                    }
                }
                bool tunnel=false;
                if(session.Before!=null && current.Parts.ContainsKey("路由") && session.Before.Parts.ContainsKey("路由") && session.Before.Parts.ContainsKey("网卡"))
                {
                    foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if(adapter.OperationalStatus!=OperationalStatus.Up || adapter.NetworkInterfaceType==NetworkInterfaceType.Loopback ||
                            session.Before.Parts["网卡"].Contains(adapter.Id+"=Up")) continue;
                        var properties=adapter.GetIPProperties();
                        var indexes=new HashSet<int>();
                        if(adapter.Supports(NetworkInterfaceComponent.IPv4)) indexes.Add(properties.GetIPv4Properties().Index);
                        if(adapter.Supports(NetworkInterfaceComponent.IPv6)) indexes.Add(properties.GetIPv6Properties().Index);
                        foreach(string route in current.Parts["路由"].Except(session.Before.Parts["路由"]))
                        {
                            byte[] bytes=Convert.FromBase64String(route.Split('|')[0]);
                            if(indexes.Contains(BitConverter.ToInt32(bytes,8)) && bytes[40]<=1) { tunnel=true; break; }
                        }
                        if(tunnel) break;
                    }
                }
                return Evaluate(proxy,owned,tunnel,NetworkInterface.GetIsNetworkAvailable());
            }
            catch(Exception) { return "待确认"; }
        }

        internal void Begin(VpnProfile p)
        {
            var session=new Session();
            session.Before=Capture(p,session);
            sessions[p.Id]=session;
            try
            {
                string path=History(p);
                Paths.RejectLinks(path);
                if(!File.Exists(path)) return;
                var previous=File.ReadLines(path).Take(100).ToList();
                var present=session.Before.Parts.SelectMany(pair=>pair.Value.Select(v=>pair.Key+" "+v));
                var overlap=previous.Intersect(present).ToList();
                if(overlap.Count>0) report(p.Name+" 启动前已有上次观察到的项目："+Summary(overlap)+"。请核实归属。");
            }
            catch(Exception) { report(p.Name+" 无法读取上次检测记录。"); }
        }
        internal void Observe(VpnProfile p)
        {
            Session session;
            if(!sessions.TryGetValue(p.Id,out session)) return;
            var current=Capture(p,session);
            var changes=current.Changes(session.Before).ToList();
            session.Seen.UnionWith(changes);
            string next=Summary(changes)+Missing(session.Before,current);
            if(next!=session.Last) report(p.Name+" 运行期间变化："+next);
            session.Last=next;
        }
        internal void Finish(VpnProfile p)
        {
            Session session;
            if(!sessions.TryGetValue(p.Id,out session)) return;
            var after=Capture(p,session);
            var remaining=after.Changes(session.Before).ToList();
            var cleared=session.Seen.Where(x=>after.Parts.ContainsKey(x.Split(' ')[0]) && !remaining.Contains(x)).ToList();
            sessions.Remove(p.Id);
            report(p.Name+" 退出后已恢复："+Summary(cleared)+"。仍有差异："+Summary(remaining)+Missing(session.Before,after));
            HashSet<string> enabled;
            if(after.Parts.TryGetValue("手动代理开关",out enabled) && remaining.Any(x=>x.StartsWith("代理") || x=="手动代理开关"))
            {
                string ports=String.Join("、",after.Parts["代理端口"]);
                report("手动代理已"+enabled.First()+(ports.Length>0?"，配置端口 "+ports:"")+
                    (enabled.Contains("关闭")?"。保留的地址和端口未启用。":"。请核实当前代理。"));
            }
            try
            {
                string path=History(p);
                Paths.RejectLinks(path);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllLines(path,cleared.Where(x=>x.Contains(" ")).Take(100));
            }
            catch(Exception) { report(p.Name+" 无法保存检测记录。"); }
        }
    }
}
