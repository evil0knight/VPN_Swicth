using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace VpnDesk
{
    internal sealed class ProfileEditor : Form
    {
        private readonly VpnProfile original;
        private readonly TextBox name = new TextBox();
        private readonly TextBox exe = new TextBox();
        private readonly TextBox arguments = new TextBox();
        private readonly TextBox extras = new TextBox();
        private readonly TextBox services = new TextBox();
        private readonly TextBox ports = new TextBox();
        private readonly TextBox website = new TextBox { AccessibleName="官网地址" };
        private readonly ComboBox quality = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 10, AccessibleName = "IP 质量" };
        private readonly CheckBox admin = new CheckBox();
        public VpnProfile Result { get; private set; }

        private readonly string subscription;
        public ProfileEditor(VpnProfile profile,string uid=null,string title=null)
        {
            SuspendLayout();
            original = profile; subscription=uid;
            Text = profile == null ? "添加 VPN" : uid==null?"编辑 VPN":"编辑 "+title+"（官网和 IP 质量独立，其他设置由所有订阅共用）";
            Font = new Font("Microsoft YaHei UI", 9F);
            ClientSize = new Size(680, 650);
            MinimumSize = new Size(660, 650);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Color.White;
            ForeColor = Ui.Ink;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 3, RowCount = 11 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            Controls.Add(layout);
            AddRow(layout, 0, "显示名称", name, 42);
            AddRow(layout, 1, "启动程序", exe, 42);
            var browse = Ui.Button("选择 .exe", false);
            browse.Click += (s, e) => Browse();
            layout.Controls.Add(browse, 2, 1);
            AddRow(layout, 2, "启动参数", arguments, 42);
            AddRow(layout, 3, "后台程序", extras, 86);
            extras.Multiline = true; extras.ScrollBars = ScrollBars.Vertical;
            var extraBrowse = Ui.Button("添加后台", false);
            extraBrowse.Click += (s, e) => BrowseExtras();
            layout.Controls.Add(extraBrowse, 2, 3);
            AddRow(layout, 4, "系统服务", services, 72);
            services.Multiline = true; services.ScrollBars = ScrollBars.Vertical;
            var discover = Ui.Button("识别服务", false);
            discover.Click += (s, e) => Discover();
            layout.Controls.Add(discover, 2, 4);
            AddRow(layout, 5, "本地代理端口", ports, 42);
            quality.Items.AddRange(VpnProfile.QualityOptions);
            quality.SelectedItem = profile == null ? VpnProfile.QualityOptions[0] : profile.QualityFor(uid);
            AddRow(layout, 6, "IP 质量", quality, 42);
            website.Text=profile==null?"":profile.WebsiteFor(uid)??"";
            AddRow(layout, 7, "官网地址", website, 42);
            layout.SetColumnSpan(website, 2);
            admin.Text = "启动此 VPN 时请求管理员权限"; admin.AutoSize = true;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            layout.Controls.Add(admin, 1, 8); layout.SetColumnSpan(admin, 2);
            var help = new Label { Text = "后台程序：软件目录内的相对路径，每行一个。\n服务：填写实际服务名称，可用「识别服务」查找。\n端口：选填，例如 7890, 7891。仅用于检查释放和清理匹配的本地手动代理。\n切换会先正常退出；仍未退出的已登记进程会被结束。", Dock = DockStyle.Fill, ForeColor = Ui.Muted, AutoSize = false };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(help, 0, 9); layout.SetColumnSpan(help, 3);
            var actions = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
            var save = Ui.Button("保存", true); save.Click += (s, e) => SaveProfile();
            var cancel = Ui.Button("取消", false); cancel.DialogResult = DialogResult.Cancel;
            actions.Controls.Add(save); actions.Controls.Add(cancel);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            layout.Controls.Add(actions, 0, 10); layout.SetColumnSpan(actions, 3);
            AcceptButton = save; CancelButton = cancel;
            if (profile != null)
            {
                name.Text = profile.Name; exe.Text = profile.Executable; arguments.Text = profile.Arguments;
                extras.Text = String.Join(Environment.NewLine, profile.ExtraExecutables);
                services.Text = String.Join(Environment.NewLine, profile.Services);
                ports.Text = String.Join(", ", profile.ProxyPorts); admin.Checked = profile.RunAsAdmin;
            }
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(true);
        }

        private static void AddRow(TableLayoutPanel panel, int row, string title, Control field, int height)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            panel.Controls.Add(new Label { Text = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopLeft, Padding = new Padding(0, 6, 0, 0) }, 0, row);
            field.Dock = DockStyle.Fill; field.Margin = new Padding(0, 2, 8, 10);
            panel.Controls.Add(field, 1, row);
        }

        private void Browse()
        {
            using (var dialog = new OpenFileDialog { Filter = "Windows 程序 (*.exe)|*.exe", Title = "选择 VPN 的主程序" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                exe.Text = dialog.FileName;
                if (String.IsNullOrWhiteSpace(name.Text)) name.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
                if (original == null && String.IsNullOrWhiteSpace(extras.Text))
                {
                    var root = Path.GetDirectoryName(dialog.FileName);
                    var main = Path.GetFileName(dialog.FileName).ToLowerInvariant();
                    var candidates = main == "clash-verge.exe" ? new[] { "verge-mihomo.exe", "verge-mihomo-alpha.exe" } :
                        main == "ziyoumao.exe" ? new[] { "ziyoumaoCore.exe" } : new string[0];
                    extras.Text = String.Join(Environment.NewLine, candidates.Where(x => File.Exists(Path.Combine(root, x))));
                }
            }
        }

        private void BrowseExtras()
        {
            try
            {
                var root = Path.GetDirectoryName(Path.GetFullPath(exe.Text));
                using (var dialog = new OpenFileDialog { Filter = "后台程序 (*.exe)|*.exe", Multiselect = true, InitialDirectory = root })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    var paths = Split(extras.Text);
                    foreach (var file in dialog.FileNames)
                    {
                        if (!Paths.IsInside(file, root)) throw new InvalidDataException("后台程序必须位于主程序所在目录内。");
                        paths.Add(file.Substring(root.TrimEnd('\\').Length + 1));
                    }
                    extras.Text = String.Join(Environment.NewLine, paths.Distinct(StringComparer.OrdinalIgnoreCase));
                }
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法添加", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void Discover()
        {
            try
            {
                if (!File.Exists(exe.Text)) throw new InvalidDataException("请先选择启动程序。");
                var found = WindowsPlatform.DiscoverServices(Path.GetDirectoryName(exe.Text), exe.Text);
                services.Text = String.Join(Environment.NewLine, found);
                if (found.Count == 0) MessageBox.Show(this, "该目录下没有找到已注册的 Windows 服务。", "服务识别");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "识别失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private static List<string> Split(string text)
        {
            return text.Split(new[] { '\r', '\n', ',', '，', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void SaveProfile()
        {
            try
            {
                var result = new VpnProfile { Id = original == null ? Guid.NewGuid().ToString("N") : original.Id,
                    IpQuality = quality.SelectedIndex > 0 ? (string)quality.SelectedItem : null,
                    Name = name.Text.Trim(), Executable = exe.Text.Trim().Trim('"'), Arguments = arguments.Text,
                    ExtraExecutables = Split(extras.Text), Services = Split(services.Text), RunAsAdmin = admin.Checked };
                var url=VpnProfile.ValidWebsite(website.Text.Trim());
                if(website.Text.Trim().Length>0 && url==null)
                    throw new InvalidDataException("官网地址请填写完整的 https:// 或 http:// 网页地址，不能包含登录信息。");
                if(original!=null) result.SubscriptionWebsites=original.SubscriptionWebsites;
                if(subscription==null)
                    result.Website=url??(original==null?null:"");
                else
                {
                    result.Website=original.Website;
                    result.SubscriptionWebsites=new Dictionary<string,string>(original.SubscriptionWebsites??new Dictionary<string,string>());
                    if(url==null) result.SubscriptionWebsites.Remove(subscription);
                    else result.SubscriptionWebsites[subscription]=url;
                }
                if(original!=null) result.SubscriptionQualities=original.SubscriptionQualities;
                if(subscription!=null)
                {
                    result.IpQuality=original.IpQuality;
                    result.SubscriptionQualities=new Dictionary<string,string>(original.SubscriptionQualities??new Dictionary<string,string>());
                    result.SubscriptionQualities[subscription]=(string)quality.SelectedItem;
                }
                foreach (var value in Split(ports.Text))
                {
                    int port;
                    if (!Int32.TryParse(value, out port)) throw new InvalidDataException("端口必须为数字。");
                    result.ProxyPorts.Add(port);
                }
                result.Validate();
                if (!File.Exists(result.Executable)) throw new FileNotFoundException("启动程序不存在。");
                foreach (var path in result.ProcessPaths) Paths.RejectLinks(path);
                Result = result; DialogResult = DialogResult.OK; Close();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "请检查配置", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
