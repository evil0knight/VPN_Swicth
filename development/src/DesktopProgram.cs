using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace VpnDesk
{
    internal static class Program
    {
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h,int message,IntPtr w,IntPtr l);
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            string root=Paths.AppRoot(AppDomain.CurrentDomain.BaseDirectory);
            if(args.Length==2&&args[0].StartsWith("--render-",StringComparison.Ordinal)) return Render(root,args[0],args[1]);
            if(args.Length==2&&args[0]=="--scan")
            {
                try { ScanRequests.Enqueue(root,args[1]); }
                catch(Exception ex) { MessageBox.Show(ex.Message,"无法扫描文件夹"); return 1; }
            }
            if(args.Length>=2&&args[0]=="--wait-for-exit")
            {
                int pid;
                if(!Int32.TryParse(args[1],out pid)||pid==Process.GetCurrentProcess().Id) return 1;
                try { using(var process=Process.GetProcessById(pid)) { if(!process.WaitForExit(12000)) return 1; } }
                catch(ArgumentException) { }
            }
            bool created;
            using(var mutex=new Mutex(true,@"Local\VpnDesk-Manager-v1",out created))
            {
                if(!created) { PostMessage(new IntPtr(0xffff),MainForm.ActivateMessage,IntPtr.Zero,IntPtr.Zero); return 0; }
                try
                {
                    var store=new ConfigStore(Path.Combine(root,"data","settings.json"));
                    string resume=args.Length==4&&args[2]=="--resume"?args[3]:null;
                    Application.Run(new MainForm(root,store.Load(),store,new Manager(new WindowsPlatform()),false,resume)); return 0;
                }
                catch(Exception ex) { MessageBox.Show(ex.Message,"VPN Desk 无法启动",MessageBoxButtons.OK,MessageBoxIcon.Error); return 1; }
                finally { mutex.ReleaseMutex(); }
            }
        }
        private static int Render(string root,string mode,string path)
        {
            try
            {
                var demo=new Settings();
                demo.Profiles.Add(new VpnProfile {Name="Clash Verge",SubscriptionQualities=new System.Collections.Generic.Dictionary<string,string>{{"first","静态住宅IP"}},Executable=Path.Combine(root,"apps","ClashVerge","clash-verge.exe"),Services=new System.Collections.Generic.List<string>{"clash_verge_service"}});
                demo.Profiles.Add(new VpnProfile {Name="自由猫",Executable=Path.Combine(root,"apps","FreeCat","ziyoumao.exe")});
                using(Form form=mode=="--render-editor"?(Form)new ProfileEditor(demo.Profiles[0]):new MainForm(root,demo,null,new Manager(new WindowsPlatform()),true))
                {
                    form.Show(); Application.DoEvents(); var main=form as MainForm;
                    if(main!=null)
                    {
                        if(mode=="--render-small") main.ClientSize=new Size(930,650);
                        if(mode=="--render-settings") main.ShowPreviewPage(3);
                        if(mode=="--render-exit") main.ShowPreviewPage(2);
                        if(mode=="--render-quality") { main.CheckPreviewLayout(); main.ShowPreviewPage(1); }
                        Application.DoEvents();
                    }
                    using(var bitmap=new Bitmap(form.Width,form.Height)) { form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size)); bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png); }
                    form.Close();
                }
                return 0;
            }
            catch(Exception ex) { File.WriteAllText(path+".error.txt",ex.ToString()); return 1; }
        }
    }
}
