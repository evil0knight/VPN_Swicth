using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VpnDesk
{
    internal sealed class VpnState
    {
        public VpnProfile Profile;
        public string Subscription, SubscriptionName;
        public string Key { get { return Profile.Id+":"+Subscription; } }
        public string Title { get { return Subscription==null?Profile.Name:"clash:"+SubscriptionName; } }
        public bool Running;
        public string Phase;
        public string Error;
    }

    internal interface IVpnPlatform
    {
        void CheckStart(VpnProfile profile);
        void CheckStop(VpnProfile profile);
        bool IsRunning(VpnProfile profile);
        void Stop(VpnProfile profile);
        void VerifyReleased(VpnProfile profile);
        void Start(VpnProfile profile);
    }

    internal sealed class Manager
    {
        private readonly IVpnPlatform platform;
        private readonly NetworkWatch watch;
        public event Action<string> Notice;
        public event Action<string,string> Transition;
        private void Stage(VpnProfile p,string status)
        {
            var handler=Transition;
            if(handler!=null) handler(p.Id,status);
        }
        public string Readiness(VpnProfile p)
        {
            lock(gate) return watch==null?null:watch.Readiness(p);
        }
        private void Report(string message)
        {
            Log(message);
            var notify=Notice;
            if(notify!=null) notify(message);
        }
        private void Release(VpnProfile profile)
        {
            if(platform.IsRunning(profile))
            {
                Stage(profile,"正在退出");
                if(watch!=null) watch.Observe(profile);
            }
            platform.Stop(profile);
            platform.VerifyReleased(profile);
            if(watch!=null) watch.Finish(profile);
        }
        private readonly object gate = new object();
        public string ActiveId { get; private set; }
        public event Action<string> Message;
        public Manager(IVpnPlatform platform) { this.platform = platform; if(platform is WindowsPlatform) watch=new NetworkWatch(Report); }
        private void Log(string text) { var handler = Message; if (handler != null) handler(text); }

        public List<VpnState> Inspect(IEnumerable<VpnProfile> profiles)
        {
            return profiles.Select(p =>
            {
                var state = new VpnState { Profile = p };
                try { state.Running = platform.IsRunning(p); }
                catch (Exception ex) { state.Error = ex.Message; }
                return state;
            }).ToList();
        }

        private void Locked(Action action)
        {
            if (!Monitor.TryEnter(gate)) throw new InvalidOperationException("正在处理另一个操作，请稍后重试。");
            try { action(); } finally { Monitor.Exit(gate); }
        }

        public void SwitchTo(VpnProfile target, List<VpnProfile> profiles, string subscription=null)
        {
            Locked(() =>
            {
                if (!profiles.Any(x => x.Id == target.Id)) throw new InvalidOperationException("VPN 已从列表移除。");
                platform.CheckStart(target);
                if(subscription!=null)
                {
                    var catalog=ClashSubscriptions.Read(target);
                    catalog.Require(subscription);
                    if(catalog.Current!=subscription) platform.CheckStop(target);
                }
                foreach (var other in profiles.Where(x => x.Id != target.Id))
                    try { platform.CheckStop(other); }
                    catch (Exception ex) { throw new InvalidOperationException("切换到「" + target.Name + "」前，无法核实「" + other.Name + "」的退出权限：\n" + ex.Message, ex); }
                ActiveId = null;
                foreach (var other in profiles.Where(x => x.Id != target.Id))
                {
                    Log("释放 " + other.Name + " 的进程、服务和已配置端口…");
                    try { Release(other); }
                    catch (Exception ex) { throw new InvalidOperationException("切换到「" + target.Name + "」前，停止「" + other.Name + "」失败：\n" + ex.Message, ex); }
                }
                // Do not launch on uncertain permissions or while a previous client is restarting.
                AssertOthersStopped(target, profiles);
                bool launched = false;
                try
                {
                    if(subscription!=null)
                    {
                        var catalog=ClashSubscriptions.Read(target);
                        catalog.Require(subscription);
                        if(catalog.Current!=subscription)
                        {
                            Release(target);
                            // Verge can rewrite its index during shutdown. Read the final version.
                            catalog=ClashSubscriptions.Read(target);
                            if(platform.IsRunning(target)) throw new InvalidOperationException("Clash 已自动重启，请退出后重试。");
                            catalog.Select(subscription);
                        }
                    }
                    if (!platform.IsRunning(target))
                    {
                        Stage(target,"启动中");
                        Log("启动 " + target.Name + "…");
                        if(watch!=null) watch.Begin(target);
                        launched = true;
                        platform.Start(target);
                        if(watch!=null) { Thread.Sleep(1200); watch.Observe(target); }
                    }
                    if (!platform.IsRunning(target)) throw new InvalidOperationException("启动后未发现已登记的进程，请检查启动路径或增加后台程序。");
                    AssertOthersStopped(target, profiles);
                    if(subscription!=null && ClashSubscriptions.Read(target).Current!=subscription)
                        throw new InvalidOperationException("Clash 未保留选定订阅，请在客户端检查。");
                }
                catch (Exception ex)
                {
                    if (launched)
                    {
                        try { Release(target); }
                        catch (Exception cleanup) { throw new InvalidOperationException(ex.Message + "\n新启动软件的清理也失败：" + cleanup.Message, ex); }
                    }
                    throw;
                }
                ActiveId = target.Id;
                Log("当前保留：" + target.Name + "。进程运行不代表 VPN 已连接。");
            });
        }

        private void AssertOthersStopped(VpnProfile target, List<VpnProfile> profiles)
        {
            if (profiles.Where(x => x.Id != target.Id).Any(platform.IsRunning))
                throw new InvalidOperationException("另一款 VPN 再次启动，已停止切换。请关闭它的开机启动或自动恢复功能。");
        }

        public void StopOne(VpnProfile profile)
        {
            Locked(() =>
            {
                platform.CheckStop(profile);
                Release(profile);
                if (ActiveId == profile.Id) ActiveId = null;
                Log("已停止：" + profile.Name);
            });
        }

        public void StopAll(List<VpnProfile> profiles)
        {
            Locked(() =>
            {
                foreach (var profile in profiles) platform.CheckStop(profile);
                var errors = new List<string>();
                foreach (var profile in profiles)
                {
                    try { Release(profile); }
                    catch (Exception ex) { errors.Add(profile.Name + "：" + ex.Message); }
                }
                ActiveId = null;
                if (errors.Count != 0) throw new InvalidOperationException(String.Join("\n", errors));
                Log("所有已登记的 VPN 已停止。");
            });
        }

        public void Guard(List<VpnProfile> profiles)
        {
            Locked(() =>
            {
                var states = Inspect(profiles);
                if (states.Any(x => x.Error != null)) return; // Never infer ownership when process access is denied.
                var running = states.Where(x => x.Running).ToList();
                if(watch!=null)
                {
                    foreach(var state in states)
                        if(state.Running) watch.Observe(state.Profile);
                        else watch.Finish(state.Profile);
                }
                if (running.Count <= 1) { ActiveId = running.Count == 1 ? running[0].Profile.Id : null; return; }
                if (ActiveId == null || !running.Any(x => x.Profile.Id == ActiveId))
                    throw new InvalidOperationException("检测到多款 VPN 同时运行。请选择要保留的软件，点击「启动 / 切换」。");
                foreach (var extra in running.Where(x => x.Profile.Id != ActiveId))
                {
                    Log("守护：保留当前软件，关闭新打开的 " + extra.Profile.Name);
                    Release(extra.Profile);
                }
            });
        }
    }
}
