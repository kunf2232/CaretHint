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
    const string wxSettings=@"HKEY_CURRENT_USER\Software\CaretHint";
    readonly Timer calibrate=new Timer{Interval=5000};
    [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    static Point savedStart;
    static float Scale(IntPtr window){
        uint dpi=GetDpiForWindow(window);
        return dpi>0?dpi/96f:1f;
    }
    static void LoadStart(){
        try{
            var raw=Registry.GetValue(wxSettings,"WeixinStart",null) as string;
            if(raw==null)return;
            var parts=raw.Split(',');
            int x,y;
            if(parts.Length==2 && int.TryParse(parts[0],out x) && int.TryParse(parts[1],out y) &&
                x>0 && x<10000 && y>0 && y<10000)savedStart=new Point(x,y);
        }catch(Exception){}
    }
    static Rectangle StartAt(Rectangle area,float scale,Point offset){
        int x=offset.IsEmpty?(int)Math.Min(area.Width*0.4,320*scale):(int)Math.Round(offset.X*scale);
        int y=offset.IsEmpty?(int)Math.Min(area.Height*0.28,140*scale):(int)Math.Round(offset.Y*scale);
        int half=Math.Max(1,(int)Math.Round(9*scale));
        return new Rectangle(area.Left+Math.Max(0,Math.Min(area.Width-1,x)),
            area.Bottom-Math.Min(area.Height-half,Math.Max(half,y))-half,1,2*half);
    }
    static Rectangle FixedPoint(IntPtr window){
        NativeRect b;
        if(!GetWindowRect(window,out b) || b.Area.Width<80 || b.Area.Height<70)return Rectangle.Empty;
        return StartAt(b.Area,Scale(window),savedStart);
    }
    void SaveStart(){
        calibrate.Stop();
        var pt=Cursor.Position;
        var w=GetAncestor(WindowFromPoint(pt),2);
        NativeRect b;
        if(w==Z || !Weixin(w) || !GetWindowRect(w,out b) || !b.Area.Contains(pt)){
            tray.ShowBalloonTip(3000,"校准未保存","鼠标没有停在微信窗口内，原位置已保留。",ToolTipIcon.Info);return;
        }
        float scale=Scale(w);
        var offset=new Point((int)Math.Round((pt.X-b.left)/scale),(int)Math.Round((b.bottom-pt.Y)/scale));
        if(offset.X<1 || offset.Y<1)return;
        try{
            Registry.SetValue(wxSettings,"WeixinStart",offset.X+","+offset.Y);
            savedStart=offset;
            Popup(Caps()?"⇪":(Mode(Current())??"中"),FixedPoint(w));
        }catch(Exception){tray.ShowBalloonTip(3000,"光标提示","未能保存校准位置。",ToolTipIcon.Warning);}
    }
    void Fallback(){
        deadline.Stop();
        var g=Current();
        if(pending==null || g.focus!=target.focus){pending=null;return;}
        var r=Native(g);

        if(!Valid(r) && lastWindow==g.focus && age.IsRunning && age.ElapsedMilliseconds<650 &&
            (edit.IsEmpty || edit.Contains(lastCaret.Location)))r=lastCaret;
        if(!Valid(r) && chat)r=FixedPoint(g.active!=Z?g.active:g.focus);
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
        int x=r.Left+(r.Width-s.Width)/2,y=r.Bottom;
        if(y+s.Height>area.Bottom)y=r.Top-s.Height;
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
        var area=Screen.FromPoint(r.Location).WorkingArea;
        position=Place(r,area,size);
        dc=CreateCompatibleDC(Z);old=SelectObject(dc,bitmap);
        elapsed.Restart();Frame();
        SetWindowPos(Handle,(IntPtr)(-1),0,0,0,0,19);
        ShowWindow(Handle,8);AvoidSearchPanel();anim.Start();
    }
    [DllImport("user32")]static extern IntPtr GetWindow(IntPtr h,uint cmd);
    void AvoidSearchPanel(){
        var panel=GetForegroundWindow();
        if(!SearchHost(panel))return;
        NativeRect bounds;
        if(!GetWindowRect(panel,out bounds) || !bounds.Area.IntersectsWith(new Rectangle(position,size)))return;
        var prev=GetWindow(panel,3);
        for(int i=0;prev!=Z && i<512;i++,prev=GetWindow(prev,3))if(prev==Handle)return;
        var area=Screen.FromHandle(panel).WorkingArea;
        var b=bounds.Area;
        if(b.Top-size.Height>=area.Top)position.Y=b.Top-size.Height;
        else if(b.Right+size.Width<=area.Right)position.X=b.Right;
        else if(b.Left-size.Width>=area.Left)position.X=b.Left-size.Width;
        else if(b.Bottom+size.Height<=area.Bottom)position.Y=b.Bottom;
        Frame();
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
        chat=Weixin(info.focus);deadline.Stop();deadline.Interval=chat?220:450;deadline.Start();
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
    // Raw mouse button notifications only. Do not hook or consume foreground clicks.
    [StructLayout(LayoutKind.Sequential)]
    struct Device { public ushort page,usage; public uint flags; public IntPtr target; }
    [StructLayout(LayoutKind.Explicit,Size=48)]
    struct Input64 {
        [FieldOffset(0)] public uint type;
        [FieldOffset(28)] public ushort buttons;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct CursorState {public int size,flags; public IntPtr cursor; public Point pt;}
    [DllImport("user32")] static extern bool RegisterRawInputDevices(ref Device d,uint count,uint size);
    [DllImport("user32")] static extern uint GetRawInputData(IntPtr h,uint cmd,out Input64 data,ref uint size,uint header);
    [DllImport("user32")] static extern bool GetCursorInfo(ref CursorState state);
    [DllImport("user32")] static extern int GetSystemMetrics(int index);
    readonly Timer settle=new Timer{Interval=105};
    Point click;
    bool beam,enabled;
    int sequence,checking,attempt;
    string previousField;
    IntPtr previousFocus;
    void Listen(bool on){
        var d=new Device{page=1,usage=2,flags=on?256u:1u,target=on?Handle:Z};
        if(RegisterRawInputDevices(ref d,1,(uint)Marshal.SizeOf(d)))enabled=on;
        ++sequence;settle.Stop();searchTimer.Stop();++searchId;previousField=null;
    }
    protected override void WndProc(ref Message m){
        if(enabled && m.Msg==255){
            Input64 input;uint size=48;
            if(GetRawInputData(m.LParam,0x10000003,out input,ref size,24)==48 && input.type==0 &&
              (input.buttons & (GetSystemMetrics(23)==0?1:4))!=0){
                var state=new CursorState{size=Marshal.SizeOf(typeof(CursorState))};
                if(GetCursorInfo(ref state))StartClick(state.pt,state.cursor==Cursors.IBeam.Handle);
            }
        }
        base.WndProc(ref m);
    }
    void StartClick(Point pt,bool textCursor){
        click=pt;beam=textCursor;attempt=0;++sequence;
        settle.Stop();settle.Start();
    }
    static bool Inside(IntPtr w,Point pt){
        NativeRect bounds;
        return GetWindowRect(w,out bounds) && bounds.Area.Contains(pt);
    }
    static IUIAutomation clickAutomation;
    static string Field(Point pt,bool ibeam){
        try{
            if(clickAutomation==null)clickAutomation=new CUIAutomation();
            var e=clickAutomation.GetFocusedElement();
            if(e==null || e.CurrentIsEnabled==0)return null;
            var b=e.CurrentBoundingRectangle;
            if(!Rectangle.FromLTRB(b.left,b.top,b.right,b.bottom).Contains(pt))return null;
            int kind=e.CurrentControlType;
            if(kind!=50004 && kind!=50030 && !(ibeam && e.GetCurrentPattern(10014)!=null))return null;
            if(kind==50030 && !ibeam)return null;
            var value=e.GetCurrentPattern(10002) as IUIAutomationValuePattern;
            if(value!=null && value.CurrentIsReadOnly!=0)return null;
            var id=e.GetRuntimeId();
            return id!=null && id.Length>0?string.Join(".",id):b.left+","+b.top;
        }catch(Exception){clickAutomation=null;return null;}
    }
    void FinishClick(Gui g,string key){
        if(key==null){previousField=null;return;}
        if(previousFocus==g.focus && previousField==key)return;
        string label=Caps()?"⇪":Mode(g);
        if(label==null){if(attempt<3)settle.Start();return;}
        previousFocus=g.focus;previousField=key;
        Notify(label,g);
    }
    void CheckClick(){
        settle.Stop();++attempt;
        Gui g=Current();
        if(g.focus==Z || !Inside(g.active!=Z?g.active:g.focus,click)){previousField=null;return;}
        var caret=Native(g);
        if(Valid(caret) && Inside(g.caret,click) && (beam || Math.Abs(caret.Top-click.Y)<caret.Height+8)){
            FinishClick(g,"native"+g.caret);return;
        }
        if(beam && Weixin(g.focus)){FinishClick(g,"chat");return;}
        if(Interlocked.CompareExchange(ref checking,1,0)!=0){if(attempt<4)settle.Start();return;}
        int token=sequence;var pt=click;bool text=beam;
        var timer=Stopwatch.StartNew();
        ThreadPool.QueueUserWorkItem(delegate{
            try{
                var key=Field(pt,text);
                BeginInvoke((Action)delegate{
                    if(token!=sequence || Current().focus!=g.focus || timer.ElapsedMilliseconds>650)return;
                    if(key==null && text && attempt<2){settle.Start();return;}
                    FinishClick(g,key!=null && g.focus==searchWindow?"search":key);
                });
            }catch(InvalidOperationException){}finally{Interlocked.Exchange(ref checking,0);}
        });
    }
    // The taskbar button transfers focus to a different window. Wait for the
    // SearchHost edit control instead of hit-testing the original click.
    readonly Timer searchTimer=new Timer{Interval=125};
    IntPtr searchWindow;
    int searchPass,searchId;
    static bool SearchHost(IntPtr w){
        if(w==Z)return false;
        try{
            uint pid;WindowProcess(w,out pid);
            using(var p=Process.GetProcessById((int)pid))
                return p.ProcessName=="SearchHost" || p.ProcessName=="SearchApp";
        }catch(Exception){return false;}
    }
    void SearchFocus(Gui g){
        searchTimer.Stop();++searchId;searchPass=0;
        searchWindow=enabled && SearchHost(g.focus)?g.focus:Z;
        if(searchWindow!=Z)searchTimer.Start();
    }
    void CheckSearch(){
        if(!enabled || Current().focus!=searchWindow || ++searchPass>8 || previousField!=null){
            searchTimer.Stop();return;
        }
        if(Interlocked.CompareExchange(ref checking,1,0)!=0)return;
        int id=searchId;
        ThreadPool.QueueUserWorkItem(delegate{
            try{
                if(clickAutomation==null)clickAutomation=new CUIAutomation();
                var e=clickAutomation.GetFocusedElement();
                if(e==null || e.CurrentControlType!=50004 || e.CurrentHasKeyboardFocus==0)return;
                if(e.CurrentAutomationId!="SearchTextBox" && e.CurrentClassName!="RichEditBox")return;
                BeginInvoke((Action)delegate{
                    var g=Current();
                    if(id!=searchId || !enabled || previousField!=null || g.focus!=searchWindow || !searchTimer.Enabled)return;
                    if(!Caps() && Mode(g)==null)return;
                    searchTimer.Stop();FinishClick(g,"search");
                });
            }catch(Exception){clickAutomation=null;}finally{Interlocked.Exchange(ref checking,0);}
        });
    }
    void Sample(){
        var g=Current();
        if(g.focus!=focus){previousField=null;SearchFocus(g);age.Reset();if(shown)Clear();}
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
        searchTimer.Tick+=delegate{CheckSearch();};settle.Tick+=delegate{CheckClick();};poll.Tick+=delegate{Sample();};
    }
    void Run(){
        var menu=new ContextMenuStrip();
        menu.Items.Add("预览提示",null,delegate{Notify("中",Current());});
        const string settings=@"HKEY_CURRENT_USER\Software\CaretHint";
        Listen(!object.Equals(Registry.GetValue(settings,"ClickHint",1),0));
        var clicks=menu.Items.Add("点入输入框时提示") as ToolStripMenuItem;
        clicks.Checked=enabled;
        clicks.Click+=delegate{Listen(!enabled);clicks.Checked=enabled;
            try{Registry.SetValue(settings,"ClickHint",enabled?1:0);}
            catch(Exception){MessageBox.Show("本次设置已生效，但无法保存到下次启动。","光标提示");}
        };
        LoadStart();
        calibrate.Tick+=delegate{SaveStart();};
        menu.Items.Add("校准微信输入起点（5 秒后取点）",null,delegate{
            calibrate.Stop();calibrate.Start();
            tray.ShowBalloonTip(4500,"校准微信输入起点","请将鼠标停在微信输入框第一行光标的中点，5 秒后自动保存。",ToolTipIcon.Info);
        });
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
        using(tray=new NotifyIcon{Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath),Text="光标提示 1.3.3 · 右键打开菜单",ContextMenuStrip=menu,Visible=true}){
            tray.DoubleClick+=delegate{Notify("中",Current());};
            caps=Caps();Sample();poll.Start();Application.Run();
            Listen(false);poll.Stop();deadline.Stop();Clear();tray.Visible=false;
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
