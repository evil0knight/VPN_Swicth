using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VpnDesk
{
    internal sealed class MainForm : Form
    {
        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
        [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr h,uint message,uint action,IntPtr info);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern int RegisterWindowMessage(string name);
        internal static readonly int ActivateMessage=RegisterWindowMessage("VpnDesk.Activate.v2");
        private readonly string root;
        private readonly ConfigStore store;
        private Settings settings;
        private readonly Manager manager;
        private readonly bool preview;
        private readonly Panel main=new Panel(), side=new Panel(), pageHost=new Panel();
        private readonly VerticalCardList cards=new VerticalCardList();
        private readonly Dictionary<string,VpnCard> cardViews=new Dictionary<string,VpnCard>();
        private List<VpnState> rows=new List<VpnState>();
        private List<VpnState> states=new List<VpnState>();
        private readonly CheckBox guardian=new CheckBox();
        private readonly List<Control> actions=new List<Control>();
        private readonly Dictionary<string,string> lastStateErrors=new Dictionary<string,string>();
        private readonly List<SoftButton> nav=new List<SoftButton>();
        private readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer {Interval=60000};
        private readonly SemaphoreSlim actionGate=new SemaphoreSlim(1,1);
        private Panel listPage, exitPage, settingsPage;
        private Label empty;
        private readonly TextBox diagnostics=new TextBox {ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,BackColor=Color.White,BorderStyle=BorderStyle.None,Text="网络已就绪表示本地代理已监听或新网卡已有默认路由。实际出口请在「检测 IP 出口」核实。"};
        private void ShowDiagnostics(string text)
        {
            if(IsDisposed || !IsHandleCreated) return;
            if(InvokeRequired) { BeginInvoke(new Action<string>(ShowDiagnostics),text); return; }
            diagnostics.Text=DateTime.Now.ToString("HH:mm:ss")+"  "+text+Environment.NewLine+Environment.NewLine+
                diagnostics.Text.Substring(0,Math.Min(4000,diagnostics.Text.Length));
        }
        private readonly List<QualityTab> qualityTabs=new List<QualityTab>();
        private string selectedQuality=VpnProfile.QualityOptions[0];
        private readonly FlowLayoutPanel header=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Margin=Padding.Empty};
        private readonly TableLayoutPanel qualityHeader=new TableLayoutPanel {Dock=DockStyle.Fill,Margin=new Padding(0,0,0,12),RowCount=1};
        private bool qualityMode;
        private ContextMenuStrip cardMenu;
        private readonly Label exitStatus=Ui.Label("尚未检测",10F,Ui.Ink,false);
        private readonly CheckBox autoCheck=new CheckBox {Text="启动后自动检测",AutoSize=true,Anchor=AnchorStyles.Left};
        private Button checkButton;
        private int checkVersion;
        private NotifyIcon tray;
        private string selectedId, lastGuardError;
        private bool busy, refreshing, allowExit, changingGuardian;

        public MainForm(string root,Settings settings,ConfigStore store,Manager manager,bool preview,string initialAction=null)
        {
            SuspendLayout(); this.root=root; this.settings=settings; this.store=store; this.manager=manager; this.preview=preview;
            Text="VPN Desk — VPN 管理器"; Font=new Font("Microsoft YaHei UI",9F); ForeColor=Ui.Ink; BackColor=Color.White;
            FormBorderStyle=FormBorderStyle.None; ClientSize=new Size(1040,690); MinimumSize=new Size(900,600); StartPosition=FormStartPosition.CenterScreen;
            DoubleBuffered=true; KeyPreview=true;
            try { Icon=Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location); } catch(ArgumentException) { Icon=SystemIcons.Application; }
            BuildLayout(); AutoScaleDimensions=new SizeF(96F,96F); AutoScaleMode=AutoScaleMode.Dpi; ResumeLayout(true);
            FormClosed+=(s,e)=> { if(cardMenu!=null) cardMenu.Dispose(); };
            manager.Transition+=OnTransition; manager.Notice+=ShowDiagnostics; manager.Message+=AppendLog; guardian.Checked=settings.Guardian; guardian.CheckedChanged+=(s,e)=>ChangeGuardian();
            timer.Tick+=async(s,e)=> { await ProcessScanRequests(); await RefreshState(true); };
            Shown+=async(s,e)=> { if(!preview) { AppendLog(IsAdmin()?"管理员权限已确认。":"当前为普通权限，操作系统服务前会请求授权。"); await ProcessScanRequests(); if(initialAction!=null) await RunCommand(initialAction); await RefreshState(true); timer.Start(); } };
            FormClosing+=OnClosing;
            if(!preview) BuildTray();
            AllowDrop=true;
            DragEnter+=(s,e)=> { if(e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect=DragDropEffects.Copy; };
            DragDrop+=async(s,e)=> { if(preview) return; foreach(var folder in (string[])e.Data.GetData(DataFormats.FileDrop)) if(Directory.Exists(folder)) ScanRequests.Enqueue(root,folder); await ProcessScanRequests(); };
            if(preview) { states=settings.Profiles.Select((p,i)=>new VpnState{Profile=p,Running=i==0}).ToList(); ApplyStates(); AppendLog("管理器已就绪。启用另一款 VPN 时，会先停止当前软件。"); }
        }

        private void BuildLayout()
        {
            var shell=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Margin=Padding.Empty,Padding=Padding.Empty};
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,184)); shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute,48)); shell.RowStyles.Add(new RowStyle(SizeType.Percent,100)); Controls.Add(shell);
            var brand=new Panel {Dock=DockStyle.Fill,BackColor=Ui.Sidebar,Margin=Padding.Empty};
            var logo=new Panel {Bounds=new Rectangle(18,12,23,23),BackColor=Ui.Sidebar}; logo.Paint+=(s,e)=>e.Graphics.DrawIcon(Icon,new Rectangle(0,0,23,23));
            var brandText=Ui.Label("VPN Desk",11F,Ui.Ink,true); brandText.SetBounds(49,8,130,32); brand.Controls.AddRange(new Control[]{logo,brandText});
            shell.Controls.Add(brand,0,0); Drag(brand); Drag(brandText);
            var top=new Panel {Dock=DockStyle.Fill,BackColor=Color.White,Margin=Padding.Empty}; shell.Controls.Add(top,1,0);
            Drag(top);
            var windows=new FlowLayoutPanel {Dock=DockStyle.Right,Width=132,FlowDirection=FlowDirection.LeftToRight,WrapContents=false,Margin=Padding.Empty};
            foreach(var glyph in new[]{"min","max","close"})
            {
                var kind=glyph; var button=new SoftButton {Glyph=kind,Borderless=true,Width=44,Height=42,Margin=Padding.Empty,AccessibleName=kind=="close"?"关闭到托盘":kind=="max"?"最大化或还原":"最小化"};
                button.Click+=(s,e)=> { if(kind=="close") Close(); else if(kind=="min") WindowState=FormWindowState.Minimized; else { MaximizedBounds=Screen.FromHandle(Handle).WorkingArea; WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized; } }; windows.Controls.Add(button);
            }
            top.Controls.Add(windows);
            side.Dock=DockStyle.Fill; side.BackColor=Ui.Sidebar; side.Margin=Padding.Empty; shell.Controls.Add(side,0,1);
            var navigation=new FlowLayoutPanel {Dock=DockStyle.Top,Height=208,Padding=new Padding(10,15,10,0),FlowDirection=FlowDirection.TopDown,WrapContents=false};
            var names=new[]{"VPN 软件","IP 质量","检测 IP 出口","设置"}; var glyphs=new[]{"switch","quality","exit","settings"};
            for(int i=0;i<names.Length;i++) { int page=i; var b=new SoftButton {Text=names[i],Glyph=glyphs[i],Borderless=true,Width=164,Height=38,Margin=new Padding(0,0,0,5),Selected=i==0,AccessibleName=names[i]+"页面"}; b.Click+=(s,e)=>ShowPage(page); navigation.Controls.Add(b); nav.Add(b); }
            side.Controls.Add(navigation);
            var bottom=new Panel {Dock=DockStyle.Bottom,Height=100};
            var help=new SoftButton {Text="使用说明",Glyph="folder",Borderless=true,Bounds=new Rectangle(10,6,164,36)}; help.Click+=(s,e)=>ShowHelp(); bottom.Controls.Add(help);
            var version=Ui.Label("v0.3.2  ·  本地保存",8F,Ui.Muted,false); version.SetBounds(22,51,150,28); bottom.Controls.Add(version); side.Controls.Add(bottom);
            main.Dock=DockStyle.Fill; main.Margin=Padding.Empty; shell.Controls.Add(main,1,1);
            pageHost.Dock=DockStyle.Fill; pageHost.Margin=Padding.Empty; main.Controls.Add(pageHost);
            BuildList(); BuildExit(); BuildSettings(); ShowPage(0);
        }

        private static void Drag(Control control)
        {
            control.MouseDown+=(s,e)=> { if(e.Button!=MouseButtons.Left) return; var form=control.FindForm(); ReleaseCapture(); SendMessage(form.Handle,0xA1,new IntPtr(2),IntPtr.Zero); };
            control.DoubleClick+=(s,e)=> { var form=(MainForm)control.FindForm(); form.MaximizedBounds=Screen.FromHandle(form.Handle).WorkingArea; form.WindowState=form.WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized; };
        }

        private Panel Page()
        {
            var page=new Panel {Dock=DockStyle.Fill,Padding=new Padding(25,15,25,15),BackColor=Color.White}; pageHost.Controls.Add(page); return page;
        }
        private void BuildList()
        {
            listPage=Page();
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,50));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));

            listPage.Controls.Add(layout);
            var add=ActionButton("添加 VPN",true,async()=>await EditProfile(null)); ((SoftButton)add).Glyph="plus"; add.Width=118;
            var scan=ActionButton("扫描文件夹",false,ScanFolder); ((SoftButton)scan).Glyph="folder"; scan.Width=130;
            header.Controls.Add(add); header.Controls.Add(scan); var toolbar=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
            layout.Controls.Add(toolbar,0,0);
            toolbar.Controls.Add(header);
            var labels=VpnProfile.QualityOptions;
            qualityHeader.ColumnCount=labels.Length;
            qualityHeader.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            foreach(var label in labels)
            {
                var tab=new QualityTab {Text=label,AccessibleName=label,Checked=qualityTabs.Count==0};
                tab.CheckedChanged+=(s,e)=>
                {
                    if(!tab.Checked) return;
                    selectedQuality=tab.Text;
                    FilterCards();
                };
                int textWidth=TextRenderer.MeasureText(label,tab.Font,Size.Empty,TextFormatFlags.NoPadding).Width;
                qualityHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,textWidth+tab.Font.Height));
                qualityHeader.Controls.Add(tab,qualityTabs.Count,0);
                qualityTabs.Add(tab);
            }
            toolbar.Controls.Add(qualityHeader);
            cards.Dock=DockStyle.Fill; cards.Margin=Padding.Empty; cards.BackColor=Color.White;
            cards.SizeChanged+=(s,e)=>SizeCards(); layout.Controls.Add(cards,0,1);
            empty=Ui.Label("还没有添加 VPN\n点击右上角「添加 VPN」，选择软件的启动程序。",10F,Ui.Muted,false); empty.AutoSize=false; empty.Size=new Size(500,130); empty.TextAlign=ContentAlignment.MiddleCenter; empty.Margin=Padding.Empty;
        }

        private void BuildExit()
        {
            exitPage=Page();
            var box=new RoundedPanel {Dock=DockStyle.Top,Height=224};
            var title=Ui.Label("检测 IP 出口",12F,Ui.Ink,true);
            title.SetBounds(20,14,250,32);
            var hint=Ui.Label("通过 IPQuery 查询当前请求的出口。分流规则可能让检测流量直连。",9F,Ui.Muted,false);
            hint.SetBounds(20,48,580,28);
            exitStatus.SetBounds(20,82,570,64);
            exitStatus.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
            exitStatus.UseMnemonic=false;
            exitStatus.AutoEllipsis=true;
            checkButton=ActionButton("立即检测",true,()=>CheckExit(false));
            checkButton.SetBounds(20,162,120,36);
            autoCheck.Anchor=AnchorStyles.Top|AnchorStyles.Left;
            autoCheck.Location=new Point(164,170);
            autoCheck.Checked=settings.AutoCheckIp;
            autoCheck.CheckedChanged+=(s,e)=>
            {
                if(preview || autoCheck.Checked==settings.AutoCheckIp) return;
                settings.AutoCheckIp=autoCheck.Checked;
                try { store.Save(settings); }
                catch(Exception ex) { settings.AutoCheckIp=!autoCheck.Checked; autoCheck.Checked=settings.AutoCheckIp; MessageBox.Show(this,ex.Message,"保存失败"); }
            };
            actions.Add(autoCheck);
            exitPage.Controls.Add(box);
            box.Controls.AddRange(new Control[]{title,hint,exitStatus,autoCheck,checkButton});
            box.SizeChanged+=(s,e)=>exitStatus.Width=Math.Max(100,box.Width-40);
            exitStatus.Width=box.Width-40;
        }
        private void BuildSettings()
        {
            settingsPage=Page(); var flow=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true}; settingsPage.Controls.Add(flow);
            var guardBox=new RoundedPanel {Size=new Size(620,116),Padding=new Padding(18),Margin=new Padding(0,8,0,16)};
            var guardTitle=Ui.Label("后台互斥保护",10F,Ui.Ink,true); guardTitle.SetBounds(18,12,300,28);
            guardian.Text="启用守护"; guardian.AutoSize=true; guardian.SetBounds(470,18,130,30); guardian.AccessibleName="后台互斥保护";
            var description=Ui.Label("每 60 秒检查一次。点击「启用」会立即执行互斥切换。\n关闭窗口后继续在托盘守护；退出管理器后停止守护。",8.5F,Ui.Muted,false); description.SetBounds(18,47,580,52);
            guardBox.Controls.AddRange(new Control[]{guardTitle,guardian,description}); flow.Controls.Add(guardBox); actions.Add(guardian);
            if(!IsAdmin()) { var elevate=ActionButton("以管理员身份重启",true,async()=> { await Elevate(); }); elevate.Width=190; flow.Controls.Add(elevate); }
            var report=new RoundedPanel {Width=620,Height=240,Margin=new Padding(0,16,0,0),Padding=new Padding(18,54,18,14)};
            var heading=Ui.Label("网络与后台检测记录",10F,Ui.Ink,true);
            heading.SetBounds(18,12,400,30);
            report.Controls.Add(heading);
            diagnostics.Dock=DockStyle.Fill;
            report.Controls.Add(diagnostics);
            flow.Controls.Add(report);
            flow.SizeChanged+=(s,e)=>report.Width=Math.Max(350,flow.ClientSize.Width-8);
            flow.SizeChanged+=(s,e)=> { int width=Math.Max(350,flow.ClientSize.Width-8); guardBox.Width=width; description.Width=width-36; guardian.Left=width-130; };
        }

        private Button ActionButton(string label,bool primary,Func<Task> action)
        {
            var button=Ui.Button(label,primary); button.Click+=async(s,e)=> { if(!preview&&!busy) await action(); }; actions.Add(button); return button;
        }
        private void ShowPage(int page)
        {
            qualityMode=page==1;
            listPage.Visible=page<2; exitPage.Visible=page==2; settingsPage.Visible=page==3;

            qualityHeader.Visible=qualityMode;
            header.Visible=!qualityMode;
            FilterCards();
            for(int i=0;i<nav.Count;i++) { nav[i].Selected=i==page; nav[i].Invalidate(); }
        }
        private void SizeCards()
        {
            cards.LayoutItems();
        }
        private void FilterCards()
        {
            int matches=0;
            foreach(var card in cardViews.Values)
            {
                card.SetQualityMode(qualityMode);
                bool match=!qualityMode || card.QualityLabel==selectedQuality;
                card.Visible=match;
                if(match) matches++;
            }
            empty.Text=qualityMode
                ? (states.Count==0 ? "请先在「VPN 软件」中添加 VPN。" : "没有匹配的 VPN\n请在「VPN 软件」中编辑 VPN，设置 IP 质量。")
                : "还没有添加 VPN\n点击右上角「添加 VPN」，选择软件的启动程序。";
            empty.Visible=matches==0;
            SizeCards();
        }
        private VpnProfile Selected() { return settings.Profiles.FirstOrDefault(p=>p.Id==selectedId); }
        private void ApplyStates()
        {
            foreach(var state in states)
            {
                string previous;
                if(state.Error!=null && (!lastStateErrors.TryGetValue(state.Profile.Id,out previous)||previous!=state.Error)) AppendLog(state.Profile.Name+"："+state.Error);
                if(state.Error==null) lastStateErrors.Remove(state.Profile.Id); else lastStateErrors[state.Profile.Id]=state.Error;
            }
            rows=ExpandRows().ToList();
            bool rebuild=cardViews.Count!=rows.Count || rows.Any(x=>!cardViews.ContainsKey(x.Key) ||
                !Object.ReferenceEquals(cardViews[x.Key].Profile,x.Profile) || cardViews[x.Key].Title!=x.Title);
            if(rebuild)
            {
                cards.SuspendLayout();
                cards.Items.Remove(empty);
                foreach(var old in cardViews.Values) { cards.Items.Remove(old); old.Dispose(); }
                cardViews.Clear();
                foreach(var row in rows)
                {
                    var card=new VpnCard(row.Profile,row.Title,row.Subscription);
                    card.StartRequested+=async p=> { selectedId=p.Id; if(!busy&&!preview) await RunCommand(row.Subscription==null?"switch:"+p.Id:"subscription:"+p.Id+":"+row.Subscription); };
                    card.StopRequested+=async p=> { selectedId=p.Id; if(!busy&&!preview) await RunCommand("stop:"+p.Id); };
                    card.EditRequested+=async p=> { selectedId=p.Id; if(!busy&&!preview) await EditProfile(p,row.Subscription,row.Title); };
                    card.MoreRequested+=p=>ShowMore(p,card);
                    cardViews.Add(row.Key,card);
                    cards.Items.Add(card);
                }
                cards.Items.Add(empty);
                cards.ResumeLayout();
            }
            UpdateCards();
            FilterCards();
        }
        private IEnumerable<VpnState> ExpandRows()
        {
            foreach(var state in states)
            {
                var profile=state.Profile;
                if(!ClashSubscriptions.Supports(profile)) { yield return state; continue; }
                ClashSubscriptions data=null;
                if(preview)
                {
                    data=new ClashSubscriptions {Current="first"};
                    data.Names.Add("first","八戒");
                    data.Names.Add("second","维维云");
                }
                else
                {
                    try { data=ClashSubscriptions.Read(profile); }
                    catch(Exception) { /* Keep the app accessible if its index is unavailable. */ }
                }
                if(data==null || data.Names.Count==0 || (state.Running && !data.Names.ContainsKey(data.Current)))
                    yield return state;
                if(data==null) continue;
                foreach(var entry in data.Names)
                    yield return new VpnState {Profile=profile,Subscription=entry.Key,SubscriptionName=entry.Value,
                        Running=state.Running && data.Current==entry.Key,Error=state.Error};
            }
        }
        private int probeVersion;
        private string requestedRow;
        private readonly Dictionary<string,string> phases=new Dictionary<string,string>();
        private void OnTransition(string id,string phase)
        {
            if(IsDisposed || !IsHandleCreated) return;
            if(InvokeRequired) { BeginInvoke(new Action<string,string>(OnTransition),id,phase); return; }
            foreach(var row in rows.Where(r=>r.Profile.Id==id))
            {
                if(phase=="正在退出" && row.Running || phase=="启动中" && row.Key==requestedRow)
                    phases[row.Key]=phase;
            }
            UpdateCards();
        }

        private async void MonitorNetwork()
        {
            if(preview || IsDisposed || busy) return;
            int version=++probeVersion;
            var active=rows.Where(r=>r.Running && r.Error==null).ToList();
            foreach(var key in phases.Keys.ToList())
                if(!active.Any(r=>r.Key==key)) phases.Remove(key);
            foreach(var row in active)
                if(!phases.ContainsKey(row.Key)) phases[row.Key]="启动中";
            UpdateCards();
            try
            {
                for(int n=0;n<11 && active.Count>0;n++)
                {
                    if(n>0) await Task.Delay(2000);
                    if(IsDisposed || version!=probeVersion || busy) return;
                    foreach(var row in active.ToList())
                    {
                        var result=await Task.Run(()=>manager.Readiness(row.Profile));
                        if(IsDisposed || version!=probeVersion || busy) return;
                        if(result=="网络已就绪" || n==10)
                        {
                            phases[row.Key]=result??"待确认";
                            active.Remove(row);
                            if(result!="网络已就绪") ShowDiagnostics(row.Title+"  "+phases[row.Key]+"。请检查客户端连接、系统代理和隧道路由。");
                        }
                    }
                    UpdateCards();
                }
            }
            catch(Exception ex) { if(!IsDisposed) AppendLog("网络状态检测失败："+ex.Message); }
        }

        private void UpdateCards()
        {
            bool conflict=states.Count(x=>x.Running)>1;
            foreach(var row in rows)
            {
                if(!row.Running && !busy) phases.Remove(row.Key);
                string phase;
                row.Phase=preview && row.Running?"网络已就绪":phases.TryGetValue(row.Key,out phase)?phase:null;
                cardViews[row.Key].Update(row,!busy,conflict);
            }
        }
        // Closed fires before WinForms finishes dispatching the menu click.
        // Keep the menu alive through the click, including nested modal dialogs.
        private ContextMenuStrip NewCardMenu()
        {
            if(cardMenu!=null) cardMenu.Dispose();
            cardMenu=new ContextMenuStrip();
            return cardMenu;
        }
        private void ShowMore(VpnProfile profile,Control owner)
        {
            if(preview||busy) return; selectedId=profile.Id; var menu=NewCardMenu();
            menu.Items.Add("打开软件目录",null,(s,e)=> { try { Process.Start(new ProcessStartInfo(profile.Root){UseShellExecute=true}); } catch(Exception ex) { MessageBox.Show(this,ex.Message,"无法打开目录"); } });
            menu.Items.Add("收纳便携版副本",null,async(s,e)=>await Import()); menu.Items.Add(new ToolStripSeparator()); menu.Items.Add(ClashSubscriptions.Supports(profile)?"移除整个 Clash 客户端":"从列表移除",null,async(s,e)=>await Remove());
            menu.Show(owner,new Point(Math.Max(0,owner.Width-140),owner.Height-10));
        }
        private void SetBusy(bool value)
        {
            if(busy==value) return;
            busy=value;
            if(value) ++probeVersion;
            else phases.Clear();
            foreach(var control in actions) control.Enabled=!value;
            UpdateCards();
        }
        private async Task CheckExit(bool automatic)
        {
            int version=++checkVersion;
            checkButton.Enabled=false;
            exitStatus.Text=automatic?"等待客户端启动…":"正在查询 IPQuery…";
            string result;
            try
            {
                if(automatic) await Task.Delay(5000);
                if(IsDisposed || version!=checkVersion) return;
                if(automatic && !settings.AutoCheckIp) { exitStatus.Text="已取消自动检测"; checkButton.Enabled=!busy; return; }
                result=await Task.Run(()=>ExitCheck.Query());
            }
            catch(Exception) { result="检测失败，请检查网络或稍后重试"; }
            if(IsDisposed || version!=checkVersion) return;
            exitStatus.Text=DateTime.Now.ToString("HH:mm:ss")+"  "+result;
            checkButton.Enabled=!busy;
        }
        private async Task RunCommand(string command)
        {
            if(command=="stop-all") { await Execute(()=>manager.StopAll(settings.Profiles.ToList()),command); return; }
            var pieces=command.Split(':');
            bool subscription=pieces.Length==3 && pieces[0]=="subscription" && System.Text.RegularExpressions.Regex.IsMatch(pieces[2],@"\A[A-Za-z0-9_-]{1,128}\z");
            if(!subscription && (pieces.Length!=2 || (pieces[0]!="switch"&&pieces[0]!="stop"))) throw new InvalidOperationException("不支持的操作。");
            var profile=settings.Profiles.FirstOrDefault(p=>p.Id==pieces[1]);
            if(profile==null) { AppendLog("找不到待操作的 VPN，已取消续接操作。"); return; }
            requestedRow=profile.Id+":"+(subscription?pieces[2]:"");
            if(subscription||pieces[0]=="switch") await Execute(()=>manager.SwitchTo(profile,settings.Profiles.ToList(),subscription?pieces[2]:null),command);
            else await Execute(()=>manager.StopOne(profile),command);
        }
        private async Task Execute(Action action,string resume=null)
        {
            if(busy) return;
            if(resume!=null&&!IsAdmin()&&settings.Profiles.Any(p=>p.Services.Count>0))
            {
                if(MessageBox.Show(this,"此操作需要管理 VPN 的后台服务。是否授权重启管理器，并继续刚才的操作？","需要管理员授权",MessageBoxButtons.YesNo,MessageBoxIcon.Information)==DialogResult.Yes) await Elevate(resume);
                return;
            }
            ++checkVersion;
            exitStatus.Text="尚未检测";
            SetBusy(true); await actionGate.WaitAsync();
            bool success=false;
            try { await Task.Run(action); success=true; }
            catch(Exception ex)
            {
                var detail=WindowsPlatform.ErrorDetails(ex); AppendLog("操作停止："+detail);
                MessageBox.Show(this,detail+(IsAdmin()?"\n\n当前已是管理员权限；若仍拒绝访问，请查看上述错误码及原软件的退出/保护设置。":"\n\n请在「设置」中授权管理员权限。"),"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            try { states=await Task.Run(()=>manager.Inspect(settings.Profiles.ToList())); ApplyStates(); }
            finally { actionGate.Release(); SetBusy(false); MonitorNetwork(); }
            if(success && settings.AutoCheckIp && resume!=null && (resume.StartsWith("switch:") || resume.StartsWith("subscription:")))
                await CheckExit(true);
        }
        private async Task RefreshState(bool guard)
        {
            if(busy||refreshing||preview) return;
            if(!await actionGate.WaitAsync(0)) return;
            refreshing=true;
            try
            {
                var snapshot=settings.Profiles.ToList();
                if(guard&&settings.Guardian)
                {
                    try { await Task.Run(()=>manager.Guard(snapshot)); lastGuardError=null; }
                    catch(Exception ex) { if(lastGuardError!=ex.Message) AppendLog("守护提示："+ex.Message); lastGuardError=ex.Message; }
                }
                states=await Task.Run(()=>manager.Inspect(snapshot)); ApplyStates(); MonitorNetwork();
            }
            catch(Exception ex) { AppendLog("状态检查失败："+ex.Message); }
            finally { refreshing=false; actionGate.Release(); }
        }
        private async Task EditProfile(VpnProfile profile,string uid=null,string title=null)
        {
            if(profile!=null&&!await CanChange(profile)) return; timer.Stop();
            try
            {
                using(var editor=new ProfileEditor(profile,uid,title))
                {
                    if(editor.ShowDialog(this)!=DialogResult.OK) return;
                    var profiles=settings.Profiles.ToList(); int index=profiles.FindIndex(x=>x.Id==editor.Result.Id);
                    if(index<0) profiles.Add(editor.Result); else profiles[index]=editor.Result;
                    SaveProfiles(profiles); selectedId=editor.Result.Id;
                }
            }
            catch(Exception ex) { MessageBox.Show(this,ex.Message,"保存失败",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
            finally { timer.Start(); }
            await RefreshState(true);
        }
        private async Task<bool> CanChange(VpnProfile profile)
        {
            var result=await Task.Run(()=>manager.Inspect(new[]{profile}));
            if(result[0].Running||result[0].Error!=null) { MessageBox.Show(this,"请先停止这款 VPN，再编辑、移除或收纳。\n"+result[0].Error,"软件仍在运行或状态不明"); return false; } return true;
        }
        private void SaveProfiles(List<VpnProfile> profiles) { var next=new Settings {AutoCheckIp=settings.AutoCheckIp,Guardian=settings.Guardian,Profiles=profiles}; store.Save(next); settings=next; }
        private async Task Remove()
        {
            var p=Selected(); if(p==null||!await CanChange(p)) return;
            if(MessageBox.Show(this,"从管理列表移除「"+p.Name+"」？软件文件会保留。","移除入口",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes) return;
            await Execute(()=>SaveProfiles(settings.Profiles.Where(x=>x.Id!=p.Id).ToList()));
        }
        private async Task Import()
        {
            var p=Selected(); if(p==null||!await CanChange(p)) return;
            if(MessageBox.Show(this,"仅适用于便携版。复制整个软件目录到 apps，成功后更新入口，原目录保留。\n注册了系统服务的软件需要使用原安装器迁移。是否继续？","收纳副本",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes) return;
            await Execute(()=> { var imported=PortableImport.Copy(p,Path.Combine(root,"apps"),new WindowsPlatform()); SaveProfiles(settings.Profiles.Select(x=>x.Id==p.Id?imported:x).ToList()); AppendLog("已收纳副本并更新入口，原目录已保留。"); });
        }
        private void ChangeGuardian()
        {
            if(changingGuardian||preview) return;
            try { var next=new Settings {AutoCheckIp=settings.AutoCheckIp,Profiles=settings.Profiles,Guardian=guardian.Checked}; store.Save(next); settings=next; AppendLog(guardian.Checked?"后台互斥保护已开启。":"后台互斥保护已关闭。"); }
            catch(Exception ex) { changingGuardian=true; guardian.Checked=settings.Guardian; changingGuardian=false; MessageBox.Show(this,ex.Message,"保存失败"); }
        }
        private async Task Elevate(string resume=null)
        {
            if(preview||busy||IsAdmin()) return;
            try
            {
                string exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
                using(var process=Process.Start(new ProcessStartInfo(exe,"--wait-for-exit "+Process.GetCurrentProcess().Id+(resume==null?"":" --resume "+resume)) {UseShellExecute=true,Verb="runas",WorkingDirectory=root})) { }
                allowExit=true; Close();
            }
            catch(System.ComponentModel.Win32Exception ex) { if(ex.NativeErrorCode!=1223) MessageBox.Show(this,ex.Message,"无法提升权限"); }
            await Task.FromResult(0);
        }
        private void AppendLog(string text)
        {
            if(IsDisposed) return; if(InvokeRequired) { if(IsHandleCreated) BeginInvoke(new Action<string>(AppendLog),text); return; }
            try { if(!preview) { Directory.CreateDirectory(Path.Combine(root,"data","logs")); File.AppendAllText(Path.Combine(root,"data","logs","activity-"+DateTime.Now.ToString("yyyy-MM-dd")+".log"),DateTime.Now.ToString("O")+" "+text+Environment.NewLine); } }
            catch(IOException) { } catch(UnauthorizedAccessException) { }
        }
        private void BuildTray()
        {
            var menu=new ContextMenuStrip(); menu.Items.Add("打开 VPN Desk",null,(s,e)=>Restore());
            menu.Items.Add(new ToolStripSeparator()); menu.Items.Add("退出管理器（保留 VPN）",null,(s,e)=> { if(busy) { Restore(); return; } allowExit=true; Close(); });
            tray=new NotifyIcon {Icon=Icon,Text="VPN Desk · VPN 互斥管理",Visible=true,ContextMenuStrip=menu}; tray.DoubleClick+=(s,e)=>Restore();
        }
        private void Restore() { Show(); WindowState=FormWindowState.Normal; Activate(); }
        private void OnClosing(object sender,FormClosingEventArgs e)
        {
            if(!preview&&!allowExit&&e.CloseReason==CloseReason.UserClosing) { e.Cancel=true; Hide(); tray.ShowBalloonTip(2000,"VPN Desk","已收起到系统托盘，双击 EXE 可重新打开窗口。",ToolTipIcon.Info); return; }
            timer.Stop(); if(tray!=null) { tray.Visible=false; tray.Dispose(); } ++probeVersion; manager.Transition-=OnTransition; manager.Notice-=ShowDiagnostics; manager.Message-=AppendLog;
        }
        private static bool IsAdmin() { using(var identity=WindowsIdentity.GetCurrent()) return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator); }
        private void ShowHelp()
        {
            MessageBox.Show(this,"双击 VPN Desk.exe 即可打开管理器。\n\n点击「添加 VPN」选择主程序。每张卡片右侧可直接启用、停止或编辑软件。\n在「编辑」中设置 IP 质量，再到「IP 质量」按类型筛选并连接。\n点击「启用」或「连接」会先停止其他已登记的软件。\n含系统服务的软件，请先到「设置」授予管理员权限。\n\n关闭窗口后在托盘继续守护；再次双击 EXE 会打开原窗口。\n只管理已登记的进程和服务，网络连接状态以 VPN 本身为准。","VPN Desk 使用说明");
        }
        internal void ShowPreviewPage(int page) { if(!preview) throw new InvalidOperationException(); ShowPage(page); }
        private async Task ScanFolder()
        {
            timer.Stop();
            try
            {
                using(var picker=new FolderBrowserDialog {Description="选择存放 VPN 软件的目录，将自动识别并保存入口",SelectedPath=Directory.Exists(Path.Combine(root,"apps"))?Path.Combine(root,"apps"):root})
                {
                    if(picker.ShowDialog(this)!=DialogResult.OK) return;
                    ScanRequests.Enqueue(root,picker.SelectedPath);
                }
            }
            finally { timer.Start(); }
            await ProcessScanRequests();
        }
        private async Task ProcessScanRequests()
        {
            if(preview||busy||refreshing) return;
            foreach(var request in ScanRequests.Pending(root).Take(10))
            {
                SetBusy(true); await actionGate.WaitAsync();
                try
                {
                    if(new FileInfo(request).Length>32768) throw new InvalidDataException("扫描请求过大。");
                    string folder=File.ReadAllText(request,System.Text.Encoding.UTF8).Trim();
                    var next=new Settings {AutoCheckIp=settings.AutoCheckIp,Guardian=settings.Guardian,Profiles=settings.Profiles.ToList()};
                    var report=await Task.Run(()=>FolderScanner.Scan(folder));
                    int added=FolderScanner.Merge(next,report);
                    if(added>0) { store.Save(next); settings=next; }
                    AppendLog("扫描完成：新增 "+added+" 款软件；发现 "+report.Profiles.Count+" 个入口。目录："+folder);
                    foreach(var note in report.Notes.Take(20)) AppendLog(note);
                    states=await Task.Run(()=>manager.Inspect(settings.Profiles.ToList())); ApplyStates(); ShowPage(0);
                }
                catch(Exception ex) { AppendLog("扫描未完成："+WindowsPlatform.ErrorDetails(ex)); MessageBox.Show(this,ex.Message,"扫描未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
                finally { try { File.Delete(request); } catch(IOException) { } actionGate.Release(); SetBusy(false); MonitorNetwork(); }
            }
        }
        internal void CheckPreviewLayout()
        {
            if(!preview) throw new InvalidOperationException();
            for(int n=0;n<3;n++)
            {
                var popup=NewCardMenu();
                bool clicked=false;
                var entry=popup.Items.Add("Test",null,(sender,args)=>clicked=true);
                popup.Show(this,new Point(30,30));
                popup.Close();
                entry.PerformClick();
                if(!clicked || popup.IsDisposed) throw new InvalidOperationException("Menu lifetime failed");
            }
            if(cardViews.Count!=rows.Count || rows.Count(x=>x.Subscription!=null)!=2 || rows.Count(x=>x.Subscription!=null&&x.Running)!=1) throw new InvalidOperationException("VPN card count mismatch.");
            var renders=cardViews.ToDictionary(x=>x.Key,x=>x.Value.RenderRevision);
            ApplyStates();
            if(cardViews.Any(x=>renders[x.Key]!=x.Value.RenderRevision)) throw new InvalidOperationException("Unchanged status caused a card redraw.");
            if(cardViews.Values.Any(c=>c.Width>cards.ClientSize.Width || c.Height<65)) throw new InvalidOperationException("VPN cards exceed the viewport.");
            if(cards.HorizontalScroll.Visible) throw new InvalidOperationException("Unexpected horizontal scrollbar in the VPN list.");
            foreach(var card in cardViews.Values)
                foreach(Control control in card.Controls)
                    if(control.Visible && (control.Right>card.Width || control.Bottom>card.Height)) throw new InvalidOperationException("A VPN card control was clipped.");
            if(cardViews.Values.Any(c=>!c.Visible)) throw new InvalidOperationException("All VPN cards must remain visible.");
            ShowPage(1);
            if(!qualityTabs[0].Visible || header.Visible) throw new InvalidOperationException("IP quality toolbar failed.");
            foreach(var option in VpnProfile.QualityOptions)
            {
                qualityTabs.Single(t=>t.Text==option).Checked=true;
                ApplyStates();
                if(cardViews.Values.Any(c=>c.Visible!=(c.QualityLabel==option)) || empty.Visible==cardViews.Values.Any(c=>c.Visible))
                    throw new InvalidOperationException("IP quality filter failed.");
            }
            ShowPage(0);
            if(!header.Visible || cardViews.Values.Any(c=>!c.Visible)) throw new InvalidOperationException("VPN list failed to reset.");
            ShowPage(1);
            qualityTabs[0].Checked=true;
            if(qualityTabs.Any(t=>t.Text=="全部") || cardViews.Values.Any(c=>c.Visible!=(c.QualityLabel==VpnProfile.QualityOptions[0])))
                throw new InvalidOperationException("Unclassified VPN filter failed.");
            ShowPage(0);
            ShowPage(2); if(!exitPage.Visible || !checkButton.Visible) throw new InvalidOperationException("Exit page failed.");
            ShowPage(3); if(!settingsPage.Visible||listPage.Visible) throw new InvalidOperationException("Settings navigation failed.");
            ShowPage(0);
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ChangeWindowMessageFilterEx(Handle,(uint)ActivateMessage,1,IntPtr.Zero);
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==ActivateMessage)
            {
                Restore();
                // Explicit scan requests must run immediately rather than waiting for the guardian timer.
                if(!preview) BeginInvoke(new Action(async()=>await ProcessScanRequests()));
                return;
            }
            if(m.Msg==0x84 && WindowState==FormWindowState.Normal)
            {
                base.WndProc(ref m);
                if(m.Result==new IntPtr(1))
                {
                    var point=PointToClient(new Point(unchecked((short)((long)m.LParam&0xffff)),unchecked((short)(((long)m.LParam>>16)&0xffff))));
                    int grip=7; bool l=point.X<grip,r=point.X>=ClientSize.Width-grip,t=point.Y<grip,b=point.Y>=ClientSize.Height-grip;
                    if(l||r||t||b) m.Result=new IntPtr(t?(l?13:r?14:12):b?(l?16:r?17:15):l?10:11);
                }
                return;
            }
            base.WndProc(ref m);
        }
    }
}
