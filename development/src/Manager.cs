using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VpnDesk
{
    internal sealed class VpnState
    {
        public VpnProfile Profile;
        public bool Running;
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
        private readonly object gate = new object();
        public string ActiveId { get; private set; }
        public event Action<string> Message;
        public Manager(IVpnPlatform platform) { this.platform = platform; }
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

        public void SwitchTo(VpnProfile target, List<VpnProfile> profiles)
        {
            Locked(() =>
            {
                if (!profiles.Any(x => x.Id == target.Id)) throw new InvalidOperationException("VPN 已从列表移除。");
                platform.CheckStart(target);
                foreach (var other in profiles.Where(x => x.Id != target.Id))
                    try { platform.CheckStop(other); }
                    catch (Exception ex) { throw new InvalidOperationException("切换到「" + target.Name + "」前，无法核实「" + other.Name + "」的退出权限：\n" + ex.Message, ex); }
                ActiveId = null;
                foreach (var other in profiles.Where(x => x.Id != target.Id))
                {
                    Log("释放 " + other.Name + " 的进程、服务和已配置端口…");
                    try { platform.Stop(other); platform.VerifyReleased(other); }
                    catch (Exception ex) { throw new InvalidOperationException("切换到「" + target.Name + "」前，停止「" + other.Name + "」失败：\n" + ex.Message, ex); }
                }
                // Do not launch on uncertain permissions or while a previous client is restarting.
                AssertOthersStopped(target, profiles);
                bool launched = false;
                try
                {
                    if (!platform.IsRunning(target))
                    {
                        Log("启动 " + target.Name + "…");
                        launched = true;
                        platform.Start(target);
                    }
                    if (!platform.IsRunning(target)) throw new InvalidOperationException("启动后未发现已登记的进程，请检查启动路径或增加后台程序。");
                    AssertOthersStopped(target, profiles);
                }
                catch (Exception ex)
                {
                    if (launched)
                    {
                        try { platform.Stop(target); }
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
                platform.Stop(profile);
                platform.VerifyReleased(profile);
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
                    try { platform.Stop(profile); platform.VerifyReleased(profile); }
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
                if (running.Count <= 1) { ActiveId = running.Count == 1 ? running[0].Profile.Id : null; return; }
                if (ActiveId == null || !running.Any(x => x.Profile.Id == ActiveId))
                    throw new InvalidOperationException("检测到多款 VPN 同时运行。请选择要保留的软件，点击「启动 / 切换」。");
                foreach (var extra in running.Where(x => x.Profile.Id != ActiveId))
                {
                    Log("守护：保留当前软件，关闭新打开的 " + extra.Profile.Name);
                    platform.Stop(extra.Profile);
                    platform.VerifyReleased(extra.Profile);
                }
            });
        }
    }
}
