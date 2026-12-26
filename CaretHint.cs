using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using NativeUIA;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

class Hint : Form {
    [StructLayout(LayoutKind.Sequential)]
    struct Gui {
        public int size,flags;
        public IntPtr active,focus,capture,menu,move,caret;
        public int left,top,right,bottom;
    }
    [StructLayout(LayoutKind.Sequential,Pack=1)]
    struct Blend {public byte op,flags,alpha,format;}
    [DllImport("user32")] static extern bool GetGUIThreadInfo(uint t,ref Gui g);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr w,ref Point p);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr w,IntPtr pid);
    [DllImport("user32")] static extern IntPtr GetKeyboardLayout(uint t);
    [DllImport("user32")] static extern short GetKeyState(int k);
    [DllImport("imm32")] static extern IntPtr ImmGetDefaultIMEWnd(IntPtr h);
    [DllImport("user32")] static extern IntPtr SendMessageTimeout(IntPtr h,uint msg,IntPtr w,IntPtr l,uint flags,uint timeout,out IntPtr result);
    [DllImport("oleacc")] static extern int AccessibleObjectFromWindow(IntPtr w,uint id,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out Accessibility.IAccessible obj);
    [DllImport("user32")] static extern IntPtr MonitorFromPoint(Point p,uint flags);
    [DllImport("shcore")] static extern int GetDpiForMonitor(IntPtr m,int type,out uint x,out uint y);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h,int cmd);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32")] static extern bool UpdateLayeredWindow(IntPtr h,IntPtr dest,ref Point pos,ref Size size,IntPtr src,ref Point zero,int key,ref Blend blend,uint flags);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr h);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    static readonly IntPtr Z=IntPtr.Zero;
    protected override CreateParams CreateParams {
        get {var c=base.CreateParams;c.ExStyle|=0x080800A8;return c;}
    }
    protected override bool ShowWithoutActivation {get{return true;}}
    static Gui Current(){
        Gui g=new Gui();g.size=Marshal.SizeOf(g);GetGUIThreadInfo(0,ref g);
        if(g.focus==Z)g.focus=GetForegroundWindow();
        return g;
    }
    static string Mode(Gui g){
        if(g.focus==Z)return null;
        uint t=GetWindowThreadProcessId(g.focus,Z);
        if(t==0)return null;
        int lang=(int)(GetKeyboardLayout(t).ToInt64()&65535);
        if(lang==0)return null;
        if((lang&1023)!=4){
            try{return System.Globalization.CultureInfo.GetCultureInfo(lang).TwoLetterISOLanguageName.ToUpperInvariant();}
            catch{return null;}
        }
        IntPtr ime=ImmGetDefaultIMEWnd(g.focus),conv;
        if(ime==Z||SendMessageTimeout(ime,0x283,(IntPtr)1,Z,2,35,out conv)==Z)return null;
        return (conv.ToInt64()&1)!=0?"中":"A";
    }
    static bool Valid(Rectangle r){
        return r.Height>0 && r.Height<400 && r.Width>=0 && r.Width<400 &&
          Screen.FromPoint(r.Location).Bounds.Contains(r.Location);
    }
    static Rectangle Native(Gui g){
        Point p=new Point(g.left,g.top);
        if(g.caret!=Z && ClientToScreen(g.caret,ref p)){
            var r=new Rectangle(p.X,p.Y,Math.Abs(g.right-g.left),g.bottom-g.top);
            if(Valid(r))return r;
        }
        return Rectangle.Empty;
    }
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr w,out NativeRect r);
    [StructLayout(LayoutKind.Sequential)] struct NativeRect {
        public int left,top,right,bottom;
        public Rectangle Area {get{return Rectangle.FromLTRB(left,top,right,bottom);}}
    }
    static Rectangle ReadRange(IUIAutomationTextRange range){
        if(range==null)return Rectangle.Empty;
        // Collapse a selection to its end. Inspect just the neighbouring glyph if a
        // provider supplies no bounds for a zero-length insertion point.
        var start=(TextPatternRangeEndpoint)0;var end=(TextPatternRangeEndpoint)1;
        if(range.CompareEndpoints(start,range,end)!=0)range.MoveEndpointByRange(start,range,end);
        for(int i=0;i<3;i++){
            var t=range.Clone();
            if(i==1 && t.MoveEndpointByUnit(end,(TextUnit)0,1)==0)continue;
            if(i==2 && t.MoveEndpointByUnit(start,(TextUnit)0,-1)==0)continue;
            var a=t.GetBoundingRectangles();
            if(a==null || a.Length<4 || a[2]>180)continue;
            var r=new Rectangle((int)Math.Round(a[0]+(i==2?a[2]:0)),(int)Math.Round(a[1]),1,(int)Math.Round(a[3]));
            if(Valid(r))return r;
        }
        return Rectangle.Empty;
    }
    static Rectangle AccessibleCaret(IntPtr w){
        try{
            Guid id=typeof(Accessibility.IAccessible).GUID;
            Accessibility.IAccessible a;
            if(w!=Z && AccessibleObjectFromWindow(w,0xfffffff8,ref id,out a)==0 && a!=null){
                int x,y,width,height;a.accLocation(out x,out y,out width,out height,0);
                var r=new Rectangle(x,y,width,height);
                if(Valid(r))return r;
            }
        }catch(Exception){}
        return Rectangle.Empty;
    }
    static IUIAutomation automation;
    static Rectangle Alternative(Gui info,out Rectangle edit){
        edit=Rectangle.Empty;
        var result=AccessibleCaret(info.focus);
        if(Valid(result))return result;
        try{
            if(automation==null)automation=new CUIAutomation();
            var e=automation.GetFocusedElement();
            for(int n=0;n<5 && e!=null;n++,e=automation.RawViewWalker.GetParentElement(e)){
                if(n==0 || e.CurrentControlType==50004){
                    var b=e.CurrentBoundingRectangle;
                    if(b.right-b.left>=20 && b.bottom-b.top>=10 && b.bottom-b.top<450 && edit.IsEmpty)
                        edit=Rectangle.FromLTRB(b.left,b.top,b.right,b.bottom);
                }
                try{
                    var p=e.GetCurrentPattern(10024) as IUIAutomationTextPattern2;
                    if(p!=null){
                        int active;var range=p.GetCaretRange(out active);
                        if(active!=0){result=ReadRange(range);if(Valid(result))return result;}
                    }
                }catch(COMException){}
                try{
                    var p=e.GetCurrentPattern(10014) as IUIAutomationTextPattern;
                    if(p!=null){
                        var a=p.GetSelection();
                        if(a!=null && a.Length>0){
                            var selected=a.GetElement(0);
                            result=ReadRange(selected);
                            if(!Valid(result) && !edit.IsEmpty && edit.Height<105 && e.CurrentClassName=="TextBox" &&
                               selected.CompareEndpoints((TextPatternRangeEndpoint)1,p.DocumentRange,(TextPatternRangeEndpoint)0)==0){
                                return new Rectangle(edit.Left+edit.Height*3/8,edit.Top+edit.Height/5,1,edit.Height*3/5);
                            }
                            if(Valid(result))return result;
                        }
                    }
                }catch(COMException){}
            }
        }catch(Exception){automation=null;}
        if(info.active!=info.focus)return AccessibleCaret(info.active);
        return Rectangle.Empty;
    }
    static GraphicsPath Rounded(float x,float y,float w,float h,float radius){
        var p=new GraphicsPath();float d=radius*2;
        p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);
        p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);
        p.CloseFigure();return p;
    }
    static Bitmap DrawBadge(string label,float scale){
        int width=label.Length>2?62:label.Length==2?42:34;
        const int pad=8,height=30;
        var b=new Bitmap((int)Math.Ceiling((width+2*pad)*scale),(int)Math.Ceiling((height+2*pad)*scale),PixelFormat.Format32bppPArgb);
        using(var large=new Bitmap(b.Width*3,b.Height*3,PixelFormat.Format32bppPArgb)){
        using(var g=Graphics.FromImage(large)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.TranslateTransform(large.Width/2f,large.Height/2f);
            g.ScaleTransform(scale*3,scale*3);
            float left=-width/2f;
            for(int i=6;i>0;i--)
                using(var path=Rounded(left-i,-13-i,width+2*i,height+2*i,9+i))
                using(var shadow=new SolidBrush(Color.FromArgb(2+(6-i)*2,9,12,19)))g.FillPath(shadow,path);
            using(var path=Rounded(left,-15,width,height,9))
            using(var fill=new LinearGradientBrush(new RectangleF(left,-16,width,32),Color.FromArgb(215,65,68,76),Color.FromArgb(220,44,46,53),90f))
            using(var rim=new Pen(Color.FromArgb(53,255,255,255),0.65f)){
                g.FillPath(fill,path);g.DrawPath(rim,path);
            }
            if(label=="⇪"){
                using(var pen=new Pen(Color.White,1.35f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round}){
                    g.DrawPolygon(pen,new PointF[]{new PointF(0,-7),new PointF(7,0),new PointF(3.5f,0),
                        new PointF(3.5f,3.5f),new PointF(-3.5f,3.5f),new PointF(-3.5f,0),new PointF(-7,0)});
                    g.DrawLine(pen,-3.5f,7,3.5f,7);
                }
            }else{
                bool chinese=label=="中";
                using(var family=new FontFamily(chinese?"Microsoft YaHei UI":"Segoe UI"))
                using(var glyph=new GraphicsPath()){
                    glyph.AddString(label,family,(int)FontStyle.Regular,chinese?15.5f:label.Length==1?17:14,PointF.Empty,StringFormat.GenericTypographic);
                    var ink=glyph.GetBounds();
                    g.TranslateTransform(-ink.Left-ink.Width/2,-ink.Top-ink.Height/2);
                    g.FillPath(Brushes.White,glyph);
                }
            }
        }
        using(var output=Graphics.FromImage(b)){
            output.InterpolationMode=InterpolationMode.HighQualityBicubic;
            output.PixelOffsetMode=PixelOffsetMode.Half;
            output.DrawImage(large,new Rectangle(0,0,b.Width,b.Height),0,0,large.Width,large.Height,GraphicsUnit.Pixel);
        }
        }
        return b;
    }

    readonly Timer poll=new Timer{Interval=85},anim=new Timer{Interval=15},deadline=new Timer{Interval=450};
    readonly Stopwatch elapsed=new Stopwatch();
    NotifyIcon tray;
    IntPtr dc,bitmap,old,focus;
    Size size;Point position;
    string last,candidate,pending;
    int ticket,busy;
    Gui target;
    Rectangle edit,lastCaret;
    IntPtr lastWindow;
    readonly Stopwatch age=new Stopwatch();
    void Remember(Gui g,Rectangle r){
        if(Valid(r)){lastWindow=g.focus;lastCaret=r;age.Restart();}
    }
    [DllImport("user32",EntryPoint="GetWindowThreadProcessId")]
    static extern uint WindowProcess(IntPtr hwnd,out uint process);
    static bool Weixin(IntPtr w){
        try{
            uint id;WindowProcess(w,out id);
            using(var p=Process.GetProcessById((int)id))
                return p.ProcessName=="Weixin" || p.ProcessName=="WeChat";
        }catch(Exception){return false;}
    }
    bool chat;
    static Rectangle FixedPoint(IntPtr window){
        NativeRect b;
        var area=Screen.FromHandle(window).WorkingArea;
        if(GetWindowRect(window,out b)){
            var clip=Rectangle.Intersect(area,b.Area);
            if(clip.Width>100 && clip.Height>90)area=clip;
        }
        uint x,y;
        float scale=GetDpiForMonitor(MonitorFromPoint(new Point(area.Right-1,area.Bottom-1),2),0,out x,out y)==0?x/96f:1f;
        return new Rectangle(area.Right-Math.Min(area.Width*3/4,(int)(95*scale)),
            area.Bottom-Math.Min(area.Height/2,(int)(92*scale)),1,1);
    }
    void Fallback(){
        deadline.Stop();
        var g=Current();
        if(pending==null || g.focus!=target.focus){pending=null;return;}
        var r=Native(g);
        if(!Valid(r) && chat)r=FixedPoint(g.active!=Z?g.active:g.focus);
        if(!Valid(r) && lastWindow==g.focus && age.IsRunning && age.ElapsedMilliseconds<650 &&
            (edit.IsEmpty || edit.Contains(lastCaret.Location)))r=lastCaret;
        if(!Valid(r)){
            NativeRect bounds;
            var area=edit;
            if(area.IsEmpty && GetWindowRect(g.focus,out bounds))area=bounds.Area;
            if(area.IsEmpty)area=Screen.FromHandle(g.focus).WorkingArea;
            area.Intersect(Screen.FromHandle(g.focus).WorkingArea);
            if(area.IsEmpty){pending=null;return;}
            r=new Rectangle(area.Width>210?area.Right-165:area.Left,area.Bottom-Math.Min(42,area.Height/2),1,1);
        }
        Popup(pending,r);
    }
    bool caps,shown;
    static bool Caps(){return (GetKeyState(20)&1)!=0;}
    void Clear(){
        anim.Stop();ShowWindow(Handle,0);shown=false;
        if(dc!=Z){SelectObject(dc,old);DeleteObject(bitmap);DeleteDC(dc);dc=Z;}
    }
    static Point Place(Rectangle r,Rectangle area,Size s){
        int x=r.Right,y=r.Top+(r.Height-s.Height)/2;
        if(x+s.Width>area.Right)x=r.Left-s.Width;
        return new Point(Math.Max(area.Left,Math.Min(area.Right-s.Width,x)),Math.Max(area.Top,Math.Min(area.Bottom-s.Height,y)));
    }
    void Popup(string label,Rectangle r){
        deadline.Stop();pending=null;Clear();
        if(!Valid(r))return;
        uint x,y;
        float scale=GetDpiForMonitor(MonitorFromPoint(r.Location,2),0,out x,out y)==0?x/96f:1f;
        using(var b=DrawBadge(label,scale)){
            size=b.Size;bitmap=b.GetHbitmap(Color.FromArgb(0));
        }
        position=Place(r,Screen.FromPoint(r.Location).WorkingArea,size);
        dc=CreateCompatibleDC(Z);old=SelectObject(dc,bitmap);
        elapsed.Restart();Frame();
        SetWindowPos(Handle,(IntPtr)(-1),0,0,0,0,19);
        ShowWindow(Handle,8);anim.Start();
    }
    void Frame(){
        double ms=elapsed.Elapsed.TotalMilliseconds;
        if(ms>=990){Clear();return;}
        var blend=new Blend{alpha=(byte)(255*Math.Min(1,Math.Min((ms+8)/85,(990-ms)/160))),format=1};
        var zero=Point.Empty;
        shown=UpdateLayeredWindow(Handle,Z,ref position,ref size,dc,ref zero,0,ref blend,2);
        anim.Interval=ms>85 && ms<810?Math.Max(15,(int)(820-ms)):15;
    }
    void Notify(string label,Gui info){
        ++ticket;target=info;pending=label;edit=Rectangle.Empty;
        chat=Weixin(info.focus);deadline.Stop();deadline.Interval=chat?175:450;deadline.Start();
        Locate();
    }
    void Locate(){
        int token=ticket;
        Gui info=Current();
        if(info.focus!=target.focus){pending=null;deadline.Stop();return;}
        var r=Native(info);
        if(Valid(r)){Remember(info,r);Popup(pending,r);return;}
        if(Interlocked.CompareExchange(ref busy,1,0)!=0)return;
        ThreadPool.QueueUserWorkItem(delegate{
            try{
                Rectangle field;
                var found=Alternative(info,out field);
                BeginInvoke((Action)delegate{
                    if(token!=ticket || pending==null || Current().focus!=info.focus)return;
                    if(!field.IsEmpty)edit=field;
                    if(chat && !Valid(found)){Fallback();return;}
                    if(Valid(found)){Remember(info,found);Popup(pending,found);}
                });
            }catch(InvalidOperationException){}finally{Interlocked.Exchange(ref busy,0);}
        });
    }
    string Change(IntPtr w,string mode,bool locked){
        bool switched=locked!=caps;caps=locked;
        if(focus!=w || switched){focus=w;last=mode;candidate=null;}
        if(switched)return caps?"⇪":(mode??"a");
        if(mode==null)return null;
        if(last==null || mode==last){last=mode;candidate=null;return null;}
        if(candidate!=mode){candidate=mode;return null;}
        last=mode;candidate=null;return caps?"⇪":mode;
    }
    void Sample(){
        var g=Current();
        if(g.focus!=focus){age.Reset();if(shown)Clear();}
        var r=Native(g);
        if(Valid(r))Remember(g,r);
        var label=Change(g.focus,Mode(g),Caps());
        if(label!=null)Notify(label,g);else if(pending!=null)Locate();
    }
    const string run=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static string command="\""+Application.ExecutablePath+"\"";
    static bool Startup(){
        using(var k=Registry.CurrentUser.OpenSubKey(run))
            return k!=null && (string)k.GetValue("CaretHint")==command;
    }
    public Hint(){
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
        var hwnd=Handle;
        anim.Tick+=delegate{Frame();};
        deadline.Tick+=delegate{Fallback();};
        poll.Tick+=delegate{Sample();};
    }
    void Run(){
        var menu=new ContextMenuStrip();
        menu.Items.Add("预览提示",null,delegate{Notify("中",Current());});
        var startup=menu.Items.Add("登录时启动") as ToolStripMenuItem;
        startup.Checked=Startup();
        startup.Click+=delegate{
            try{
                using(var k=Registry.CurrentUser.CreateSubKey(run)){
                    if(Startup())k.DeleteValue("CaretHint",false);
                    else k.SetValue("CaretHint",command);
                }
                startup.Checked=Startup();
            }catch(Exception ex){MessageBox.Show(ex.Message,"光标提示");}
        };
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出",null,delegate{Application.ExitThread();});
        using(tray=new NotifyIcon{Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath),Text="光标提示 1.2 · 右键打开菜单",ContextMenuStrip=menu,Visible=true}){
            tray.DoubleClick+=delegate{Notify("中",Current());};
            caps=Caps();Sample();poll.Start();Application.Run();
            poll.Stop();deadline.Stop();Clear();tray.Visible=false;
        }
        menu.Dispose();
    }
    [STAThread] static void Main(string[] args){
        Application.EnableVisualStyles();
        bool first;
        using(var mutex=new Mutex(true,@"Local\CaretHint.Win11.1",out first)){
            if(first)using(var app=new Hint())app.Run();
        }
    }
}



