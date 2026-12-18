using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VpnDesk
{
    // Only handle the flat fields emitted by Verge Rev. Never reserialize the subscription data.
    internal sealed class ClashSubscriptions
    {
        internal readonly Dictionary<string,string> Names=new Dictionary<string,string>();
        internal string Current;
        private string path, source;
        private Group currentValue;
        private static readonly Encoding Utf8=new UTF8Encoding(false,true);

        internal static bool Supports(VpnProfile profile)
        {
            return String.Equals(Path.GetFileName(profile.Executable),"clash-verge.exe",StringComparison.OrdinalIgnoreCase);
        }
        internal static ClashSubscriptions Read(VpnProfile profile)
        {
            if(!Supports(profile)) throw new InvalidOperationException("仅支持 Clash Verge。");
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"io.github.clash-verge-rev.clash-verge-rev");
            if(File.Exists(Path.Combine(profile.Root,".config","profiles.yaml")) || File.Exists(Path.Combine(profile.Root,"resources","PORTABLE")) || !String.IsNullOrWhiteSpace(profile.Arguments))
                throw new InvalidOperationException("暂不支持便携模式或自定义启动参数，请在 Clash 中选择订阅。");
            return Load(Path.Combine(folder,"profiles.yaml"));
        }
        internal static ClashSubscriptions Load(string file)
        {
            Paths.RejectLinks(file);
            if(!File.Exists(file)) throw new InvalidOperationException("未找到 Clash Verge Rev 配置，请先在 Clash 中添加订阅。");
            var result=new ClashSubscriptions {path=file,source=Utf8.GetString(File.ReadAllBytes(file))};
            var current=Regex.Matches(result.source,@"(?m)^\uFEFF?current: ([A-Za-z0-9_-]{1,128})\r?$");
            if(current.Count!=1) throw new InvalidDataException("无法识别 Clash 当前订阅，请先在 Clash 中选择订阅。");
            result.currentValue=current[0].Groups[1];
            result.Current=result.currentValue.Value;
            bool items=false, remote=false;
            string id=null,name=null;
            foreach(string line in result.source.Split('\n').Select(x=>x.TrimEnd('\r')).Concat(new[]{"end:"}))
            {
                if(line=="items:") { items=true; continue; }
                if(!items || line.Length==0) continue;
                if(line[0]!=' ')
                {
                    if(remote && id!=null)
                    {
                        if(result.Names.ContainsKey(id)) throw new InvalidDataException("Clash 订阅标识重复。");
                        if(String.IsNullOrWhiteSpace(name)||name.Contains("://")||name.Length>80) name="订阅 "+(result.Names.Count+1);
                        result.Names.Add(id,name);
                    }
                    if(!line.StartsWith("- ")) break;
                    id=Regex.IsMatch(line,@"^- uid: [A-Za-z0-9_-]{1,128}$")?line.Substring(7):null;
                    remote=false; name=null;
                }
                else if(line=="  type: remote") remote=true;
                else if(line.StartsWith("  name: ")) name=line.Substring(8).Trim().Trim('"','\'');
            }
            return result;
        }
        internal void Require(string uid)
        {
            if(!Names.ContainsKey(uid)) throw new InvalidOperationException("订阅已变更，请重新选择。");
        }
        internal void Select(string uid)
        {
            Require(uid);
            if(Current==uid) return;
            string next=source.Substring(0,currentValue.Index)+uid+source.Substring(currentValue.Index+currentValue.Length);
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    var bytes=Utf8.GetBytes(next);
                    stream.Write(bytes,0,bytes.Length);
                    stream.Flush(true);
                }
                if(Utf8.GetString(File.ReadAllBytes(path))!=source) throw new IOException("Clash 配置已更新，请重新选择。");
                File.Replace(temp,path,null);
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }
}
