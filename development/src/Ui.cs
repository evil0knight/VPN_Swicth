using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VpnDesk
{
    internal static class Ui
    {
        public static readonly Color Ink = Color.FromArgb(24, 24, 27);
        public static readonly Color Muted = Color.FromArgb(113, 113, 122);
        public static readonly Color Border = Color.FromArgb(229, 229, 235);
        public static readonly Color Sidebar = Color.FromArgb(246, 246, 248);
        public static readonly Color Blue = Color.FromArgb(249, 115, 22);
        public static readonly Color Active = Color.FromArgb(10, 132, 255);
        public static readonly Color Success = Color.FromArgb(22, 139, 84);

        public static GraphicsPath Round(RectangleF rect, float radius)
        {
            var path = new GraphicsPath(); float d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
            if (d <= 0) { path.AddRectangle(rect); return path; }
            path.AddArc(rect.X, rect.Y, d, d, 180, 90); path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90); path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90); path.CloseFigure(); return path;
        }

        public static Button Button(string text, bool primary)
        {
            return new SoftButton { Text = text, Primary = primary, Size = new Size(108, 34), Margin = new Padding(0, 0, 8, 0), Cursor = Cursors.Hand };
        }

        public static Label Label(string text, float size, Color color, bool bold)
        {
            return new Label { Text = text, ForeColor = color, BackColor = Color.Transparent,
                Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular), AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        }

        public static void LineIcon(Graphics g, string kind, Rectangle r, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = r.X, y = r.Y, w = r.Width, h = r.Height;
            using (var p = new Pen(color, Math.Max(1.3F, w / 13F)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (kind == "close") { g.DrawLine(p, x + w*.28F, y+h*.28F, x+w*.72F, y+h*.72F); g.DrawLine(p, x+w*.72F, y+h*.28F, x+w*.28F, y+h*.72F); }
                else if (kind == "min") g.DrawLine(p, x+w*.25F,y+h*.55F,x+w*.75F,y+h*.55F);
                else if (kind == "max") g.DrawRectangle(p,x+w*.27F,y+h*.27F,w*.46F,h*.46F);
                else if (kind == "plus") { g.DrawLine(p,x+w*.5F,y+h*.2F,x+w*.5F,y+h*.8F); g.DrawLine(p,x+w*.2F,y+h*.5F,x+w*.8F,y+h*.5F); }
                else if (kind == "stop") g.DrawRectangle(p,x+w*.28F,y+h*.28F,w*.44F,h*.44F);
                else if (kind == "log") { g.DrawRectangle(p,x+w*.18F,y+h*.14F,w*.64F,h*.72F); for(int i=0;i<3;i++) g.DrawLine(p,x+w*.34F,y+h*(.32F+i*.18F),x+w*.67F,y+h*(.32F+i*.18F)); }
                else if (kind == "exit") { g.DrawEllipse(p,x+2,y+2,w*.62F,h*.62F); g.DrawLine(p,x+w*.64F,y+h*.64F,x+w-1,y+h-1); }
                else if (kind == "quality") { g.DrawEllipse(p,x+2,y+2,w-4,h-4); g.DrawEllipse(p,x+w*.32F,y+2,w*.36F,h-4); g.DrawLine(p,x+2,y+h/2,x+w-2,y+h/2); }
                else if (kind == "settings") { g.DrawEllipse(p,x+w*.16F,y+h*.16F,w*.68F,h*.68F); g.DrawEllipse(p,x+w*.37F,y+h*.37F,w*.26F,h*.26F); }
                else if (kind == "folder") { g.DrawLines(p,new[]{new PointF(x+w*.12F,y+h*.28F),new PointF(x+w*.4F,y+h*.28F),new PointF(x+w*.5F,y+h*.4F),new PointF(x+w*.88F,y+h*.4F),new PointF(x+w*.88F,y+h*.8F),new PointF(x+w*.12F,y+h*.8F),new PointF(x+w*.12F,y+h*.28F)}); }
                else if (kind == "shield") { g.DrawLines(p,new[]{new PointF(x+w*.5F,y+h*.12F),new PointF(x+w*.83F,y+h*.25F),new PointF(x+w*.79F,y+h*.62F),new PointF(x+w*.5F,y+h*.88F),new PointF(x+w*.21F,y+h*.62F),new PointF(x+w*.17F,y+h*.25F),new PointF(x+w*.5F,y+h*.12F)}); g.DrawLines(p,new[]{new PointF(x+w*.33F,y+h*.49F),new PointF(x+w*.46F,y+h*.62F),new PointF(x+w*.68F,y+h*.38F)}); }
                else { g.DrawLine(p,x+w*.15F,y+h*.34F,x+w*.85F,y+h*.34F); g.DrawLines(p,new[]{new PointF(x+w*.65F,y+h*.14F),new PointF(x+w*.85F,y+h*.34F),new PointF(x+w*.65F,y+h*.54F)}); g.DrawLine(p,x+w*.85F,y+h*.7F,x+w*.15F,y+h*.7F); g.DrawLines(p,new[]{new PointF(x+w*.35F,y+h*.5F),new PointF(x+w*.15F,y+h*.7F),new PointF(x+w*.35F,y+h*.9F)}); }
            }
        }
    }

    internal sealed class SoftButton : Button
    {
        public bool Primary, Selected, Borderless;
        public string Glyph;
        private bool hover;
        public SoftButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); FlatStyle = FlatStyle.Flat; TabStop = true; }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var parent = Parent == null ? Color.White : Parent.BackColor; g.Clear(parent);
            Color fill = Primary ? (hover ? Color.FromArgb(234, 98, 10) : Ui.Blue) : Selected ? Color.FromArgb(230, 230, 236) : hover ? Color.FromArgb(238, 238, 242) : Borderless ? parent : Color.White;
            Color ink = !Enabled ? Color.FromArgb(169,169,178) : Primary ? Color.White : Ui.Ink;
            if (!Enabled && Primary) fill = Color.FromArgb(250, 204, 173);
            using(var path = Ui.Round(new RectangleF(.6F,.6F,Width-1.2F,Height-1.2F), Math.Max(5, Height*.17F)))
            using(var brush = new SolidBrush(fill)) { g.FillPath(brush,path); if(!Borderless && !Primary) using(var pen = new Pen(Ui.Border)) g.DrawPath(pen,path); }
            var text = ClientRectangle;
            if(!String.IsNullOrEmpty(Glyph)) { int d = Math.Min(20,Height-12); int left = String.IsNullOrEmpty(Text) ? (Width-d)/2 : 12; Ui.LineIcon(g,Glyph,new Rectangle(left,(Height-d)/2,d,d),ink); if(!String.IsNullOrEmpty(Text)) { text.X += d+15; text.Width -= d+22; } }
            if(!String.IsNullOrEmpty(Text)) TextRenderer.DrawText(g,Text,Font,text,ink,TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | (String.IsNullOrEmpty(Glyph) ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
            if(Focused && ShowFocusCues) using(var pen = new Pen(Ui.Active)) { pen.DashStyle=DashStyle.Dot; g.DrawRectangle(pen,3,3,Width-7,Height-7); }
        }
    }

    internal class RoundedPanel : Panel
    {
        public Color Line = Ui.Border;
        public int Radius = 9;
        public RoundedPanel() { DoubleBuffered = true; BackColor = Color.White; }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Color.White : Parent.BackColor); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using(var path = Ui.Round(new RectangleF(.5F,.5F,Width-1,Height-1),Radius))
            using(var brush = new SolidBrush(BackColor)) { e.Graphics.FillPath(brush,path); using(var pen = new Pen(Line)) e.Graphics.DrawPath(pen,path); }
        }
    }

    internal sealed class VerticalCardList : Panel
    {
        private readonly Panel viewport=new Panel(), stack=new Panel();
        private readonly VScrollBar scroll=new VScrollBar();
        private bool arranging;
        public Control.ControlCollection Items { get { return stack.Controls; } }
        public VerticalCardList()
        {
            DoubleBuffered=true; AutoScroll=false; BackColor=Color.White;
            viewport.BackColor=Color.White; stack.BackColor=Color.White;
            Controls.Add(viewport); Controls.Add(scroll); viewport.Controls.Add(stack);
            stack.ControlAdded+=(s,e)=> { e.Control.VisibleChanged+=(a,b)=>LayoutItems(); LayoutItems(); };
            stack.ControlRemoved+=(s,e)=>LayoutItems();
            scroll.ValueChanged+=(s,e)=>LayoutItems();
            viewport.MouseWheel+=(s,e)=>MoveWheel(e.Delta); stack.MouseWheel+=(s,e)=>MoveWheel(e.Delta);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutItems(); }
        protected override void OnMouseWheel(MouseEventArgs e) { MoveWheel(e.Delta); base.OnMouseWheel(e); }
        private void MoveWheel(int delta)
        {
            if(!scroll.Visible) return;
            int max=Math.Max(0,scroll.Maximum-scroll.LargeChange+1);
            scroll.Value=Math.Max(0,Math.Min(max,scroll.Value-delta/120*60));
        }
        public void LayoutItems()
        {
            if(arranging||viewport==null||stack==null||scroll==null) return;
            arranging=true;
            try
            {
                int total=0;
                foreach(Control item in stack.Controls) if(item.Visible) total+=item.Height+item.Margin.Vertical;
                bool needsScroll=total>ClientSize.Height;
                scroll.Visible=needsScroll;
                int width=Math.Max(0,ClientSize.Width-(needsScroll?scroll.Width+6:2));
                viewport.SetBounds(0,0,width,ClientSize.Height);
                scroll.SetBounds(ClientSize.Width-scroll.Width,0,scroll.Width,ClientSize.Height);
                scroll.LargeChange=Math.Max(1,ClientSize.Height); scroll.SmallChange=40;
                scroll.Maximum=Math.Max(0,total-1);
                int max=Math.Max(0,total-ClientSize.Height); if(scroll.Value>max) scroll.Value=max;
                if(!needsScroll) scroll.Value=0;
                stack.SetBounds(0,-scroll.Value,width,Math.Max(total,ClientSize.Height));
                int top=0;
                foreach(Control item in stack.Controls)
                {
                    if(!item.Visible) continue;
                    top+=item.Margin.Top; item.SetBounds(item.Margin.Left,top,Math.Max(1,width-item.Margin.Horizontal),item.Height); top+=item.Height+item.Margin.Bottom;
                }
            }
            finally { arranging=false; }
        }
    }

    internal sealed class QualityTab : RadioButton
    {
        public QualityTab()
        {
            Appearance=Appearance.Button;
            AutoSize=false;
            Dock=DockStyle.Fill;
            Margin=Padding.Empty;
            FlatStyle=FlatStyle.Flat;
            Font=new Font("Microsoft YaHei UI",8.5F);
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            int line=Math.Max(1,(int)(g.DpiX/96F));
            g.Clear(Color.White);
            using(var border=new SolidBrush(Ui.Border))
                g.FillRectangle(border,0,Height-line,Width,line);
            if(Checked)
            {
                using(var accent=new SolidBrush(Ui.Active))
                    g.FillRectangle(accent,3,Height-3*line,Width-6,3*line);
            }
            TextRenderer.DrawText(g,Text,Font,ClientRectangle,Checked?Ui.Active:Ui.Ink,
                TextFormatFlags.NoPadding|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            if(Focused&&ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4));
        }
    }

    internal sealed class VpnCard : RoundedPanel
    {
        public readonly VpnProfile Profile;
        private readonly Label name, websiteLabel, badge;
        private readonly SoftButton visit;
        private readonly string website;
        private readonly SoftButton start, edit;
        public readonly string Title, QualityLabel;
        private readonly PictureBox icon;
        private Icon image;
        private bool running, keep, qualityMode;
        private string lastRender;
        internal int RenderRevision { get; private set; }
        public event Action<VpnProfile> StartRequested, StopRequested, EditRequested, MoreRequested;

        public VpnCard(VpnProfile profile,string title,string subscription)
        {
            Title=title; QualityLabel=profile.QualityFor(subscription);
            Profile = profile; Height = 94; Margin = new Padding(0,0,0,10);
            icon = new PictureBox { SizeMode = PictureBoxSizeMode.CenterImage, BackColor = Color.Transparent };
            try { if(System.IO.File.Exists(profile.Executable)) { image=Icon.ExtractAssociatedIcon(profile.Executable); icon.Image=image.ToBitmap(); } } catch(ArgumentException) { } catch(System.IO.IOException) { }
            if(icon.Image==null) icon.Paint+=(s,e)=>Ui.LineIcon(e.Graphics,"switch",new Rectangle(8,8,24,24),Ui.Blue);
            name=Ui.Label(title,10F,Ui.Ink,true); name.UseMnemonic=false; website=profile.WebsiteFor(subscription);
            websiteLabel=Ui.Label(website??"未设置官网",8F,Ui.Muted,false);
            websiteLabel.UseMnemonic=false;
            websiteLabel.AutoEllipsis=true;
            visit=(SoftButton)Ui.Button("访问官网",false);
            visit.AccessibleName="访问官网 "+title;
            visit.Enabled=website!=null;
            visit.Click+=(s,e)=>
            {
                if(website==null) return;
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(website){UseShellExecute=true}); }
                catch(Exception ex) { MessageBox.Show(this,ex.Message,"无法打开官网",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
            };
            badge=Ui.Label("未运行",8.5F,Ui.Muted,false); badge.TextAlign=ContentAlignment.MiddleRight;
            start=(SoftButton)Ui.Button("启用",false); start.Click+=(s,e)=> { var h=running&&!keep?StopRequested:StartRequested; if(h!=null) h(Profile); };
            edit=(SoftButton)Ui.Button("编辑",false); edit.Borderless=true; edit.Click+=(s,e)=> { if(EditRequested!=null) EditRequested(Profile); };
            Controls.AddRange(new Control[]{icon,name,websiteLabel,badge,visit,start,edit});
            AccessibleName=title+" VPN 软件卡片";
            MouseEventHandler context=(s,e)=> { if(e.Button==MouseButtons.Right && MoreRequested!=null) MoreRequested(Profile); };
            MouseUp+=context;
            foreach(Control child in Controls) child.MouseUp+=context;
        }
        public void SetQualityMode(bool active)
        {
            if(qualityMode==active) return;
            qualityMode=active;
            websiteLabel.Text=(active?QualityLabel+"  ·  ":"")+(website??"未设置官网");
            if(!running) start.Text=active?"连接":"启用";
        }
        public void Update(VpnState state, bool enabled, bool conflict=false)
        {
            string signature=state.Phase+"|"+state.Running+"|"+state.Error+"|"+enabled+"|"+conflict;
            if(signature==lastRender) return;
            lastRender=signature; RenderRevision++;
            running=state.Running; keep=conflict&&running; BackColor=running ? Color.FromArgb(235,244,255) : Color.White; Line=running?Ui.Active:Ui.Border;
            badge.Text=state.Phase??(state.Error!=null?"状态未知":running?"待确认":"未运行");
            switch(badge.Text)
            {
                case "网络已就绪": badge.ForeColor=Ui.Success; break;
                case "网络异常": badge.ForeColor=Color.Firebrick; break;
                case "启动中": badge.ForeColor=Color.FromArgb(200,90,0); break;
                case "正在退出": badge.ForeColor=Color.DarkGoldenrod; break;
                case "未运行": badge.ForeColor=Ui.Muted; break;
                default: badge.ForeColor=Color.FromArgb(160,105,16); break;
            }
            start.Text=keep?"保留":running?"停止":qualityMode?"连接":"启用"; start.Primary=!running||keep; start.Enabled=enabled; edit.Enabled=enabled;
            Invalidate(true);
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e); if(icon==null||edit==null) return; float scale=DeviceScale(); int pad=(int)(16*scale), side=(int)(36*scale), unit=(int)(21*scale);
            icon.SetBounds(pad,(Height-side)/2,side,side);
            int left=pad+side+(int)(12*scale), buttons=(int)(320*scale), textWidth=Math.Max(60,Width-left-buttons-pad);
            name.SetBounds(left,(int)(13*scale),textWidth,unit);
            websiteLabel.SetBounds(left,(int)(37*scale),textWidth,unit);
            edit.SetBounds(Width-pad-(int)(50*scale),(Height-(int)(32*scale))/2,(int)(50*scale),(int)(32*scale));
            start.SetBounds(edit.Left-(int)(72*scale),(Height-(int)(32*scale))/2,(int)(66*scale),(int)(32*scale));
            visit.SetBounds(start.Left-(int)(96*scale),start.Top,(int)(88*scale),start.Height);
            badge.SetBounds(visit.Left-(int)(92*scale),(Height-unit)/2,(int)(80*scale),unit);
        }
        private float DeviceScale() { using(var g=CreateGraphics()) return g.DpiX/96F; }
        protected override void Dispose(bool disposing) { if(disposing) { if(icon.Image!=null) icon.Image.Dispose(); if(image!=null) image.Dispose(); } base.Dispose(disposing); }
    }
}
