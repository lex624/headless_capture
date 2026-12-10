using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.IO.Pipes;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Automation;
using System.Collections.Generic;

public class CaptureSchedule {
    public bool Active { get; private set; }
    public DateTime NextAt { get; private set; }
    public DateTime EndAt { get; private set; }
    int interval;
    public void Start(DateTime now,int seconds,int durationSeconds) {
        if(seconds<5)throw new ArgumentOutOfRangeException("seconds");
        interval=seconds;NextAt=now;EndAt=durationSeconds==0?DateTime.MaxValue:now.AddSeconds(durationSeconds);Active=true;
    }
    public void Stop() {Active=false;}
    public bool Poll(DateTime now,bool busy) {
        if(!Active)return false;
        if(now>=EndAt) {Stop();return false;}
        if(now<NextAt)return false;
        NextAt=now.AddSeconds(interval);
        return !busy;
    }
    public static string SelfTest() {
        var s=new CaptureSchedule();var t=new DateTime(2026,1,1);
        s.Start(t,5,12);
        if(!s.Poll(t,false)||s.Poll(t.AddSeconds(4),false)||!s.Poll(t.AddSeconds(5),false))throw new Exception("5 second cadence failed");
        if(s.Poll(t.AddSeconds(10),true)||s.Poll(t.AddSeconds(11),false))throw new Exception("Busy capture queued a backlog");
        if(s.Poll(t.AddSeconds(12),false)||s.Active)throw new Exception("Session timeout failed");
        s.Start(t,10,0);s.Stop();if(s.Poll(t.AddSeconds(30),false))throw new Exception("Stop failed");
        s.Start(t,10,0);if(!s.Poll(t,false)||s.Poll(t.AddSeconds(9),false)||!s.Poll(t.AddSeconds(10),false))throw new Exception("10 second cadence failed");
        return "PASS: 5s/10s cadence, busy-skip, timeout, stop, restart";
    }
}

class ScreenshotChat : Form {
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X,Y; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int n);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h,ref POINT p);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref POINT p);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int k);
    [StructLayout(LayoutKind.Sequential)] struct RECT {public int Left,Top,Right,Bottom;}
    delegate bool EnumWindowProc(IntPtr h,IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowProc callback,IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
    class CaptureSource {
        public string Name; public Screen Screen; public IntPtr Window;
        public override string ToString() {return Name;}
    }
    AutomationElement chatInput;
    CaptureSource selectedSource;
    Button refreshSources=new Button();
    void RefreshSources() {
        if(busy||schedule.Active)return;
        monitor.Items.Clear();screens=Screen.AllScreens;
        foreach(var s in screens)monitor.Items.Add(new CaptureSource {Name="Monitor: "+s.DeviceName+(s.Primary?" (primary)":" (second monitor)"),Screen=s});
        EnumWindows((h,l)=> {
            if(h==Handle||!IsWindowVisible(h))return true;
            var title=new StringBuilder(512);GetWindowText(h,title,512);
            if(title.Length>0)monitor.Items.Add(new CaptureSource {Name="Window: "+title,Window=h});
            return true;
        },IntPtr.Zero);
        monitor.SelectedIndex=0;for(int i=0;i<screens.Length;i++)if(!screens[i].Primary)monitor.SelectedIndex=i;
    }
    Bitmap CaptureBitmap() {
        if(selectedSource.Window==IntPtr.Zero) {
            bounds=selectedSource.Screen.Bounds;
            var b=new Bitmap(bounds.Width,bounds.Height);
            try {using(var g=Graphics.FromImage(b))g.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size);return b;}
            catch {b.Dispose();throw;}
        }
        IntPtr h=selectedSource.Window;
        if(!IsWindow(h)||IsIconic(h))throw new Exception("Keep the selected capture window open and not minimized.");
        RECT r;if(!GetWindowRect(h,out r)||r.Right<=r.Left||r.Bottom<=r.Top)throw new Exception("Capture window size is unavailable.");
        bounds=new Rectangle(r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top);
        var bitmap=new Bitmap(bounds.Width,bounds.Height);
        try {
            bool ok;
            using(var g=Graphics.FromImage(bitmap)) {
                IntPtr dc=g.GetHdc();try {ok=PrintWindow(h,dc,2);}finally {g.ReleaseHdc(dc);}
            }
            if(!ok)throw new Exception("This app does not support window capture. Select a monitor instead.");
            return bitmap;
        } catch {bitmap.Dispose();throw;}
    }
    string inputName,inputId;
    AutomationElement ResolveChatInput() {
        var root=AutomationElement.FromHandle(target);
        var edits=root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit));
        AutomationElement match=null;
        foreach(AutomationElement edit in edits) {
            var info=edit.Current;
            if(info.IsOffscreen||!info.IsKeyboardFocusable||info.AutomationId!=inputId||info.Name!=inputName)continue;
            if(info.HasKeyboardFocus)return edit;
            if(match!=null)throw new Exception("Multiple matching inputs. Select the chat message box again.");
            match=edit;
        }
        if(match==null)throw new Exception("Chat input unavailable. Select the editable message box again.");
        return match;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder text,int count);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,IntPtr pid);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a,uint b,bool attach);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    delegate IntPtr KeyboardProc(int n,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id,KeyboardProc proc,IntPtr module,uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int n,IntPtr w,IntPtr l);
    IntPtr hook; KeyboardProc keyboardProc; int shortcutDown; bool ctrlHeld,shiftHeld;
    void FocusChat() {
        uint current=GetCurrentThreadId(),fg=GetWindowThreadProcessId(GetForegroundWindow(),IntPtr.Zero),dest=GetWindowThreadProcessId(target,IntPtr.Zero);
        bool a=fg!=current&&AttachThreadInput(current,fg,true), b=dest!=current&&dest!=fg&&AttachThreadInput(current,dest,true);
        try { if(IsIconic(target))ShowWindow(target,9); BringWindowToTop(target); SetForegroundWindow(target); }
        finally { if(b)AttachThreadInput(current,dest,false);if(a)AttachThreadInput(current,fg,false); }
        Log("Focus target="+target+" foreground="+GetForegroundWindow());
    }
    IntPtr Keyboard(int n,IntPtr w,IntPtr l) {
        if(n>=0) {
            int vk=Marshal.ReadInt32(l),msg=w.ToInt32();bool down=msg==0x100||msg==0x104;
            if(vk==0x11||vk==0xA2||vk==0xA3)ctrlHeld=down;
            if(vk==0x10||vk==0xA0||vk==0xA1)shiftHeld=down;
        }
        if(n>=0) {
            int key=Marshal.ReadInt32(l);
            int msg=w.ToInt32();bool down=msg==0x100||msg==0x104;
            if((key==0x53||key==StartKey||key==StopKey)&&down&&((ctrlHeld&&shiftHeld)||(Held(0x11)&&Held(0x10)))) {
                if(shortcutDown==0) {shortcutDown=key;BeginInvoke((Action)(()=>Shortcut(key)));}
                return (IntPtr)1;
            }
            if(shortcutDown==key) {if(!down)shortcutDown=0;return (IntPtr)1;}
        }
        return CallNextHookEx(hook,n,w,l);
    }
    ComboBox monitor = new ComboBox();
    NumericUpDown delay = new NumericUpDown();
    NumericUpDown interval = new NumericUpDown(),duration = new NumericUpDown();
    ComboBox startKey = new ComboBox(),stopKey = new ComboBox();
    Button start = new Button(),stop = new Button();
    Label automaticStatus = new Label();
    NotifyIcon tray = new NotifyIcon();
    System.Windows.Forms.Timer automaticTimer = new System.Windows.Forms.Timer();
    CaptureSchedule schedule = new CaptureSchedule();
    int StartKey { get { return 0x70+Math.Max(0,startKey.SelectedIndex); } }
    int StopKey { get { return 0x70+Math.Max(0,stopKey.SelectedIndex); } }
    Button choose = new Button(),capture = new Button();
    const string RdpFormat = "ScreenshotToChat.CaptureId.v1";
    readonly ComboBox delivery = new ComboBox();
    bool RdpSender { get { return delivery.SelectedIndex == 1; } }
    bool RdpReceiver { get { return delivery.SelectedIndex == 2; } }
    bool SshSender { get { return delivery.SelectedIndex == 3; } }
    bool SshReceiver { get { return delivery.SelectedIndex == 4; } }
    bool IsSender { get { return RdpSender || SshSender; } }
    bool IsReceiver { get { return RdpReceiver || SshReceiver; } }
    readonly TextBox sshHost = new TextBox();
    Label sshHostLabel;
    NamedPipeServerStream sshPipe;
    CancellationTokenSource sshSend;
    const string SshMarker = "ScreenshotToChat.SshCaptureId.v1";

    void CloseSshReceiver() {
        var pipe=sshPipe;
        sshPipe=null;
        if(pipe!=null)pipe.Dispose();
    }
    async void ListenForSsh() {
        CloseSshReceiver();
        while(SshReceiver && IsWindow(target) && !IsDisposed) {
            NamedPipeServerStream pipe;
            try {pipe=SshTransfer.OpenReceiver();}
            catch(Exception ex) {Status("SSH receiver: "+ex.Message);return;}
            sshPipe=pipe;
            try {
                await pipe.WaitForConnectionAsync();
                using(var timeout=new System.Threading.Timer(o=>pipe.Dispose(),null,30000,Timeout.Infinite)) {
                    var bytes=await SshTransfer.ReadFrame(pipe);
                    if(sshPipe!=pipe || busy || !IsWindow(target))throw new IOException("Chat receiver is busy or unavailable.");
                    using(var png=new MemoryStream(bytes))
                    using(var image=new Bitmap(png))
                    using(var marker=new MemoryStream(Guid.NewGuid().ToByteArray())) {
                        var data=new DataObject();
                        png.Position=0;
                        data.SetData("PNG",false,png);
                        data.SetImage(image);
                        data.SetData(SshMarker,false,marker);
                        Clipboard.SetDataObject(data,true,5,100);
                        incomingId=new Guid(marker.ToArray());
                    }
                    busy=true;
                    source=GetForegroundWindow();
                    delivery.Enabled=choose.Enabled=false;
                    FocusChat();
                    Next("focus",300);
                    Log("Received SSH screenshot.");
                    pipe.WriteByte(1);
                    pipe.Flush();
                }
            } catch(Exception ex) {
                if(sshPipe!=pipe)return;
                if(busy && phase=="")Finish();
                Status("SSH receive failed: "+ex.Message);
            } finally {pipe.Dispose();}
            if(sshPipe!=pipe)return;
            sshPipe=null;
        }
    }

    async void SendOverSsh(byte[] png) {
        var cancellation=new CancellationTokenSource();
        sshSend=cancellation;
        phase="SSH transfer";
        try {
            await SshTransfer.Send(sshHost.Text.Trim(),png,cancellation.Token);
            if(!IsDisposed)Status("Screenshot accepted by the SSH receiver.");
        } catch(Exception ex) {
            if(!IsDisposed){schedule.Stop();Status(ex.Message);WindowState=FormWindowState.Normal;}
        } finally {
            sshSend=null;cancellation.Dispose();
            if(!IsDisposed)Finish();
        }
    }
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    uint clipboardSequence;
    Guid incomingId;
    readonly HashSet<Guid> received = new HashSet<Guid>();

    static Guid ReadCaptureId(string format=RdpFormat) {
        var stream = Clipboard.GetData(format) as MemoryStream;
        if (stream == null || stream.Length != 16) return Guid.Empty;
        return new Guid(stream.ToArray());
    }

    void PollReceiver() {
        if (!RdpReceiver || busy || !IsWindow(target)) return;
        uint sequence = GetClipboardSequenceNumber();
        if (sequence == clipboardSequence) return;
        try {
            Guid id = ReadCaptureId();
            if (id != Guid.Empty && Clipboard.ContainsImage() && !received.Contains(id)) {
                received.Add(id);
                incomingId = id;
                busy = true;
                source = GetForegroundWindow();
                delivery.Enabled = choose.Enabled = false;
                Log("Received RDP screenshot.");
                FocusChat();
                Next("focus", 300);
            }
            clipboardSequence = sequence;
        } catch (ExternalException) {
            // The clipboard can be locked briefly while RDP transfers ownership.
        } catch (Exception ex) {
            clipboardSequence = sequence;
            Finish();
            Status("RDP receive failed: " + ex.Message);
        }
    }

    CheckBox send = new CheckBox();
    Label targetLabel = new Label(), status = new Label();
    System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    System.Windows.Forms.Timer foregroundWatch = new System.Windows.Forms.Timer();
    IntPtr lastForeground;
    readonly Panel settingsPanel = new Panel { Dock = DockStyle.Fill };
    bool collapsed;
    bool restoreBarAfterCapture;
    Size expandedSize;

    const string AppTitle = "Screenshot to Chat";

    void UpdateWindowAppearance() {
        bool compact = collapsed || WindowState == FormWindowState.Minimized;
        Text = compact ? " " : AppTitle;
        Opacity = compact ? 0.70 : 1.0;
    }

    void SetCollapsed(bool compact) {
        if (collapsed == compact) return;
        collapsed = compact;
        UpdateWindowAppearance();
        if (compact) {
            expandedSize = Size;
            settingsPanel.Hide();
            using (var graphics = CreateGraphics()) {
                float scale = graphics.DpiX / 96f;
                Size = new Size((int)Math.Round(254 * scale), (int)Math.Round(41 * scale));
            }
        } else {
            var area = Screen.FromControl(this).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(Left, area.Right - expandedSize.Width));
            int y = Math.Max(area.Top, Math.Min(Top, area.Bottom - expandedSize.Height));
            Bounds = new Rectangle(new Point(x, y), expandedSize);
            settingsPanel.Show();
        }
    }

    void ShowControls() {
        Show();
        WindowState = FormWindowState.Normal;
        SetCollapsed(false);
        Activate();
    }

    Screen[] screens;
    IntPtr target,source,candidateTarget;
    string phase="";
    DateTime deadline;
    Rectangle bounds;
    bool busy,hotkey;
    string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ScreenshotToChat");
    void Log(string text) { Directory.CreateDirectory(folder); File.AppendAllText(Path.Combine(folder,"activity.log"),DateTime.Now.ToString("s")+" "+text+Environment.NewLine); }
    void Status(string text) { status.Text=text; Log(text); }
    Label Label(string text,int x,int y,int w,int h) { var l=new Label {Text=text}; l.SetBounds(x,y,w,h); settingsPanel.Controls.Add(l); return l; }
    ScreenshotChat(string mode,string host) {
        Text=AppTitle; ClientSize=new Size(560,704); Font=new Font("Segoe UI",10);
        FormBorderStyle=FormBorderStyle.FixedDialog; MaximizeBox=false; StartPosition=FormStartPosition.CenterScreen;
        Controls.Add(settingsPanel);
        Label("Capture a monitor or window. The pointer stays stationary.",20,18,410,28);
        var collapse = new Button { Text = "&Collapse", AccessibleDescription = "Double-click the title bar to expand the controls again." };
        collapse.SetBounds(442,12,98,32);
        settingsPanel.Controls.Add(collapse);
        collapse.Click += (s,e) => SetCollapsed(true);
        Label("Capture source",20,60,150,25); monitor.DropDownStyle=ComboBoxStyle.DropDownList; monitor.SetBounds(180,57,285,30); monitor.DropDownWidth=650;settingsPanel.Controls.Add(monitor);
        refreshSources.Text="Refresh";refreshSources.SetBounds(470,56,70,30);settingsPanel.Controls.Add(refreshSources);refreshSources.Click+=(s,e)=>RefreshSources();
        RefreshSources();
        Label("Capture delay (seconds)",20,101,160,25); delay.SetBounds(180,98,70,28); delay.Maximum=60; settingsPanel.Controls.Add(delay);
        send.Text="Paste and press Enter automatically"; send.Checked=true; send.SetBounds(20,139,520,28); settingsPanel.Controls.Add(send);
        choose.Text="Select chat message box"; choose.SetBounds(20,181,210,36); settingsPanel.Controls.Add(choose);
        targetLabel.Text="No chat selected"; targetLabel.SetBounds(242,183,298,40); settingsPanel.Controls.Add(targetLabel);
        capture.Text="Capture and send (Ctrl + Shift + S)"; capture.SetBounds(20,236,520,44); settingsPanel.Controls.Add(capture);
        Label("Automatic capture",20,300,520,25);
        Label("Interval (seconds)",20,336,160,25);interval.SetBounds(180,333,80,28);interval.Minimum=5;interval.Maximum=3600;interval.Value=10;settingsPanel.Controls.Add(interval);
        Label("Stop after (minutes)",285,336,160,25);duration.SetBounds(450,333,80,28);duration.Maximum=1440;settingsPanel.Controls.Add(duration);
        Label("0 minutes = run until stopped. No overlapping captures.",20,371,520,25);
        Label("Start: Ctrl + Shift +",20,408,150,25);startKey.SetBounds(180,405,80,28);startKey.DropDownStyle=ComboBoxStyle.DropDownList;settingsPanel.Controls.Add(startKey);
        Label("Stop: Ctrl + Shift +",285,408,160,25);stopKey.SetBounds(450,405,80,28);stopKey.DropDownStyle=ComboBoxStyle.DropDownList;settingsPanel.Controls.Add(stopKey);
        for(int i=1;i<=12;i++) {startKey.Items.Add("F"+i);stopKey.Items.Add("F"+i);}startKey.SelectedIndex=5;stopKey.SelectedIndex=6;
        startKey.SelectedIndexChanged+=(s,e)=>RegisterAutomaticKeys();stopKey.SelectedIndexChanged+=(s,e)=>RegisterAutomaticKeys();
        start.Text="Start automatic";start.SetBounds(20,450,250,36);settingsPanel.Controls.Add(start);start.Click+=(s,e)=>StartAutomatic();
        stop.Text="Stop automatic";stop.SetBounds(285,450,250,36);settingsPanel.Controls.Add(stop);stop.Click+=(s,e)=>StopAutomatic("Stopped by button");
        automaticStatus.SetBounds(20,497,520,25);automaticStatus.Text="Automatic: stopped";settingsPanel.Controls.Add(automaticStatus);
        status.SetBounds(20,536,520,70); settingsPanel.Controls.Add(status);
        Label("Delivery",20,610,140,30);
        delivery.DropDownStyle=ComboBoxStyle.DropDownList;
        delivery.SetBounds(180,606,360,32);
        delivery.Items.AddRange(new object[] {"Local chat", "RDP sender (capture on this PC)", "RDP receiver (chat on this PC)", "SSH sender (capture on this PC)", "SSH receiver (chat on this PC)"});
        settingsPanel.Controls.Add(delivery);
        sshHostLabel=Label("SSH destination",20,652,150,28);
        sshHost.SetBounds(180,648,360,30);
        sshHost.AccessibleName="SSH destination";
        sshHost.Text=host;settingsPanel.Controls.Add(sshHost);
        delivery.SelectedIndexChanged+=(s,e)=> {
            clipboardSequence=GetClipboardSequenceNumber();
            CloseSshReceiver();
            sshHost.Visible=sshHostLabel.Visible=SshSender;
            send.Enabled=!IsSender&&!IsReceiver;
            if(!send.Enabled)send.Checked=true;
            AutomaticControls(false);
            capture.Enabled=!IsReceiver;
            if(SshReceiver){target=IntPtr.Zero;targetLabel.Text="No chat selected";Status("Select the chat message box to listen over SSH.");}
            if(SshSender)Status("Enter the SSH destination and choose a capture source.");
            if(RdpReceiver)Status("Select the remote chat message box to receive screenshots.");
            if(RdpSender)Status("Ready to send captures through the RDP clipboard.");
        };
        delivery.SelectedIndex=mode=="--rdp-send"?1:mode=="--rdp-receive"?2:mode=="--ssh-send"?3:mode=="--ssh-receive"?4:0;
        choose.Click+=(s,e)=> { if(busy)return; busy=true; delivery.Enabled=choose.Enabled=capture.Enabled=false; phase="select"; deadline=DateTime.Now.AddSeconds(30); Status("Click inside this chat's message box within 30 seconds."); WindowState=FormWindowState.Minimized; timer.Start(); };
        capture.Click+=(s,e)=>BeginCapture();
        automaticTimer.Interval=100;automaticTimer.Tick+=(s,e)=> {
            bool wasActive=schedule.Active;
            PollReceiver();
            if(schedule.Poll(DateTime.UtcNow,busy))BeginCapture();
            if(wasActive&&!schedule.Active)StopAutomatic("Session timeout reached");
        };automaticTimer.Start();
        var menu=new ContextMenuStrip();menu.Items.Add("Show controls",null,(s,e)=> ShowControls());
        menu.Items.Add("Start automatic",null,(s,e)=>StartAutomatic());menu.Items.Add("Stop automatic",null,(s,e)=>StopAutomatic("Stopped from tray"));menu.Items.Add("Exit",null,(s,e)=>Close());
        tray.Icon=SystemIcons.Application;tray.Text="Screenshot to Chat - stopped";tray.ContextMenuStrip=menu;tray.Visible=true;
        tray.DoubleClick+=(s,e)=> ShowControls();
        timer.Interval=25; timer.Tick+=(s,e)=>Tick();
        Resize += (s, e) => UpdateWindowAppearance();
        Shown+=(s,e)=> { if(IsSender || IsReceiver)return; Status(hotkey?"Ready. Select the chat message box once, then use Ctrl+Shift+S.":"Ctrl+Shift+S is unavailable. Close conflicting apps or use the button."); };
        foregroundWatch.Interval=100;
        foregroundWatch.Tick+=(s,e)=> {
            IntPtr foreground=GetForegroundWindow();
            if(foreground!=lastForeground) {
                lastForeground=foreground;
                if(hook!=IntPtr.Zero)UnhookWindowsHookEx(hook);
                hook=SetWindowsHookEx(13,keyboardProc,GetModuleHandle(null),0);
            }
        };
        foregroundWatch.Start();RegisterAutomaticKeys();
        FormClosed+=(s,e)=>{CloseSshReceiver();if(sshSend!=null)sshSend.Cancel();schedule.Stop();timer.Dispose();foregroundWatch.Dispose();automaticTimer.Dispose();tray.Visible=false;tray.Dispose();};
    }
    void RegisterAutomaticKeys() {
        if(!IsHandleCreated)return;
        UnregisterHotKey(Handle,2);UnregisterHotKey(Handle,3);
        if(StartKey==StopKey) {Status("Choose different start and stop keys.");return;}
        bool a=RegisterHotKey(Handle,2,0x4006,(uint)StartKey),b=RegisterHotKey(Handle,3,0x4006,(uint)StopKey);
        if(!a||!b)Status("An automatic shortcut is in use. Choose other keys or use the buttons/tray.");
    }
    void Shortcut(int key) {if(key==StopKey)StopAutomatic("Stopped by shortcut");else if(key==StartKey)StartAutomatic();else if(key==0x53)BeginCapture();}
    void AutomaticControls(bool active) {
        interval.Enabled=duration.Enabled=startKey.Enabled=stopKey.Enabled=!active;
        delivery.Enabled=!active&&!busy;
        start.Enabled=!active&&!IsReceiver;choose.Enabled=!active&&!busy&&!IsSender;
        automaticStatus.Text=active?"Automatic: running every "+interval.Value+" seconds":"Automatic: stopped";
        tray.Text=active?"Screenshot to Chat - RUNNING":"Screenshot to Chat - stopped";
        monitor.Enabled=refreshSources.Enabled=!active&&!busy&&!IsReceiver;
    }
    void StartAutomatic() {
        if(schedule.Active||IsReceiver)return;
        if(busy) {Status("Wait for the current capture to finish before starting automatic mode.");return;}
        if(StartKey==StopKey) {Status("Choose different start and stop keys.");return;}
        if(!IsSender&&send.Checked&&!IsWindow(target)) {Status("Select the chat message box before starting automatic capture.");return;}
        schedule.Start(DateTime.UtcNow,(int)interval.Value,(int)duration.Value*60);AutomaticControls(true);
        Status("Automatic capture started. Stop with Ctrl+Shift+"+stopKey.Text+" or the tray menu.");if(!collapsed)WindowState=FormWindowState.Minimized;
    }
    void StopAutomatic(string reason) {
        schedule.Stop();
        bool pending=busy&&phase!="select";
        if(sshSend!=null){sshSend.Cancel();return;}
        if(pending) {Finish();RestoreActivity();}
        AutomaticControls(false);Status(reason+(pending?". Pending capture/send cancelled; any pasted image remains in the composer.":"."));
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); hotkey=RegisterHotKey(Handle,1,0x4006,0x53);RegisterAutomaticKeys(); keyboardProc=Keyboard; hook=SetWindowsHookEx(13,keyboardProc,GetModuleHandle(null),0); hotkey=hotkey||hook!=IntPtr.Zero; }
    protected override void OnHandleDestroyed(EventArgs e) { UnregisterHotKey(Handle,1);UnregisterHotKey(Handle,2);UnregisterHotKey(Handle,3); if(hook!=IntPtr.Zero)UnhookWindowsHookEx(hook); base.OnHandleDestroyed(e); }
    protected override void WndProc(ref Message m) {
        const int WM_NCLBUTTONDBLCLK = 0x00A3, HTCAPTION = 2;
        if(m.Msg == WM_NCLBUTTONDBLCLK && m.WParam == (IntPtr)HTCAPTION) {
            SetCollapsed(!collapsed);
            return;
        }
        if(m.Msg==0x312) {int id=m.WParam.ToInt32();if(id==1)BeginCapture();else if(id==2)StartAutomatic();else if(id==3)StopAutomatic("Stopped by shortcut");} base.WndProc(ref m); }
    bool Held(int key) { return (GetAsyncKeyState(key)&0x8000)!=0; }
    void Finish() {
        timer.Stop();phase="";busy=false;incomingId=Guid.Empty;
        if(restoreBarAfterCapture && collapsed && WindowState==FormWindowState.Minimized)
            ShowWindow(Handle, 4); // SW_SHOWNOACTIVATE keeps focus in the source app.
        restoreBarAfterCapture=false;
        AutomaticControls(schedule.Active);capture.Enabled=!IsReceiver;
    }
    void Next(string name,int milliseconds) {phase=name;deadline=DateTime.Now.AddMilliseconds(milliseconds);timer.Start();}
    void BeginCapture() {
        if(busy||IsReceiver)return;
        if(!IsSender&&send.Checked&&!IsWindow(target)) {if(schedule.Active)StopAutomatic("Chat closed; automatic capture stopped");else Status("Select the chat message box first.");return;}
        if(monitor.SelectedItem==null) {Status("Choose a capture source first.");return;}
        source=GetForegroundWindow();selectedSource=(CaptureSource)monitor.SelectedItem;
        busy=true;delivery.Enabled=choose.Enabled=capture.Enabled=false;
        monitor.Enabled=refreshSources.Enabled=false;
        restoreBarAfterCapture=collapsed && WindowState==FormWindowState.Normal;
        Log("Capture requested: "+selectedSource.Name);
        WindowState=FormWindowState.Minimized; Next("capture",350+(int)delay.Value*1000);
    }
    void RestoreActivity() {
        if(source!=Handle&&source!=target&&IsWindow(source))SetForegroundWindow(source);
    }
    void Tick() {
        try {
            if(phase=="select") {
                IntPtr h=GetForegroundWindow();
                if(h!=Handle&&h!=IntPtr.Zero&&(GetAsyncKeyState(1)&0x8001)!=0) {
                    candidateTarget=h;Next("rememberInput",300);return;

                }
            }
            if(DateTime.Now<deadline)return;
            if(Held(0x10)||Held(0x11)||Held(0x12))return;
            timer.Stop();
            if(phase=="select")throw new Exception("No message box clicked. Try Select chat message box again.");
            if(phase=="rememberInput") {
                if(GetForegroundWindow()!=candidateTarget)throw new Exception("Keep the chat message box selected until selection completes.");
                var input=AutomationElement.FocusedElement;
                if(input==null||input.Current.ControlType!=ControlType.Edit||
                   input.Current.ProcessId!=AutomationElement.FromHandle(candidateTarget).Current.ProcessId)
                    throw new Exception("Click inside the editable chat message box and select it again.");
                clipboardSequence=GetClipboardSequenceNumber();
                inputName=input.Current.Name;inputId=input.Current.AutomationId;target=candidateTarget;
                Log("Chat input selected: "+input.Current.ControlType.ProgrammaticName);
                var title=new StringBuilder(512);GetWindowText(target,title,512);targetLabel.Text=title.ToString();
                if(SshReceiver)ListenForSsh();
                Status(SshReceiver?"Message box selected. Listening for SSH screenshots.":RdpReceiver?"Message box selected. Listening for screenshots from the RDP sender.":"Message box selected. Use Ctrl+Shift+S from your activity.");Finish();WindowState=FormWindowState.Normal;return;
            }
            if(phase=="capture") {
                using(var bitmap=CaptureBitmap()) {
                    using(var png=new MemoryStream()) {
                        bitmap.Save(png,ImageFormat.Png); png.Position=0;
                        if(SshSender){SendOverSsh(png.ToArray());return;}
                        var data=new DataObject();data.SetData("PNG",false,png);data.SetImage(bitmap);
                        using(var marker=new MemoryStream(Guid.NewGuid().ToByteArray())) {
                            if(RdpSender)data.SetData(RdpFormat,false,marker);
                            Clipboard.SetDataObject(data,true,5,100);
                        }
                    }
                }
                Log("Clipboard image ready: "+bounds.Width+"x"+bounds.Height);
                if(RdpSender) {Status("Screenshot copied for the RDP receiver.");Finish();return;}
                if(!send.Checked) {Status("Screenshot copied. Paste with Ctrl+V.");Finish();if(!schedule.Active)WindowState=FormWindowState.Normal;return;}
                if(!IsWindow(target))throw new Exception("Chat closed. Screenshot is in clipboard.");
                if(IsIconic(target))ShowWindow(target,9);
                FocusChat();Next("focus",300);return;
            }
            if(GetForegroundWindow()!=target)throw new Exception("Chat could not be focused. Screenshot is in clipboard; paste manually.");
            if(phase=="focus") {
                chatInput=ResolveChatInput();
                Log("Focusing chat input: "+chatInput.Current.ControlType.ProgrammaticName);if(!ResolveChatInput().Current.HasKeyboardFocus)chatInput.SetFocus();
                Next("paste",200);return;
            }
            if(phase=="paste") {
                if(IsReceiver && (ReadCaptureId(SshReceiver?SshMarker:RdpFormat)!=incomingId || !Clipboard.ContainsImage()))
                    throw new Exception("Clipboard changed before the screenshot could be pasted.");
                if(!ResolveChatInput().Current.HasKeyboardFocus)throw new Exception("Chat input could not be focused without a mouse click. Select the editable message box again.");
                SendKeys.SendWait("^v");Log("Paste sent to chat composer (no pointer movement)");Next("send",2500);return;
            }
            if(phase=="send") {if(!ResolveChatInput().Current.HasKeyboardFocus)throw new Exception("Chat input lost focus before sending.");SendKeys.SendWait("{ENTER}");Log("Enter sent to chat");Next("restore",300);return;}
            if(phase=="restore") {RestoreActivity();Status("Capture pasted and Enter pressed. Activity focus restored.");Finish();}
        } catch(Exception ex) {schedule.Stop();AutomaticControls(false);Status("Failed during "+phase+": "+(String.IsNullOrWhiteSpace(ex.Message)?ex.GetType().Name:ex.Message));Finish();WindowState=FormWindowState.Normal;}
    }
    [STAThread] static void Main(string[] args) {
        bool created;
        using(var mutex=new Mutex(true,"Local\\ScreenshotToChat.SingleInstance",out created)) {
            if(!created)return;
            SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ScreenshotChat(args.Length>0?args[0]:"",args.Length>1?args[1]:""));
        }
    }
}
