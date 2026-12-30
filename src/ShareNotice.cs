// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
namespace MoonLink {
// A visible, local way to end sharing even while the main window is minimized.
internal sealed class ShareNotice : Form {
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr param,IntPtr data);
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {
        get{var cp=base.CreateParams;cp.ExStyle|=0x08000000;return cp;}
    }
    readonly Button leave;
#if TEST_HOST_WINDOW
    public void TestStop(){leave.PerformClick();}
#endif
    public ShareNotice(Form main,Action stop,Action show,bool personal=false){
        AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.Manual;
        FormBorderStyle=FormBorderStyle.None;
        Text="月桥 · 正在共享桌面";ShowInTaskbar=false;TopMost=true;
        BackColor=Color.FromArgb(45,46,50);ForeColor=Color.White;
        var area=Screen.FromControl(main).WorkingArea;
        float scale;
        using(var g=main.CreateGraphics())scale=g.DpiX/96f;
        Func<int,int> px=n=>(int)Math.Round(n*scale);
        ClientSize=new Size(px(275),px(42));
        // Keep the local sharing indicator away from the client's top-centre controls.
        Location=new Point(Math.Max(area.Left,area.Right-Width-px(14)),Math.Max(area.Top,area.Bottom-Height-px(14)));
        Font=new Font("Microsoft YaHei UI",9.3f,FontStyle.Regular);
        var dot=new Label{Text="●",TextAlign=ContentAlignment.MiddleCenter,ForeColor=Color.FromArgb(255,126,117),
            Bounds=new Rectangle(px(5),0,px(25),Height),Cursor=Cursors.SizeAll};
        var title=new Label{Text="月桥 · 正在共享桌面",TextAlign=ContentAlignment.MiddleLeft,
            Bounds=new Rectangle(px(30),0,px(151),Height),Cursor=Cursors.SizeAll};
        leave=new Button{Text=personal?"断开连接":"关闭被控",FlatStyle=FlatStyle.Flat,ForeColor=Color.FromArgb(100,24,19),
            BackColor=Color.FromArgb(255,190,183),Bounds=new Rectangle(px(184),px(6),px(84),px(30)),Cursor=Cursors.Hand};
        leave.FlatAppearance.BorderSize=0;
        leave.Click+=(o,e)=>{leave.Enabled=false;leave.Text="正在停止";stop();};
        MouseEventHandler drag=(o,e)=>{
            if(e.Button!=MouseButtons.Left)return;
            if(e.Clicks==2){show();return;}
            ReleaseCapture();SendMessage(Handle,0xa1,(IntPtr)2,IntPtr.Zero);
        };
        MouseDown+=drag;title.MouseDown+=drag;dot.MouseDown+=drag;
        Controls.AddRange(new Control[]{dot,title,leave});
        Shown+=(o,e)=>{int round=2;DwmSetWindowAttribute(Handle,33,ref round,sizeof(int));};
        FormClosing+=(o,e)=>{if(e.CloseReason==CloseReason.UserClosing)stop();};
    }
}
}
