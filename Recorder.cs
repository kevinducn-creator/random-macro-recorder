using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ActionRecorder {
public class Step {
    public bool Enabled { get; set; }
    public string Kind { get; set; }
    public double DelayMs { get; set; }
    public int Key { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Data { get; set; }
    public bool Extended { get; set; }
    public string Note { get; set; }
    public Step() { Enabled=true; Kind="等待"; Note=""; }
    public Step Copy() { return (Step)MemberwiseClone(); }
}
public class Script {
    public int Version { get; set; }
    public List<Step> Steps { get; set; }
    public Settings Options { get; set; }
    public Script() { Version=1; Steps=new List<Step>(); Options=new Settings(); }
}
public class Settings {
    public bool Randomize {get;set;}
    public decimal Percent {get;set;}
    public decimal Speed {get;set;}
    public decimal Loops {get;set;}
    public decimal Gap {get;set;}
    public bool Forever {get;set;}
    public bool Mouse {get;set;}
    public bool Keyboard {get;set;}
    public bool Moves {get;set;}
    public int RecordKey {get;set;}
    public int PlayKey {get;set;}
    public int StopKey {get;set;}
    public int CaptureKey {get;set;}
    public Settings() { Percent=10; Speed=1; Loops=1; Mouse=true; Keyboard=true; Moves=true; RecordKey=119; PlayKey=117; StopKey=121; CaptureKey=118; }
}
public static class Native {
    public delegate IntPtr Hook(int n, IntPtr w, IntPtr l);
    [DllImport("user32.dll",SetLastError=true)] public static extern IntPtr SetWindowsHookEx(int id, Hook cb, IntPtr module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h,int n,IntPtr w,IntPtr l);
    [DllImport("kernel32.dll",CharSet=CharSet.Auto)] public static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll",SetLastError=true)] public static extern uint SendInput(uint count, INPUT[] input,int size);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code,uint type);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x,y; }
    [StructLayout(LayoutKind.Sequential)] public struct MS { public POINT pt; public uint data,flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KB { public uint vk,scan,flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MI { public int dx,dy; public uint mouseData,flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KI { public ushort vk,scan; public uint flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] public struct UNION { [FieldOffset(0)] public MI mi; [FieldOffset(0)] public KI ki; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public UNION u; }
    public static void Send(INPUT item) {
        if(SendInput(1,new[]{item},Marshal.SizeOf(typeof(INPUT)))!=1) throw new InvalidOperationException("Windows 拒绝发送输入。若目标以管理员身份运行，请以相同权限运行本程序。");
    }
    public static void Key(int key,bool up,bool extended) {
        INPUT i=new INPUT(); i.type=1; i.u.ki.vk=(ushort)key;
        i.u.ki.scan=(ushort)MapVirtualKey((uint)key,0); i.u.ki.flags=(up?2u:0u)|(extended?1u:0u); Send(i);
    }
    public static void Mouse(uint flag,int data) { INPUT i=new INPUT(); i.u.mi.flags=flag; i.u.mi.mouseData=unchecked((uint)data); Send(i); }
    public static void Move(int x,int y) {
        Rectangle r=SystemInformation.VirtualScreen; INPUT i=new INPUT();
        i.u.mi.dx=(int)Math.Round((x-r.Left)*65535.0/Math.Max(1,r.Width-1));
        i.u.mi.dy=(int)Math.Round((y-r.Top)*65535.0/Math.Max(1,r.Height-1));
        i.u.mi.flags=0x8000|0x4000|1; Send(i);
    }
}
public sealed class Recorder : IDisposable {
    IntPtr kh,mh; Native.Hook kcb,mcb;
    Stopwatch clock=new Stopwatch(); double last,lastMove;
    public readonly List<Step> Steps=new List<Step>();
    public HashSet<int> Reserved=new HashSet<int>();
    public bool MouseEnabled,KeyboardEnabled,MovesEnabled;
    internal bool CaptureInjected;
    public Recorder() { kcb=KeyboardHook; mcb=MouseHook; }
    public void Start() {
        Steps.Clear(); last=0; lastMove=-20; clock.Restart();
        IntPtr module=Native.GetModuleHandle(null);
        if(KeyboardEnabled) kh=Native.SetWindowsHookEx(13,kcb,module,0);
        if(MouseEnabled) mh=Native.SetWindowsHookEx(14,mcb,module,0);
        if((KeyboardEnabled && kh==IntPtr.Zero)||(MouseEnabled && mh==IntPtr.Zero)) { Dispose(); throw new InvalidOperationException("无法启动录制钩子。"); }
    }
    void Add(Step s) { double now=clock.Elapsed.TotalMilliseconds; s.DelayMs=Math.Round(now-last,3); last=now; Steps.Add(s); }
    IntPtr KeyboardHook(int n,IntPtr w,IntPtr l) {
        if(n>=0) {
            Native.KB k=(Native.KB)Marshal.PtrToStructure(l,typeof(Native.KB));
            if(((k.flags&0x10)==0 || CaptureInjected) && !Reserved.Contains((int)k.vk)) {
                int msg=w.ToInt32();
                if(msg==0x100||msg==0x104||msg==0x101||msg==0x105)
                    Add(new Step {Kind=(msg==0x100||msg==0x104)?"按键按下":"按键松开",Key=(int)k.vk,Extended=(k.flags&1)!=0});
            }
        }
        return Native.CallNextHookEx(kh,n,w,l);
    }
    IntPtr MouseHook(int n,IntPtr w,IntPtr l) {
        if(n>=0) {
            Native.MS m=(Native.MS)Marshal.PtrToStructure(l,typeof(Native.MS));
            if((m.flags&1)==0 || CaptureInjected) {
                string kind=null; int data=0;
                switch(w.ToInt32()) {
                    case 0x200: if(MovesEnabled && clock.Elapsed.TotalMilliseconds-lastMove>=15) {kind="鼠标移动";lastMove=clock.Elapsed.TotalMilliseconds;} break;
                    case 0x201:kind="左键按下";break; case 0x202:kind="左键松开";break;
                    case 0x204:kind="右键按下";break; case 0x205:kind="右键松开";break;
                    case 0x207:kind="中键按下";break; case 0x208:kind="中键松开";break;
                    case 0x20A:kind="滚轮";data=(short)(m.data>>16);break;
                    case 0x20E:kind="水平滚轮";data=(short)(m.data>>16);break;
                    case 0x20B:kind="侧键按下";data=(int)(m.data>>16);break;
                    case 0x20C:kind="侧键松开";data=(int)(m.data>>16);break;
                }
                if(kind!=null) Add(new Step{Kind=kind,X=m.pt.x,Y=m.pt.y,Data=data});
            }
        }
        return Native.CallNextHookEx(mh,n,w,l);
    }
    public void Stop() { if(clock.IsRunning && Steps.Count>0) Add(new Step{Kind="等待",Note="录制结束前的等待"}); Dispose(); }
    public void Dispose() { if(kh!=IntPtr.Zero) Native.UnhookWindowsHookEx(kh); if(mh!=IntPtr.Zero) Native.UnhookWindowsHookEx(mh); kh=mh=IntPtr.Zero;clock.Stop(); }
}
public sealed class Player {
    public static readonly string[] Kinds={"等待","按键点击","按键按下","按键松开","鼠标移动","左键点击","右键点击","中键点击","左键双击","右键双击","中键双击","左键按下","左键松开","右键按下","右键松开","中键按下","中键松开","滚轮","水平滚轮","侧键按下","侧键松开","备注"};
    readonly Dictionary<int,bool> keys=new Dictionary<int,bool>(); readonly HashSet<string> buttons=new HashSet<string>();
    readonly Random rng=new Random();
    public static double Delay(double baseline,double speed,bool random,double percent,double sample) { return baseline/speed*(random?1+(sample*2-1)*percent/100:1); }
    public static void Validate(IEnumerable<Step> steps) {
        foreach(Step s in steps) {
            if(!Kinds.Contains(s.Kind)) throw new InvalidDataException("未知动作："+s.Kind);
            if(double.IsNaN(s.DelayMs)||double.IsInfinity(s.DelayMs)||s.DelayMs<0||s.DelayMs>86400000) throw new InvalidDataException("每步等待应在 0～86400000 毫秒之间。");
            if(s.Kind.StartsWith("按键")&&(s.Key<1||s.Key>254)) throw new InvalidDataException("按键虚拟键值必须为 1～254。");
            if(s.Kind.StartsWith("侧键")&&s.Data!=1&&s.Data!=2) throw new InvalidDataException("侧键参数只能是 1 或 2。");
        }
    }
    static void Wait(double ms,CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        // Cancellable chunks also support very slow playback of long waits.
        while(ms>0) { int chunk=(int)Math.Min(1000,Math.Ceiling(ms)); if(ct.WaitHandle.WaitOne(chunk)) ct.ThrowIfCancellationRequested(); ms-=chunk; }
    }
    public void Run(List<Step> steps,Settings opt,CancellationToken ct,Action<int,int,double> progress) {
        Validate(steps);
        try {
            for(int loop=1;opt.Forever||loop<=opt.Loops;loop++) {
                for(int j=0;j<steps.Count;j++) {
                    ct.ThrowIfCancellationRequested(); Step s=steps[j]; if(!s.Enabled)continue;
                    double delay=Delay(s.DelayMs,(double)opt.Speed,opt.Randomize,(double)opt.Percent,rng.NextDouble());
                    progress(loop,j+1,delay); Wait(delay,ct); Execute(s,ct);
                }
                Release();
                if(opt.Forever||loop<opt.Loops) Wait(Delay((double)opt.Gap*1000,(double)opt.Speed,opt.Randomize,(double)opt.Percent,rng.NextDouble()),ct);
            }
        } finally { Release(); }
    }
    public void Execute(Step s,CancellationToken ct) {
        string k=s.Kind;
        if(k=="等待"||k=="备注")return;
        if(k.StartsWith("按键")) {
            if(k=="按键松开") {Native.Key(s.Key,true,s.Extended);keys.Remove(s.Key);}
            else {Native.Key(s.Key,false,s.Extended);keys[s.Key]=s.Extended; if(k=="按键点击") {Wait(30,ct);Native.Key(s.Key,true,s.Extended);keys.Remove(s.Key);}}
            return;
        }
        // Every recorded mouse event carries its position, including when move recording is disabled.
        Native.Move(s.X,s.Y);
        if(k=="鼠标移动")return;
        if(k=="滚轮"||k=="水平滚轮") {Native.Mouse(k=="滚轮"?0x800u:0x1000u,s.Data);return;}
        string b=k.Substring(0,2);uint down=b=="左键"?2u:b=="右键"?8u:b=="中键"?32u:128u;
        uint up=down*2; int data=b=="侧键"?s.Data:0; string tag=b+":"+data;
        if(k.EndsWith("松开")) {Native.Mouse(up,data);buttons.Remove(tag);return;}
        int count=k.EndsWith("双击")?2:1;
        for(int n=0;n<count;n++) {
            Native.Mouse(down,data);buttons.Add(tag);
            if(!k.EndsWith("按下")) {Wait(30,ct);Native.Mouse(up,data);buttons.Remove(tag);if(n+1<count)Wait(60,ct);}
        }
    }
    void Release() {
        foreach(var p in keys.ToArray()) {try{Native.Key(p.Key,true,p.Value);}catch{} } keys.Clear();
        foreach(string s in buttons.ToArray()) {string[] parts=s.Split(':');uint up=parts[0]=="左键"?4u:parts[0]=="右键"?16u:parts[0]=="中键"?64u:256u;try{Native.Mouse(up,int.Parse(parts[1]));}catch{} } buttons.Clear();
    }
}
public class MainForm : Form {
    readonly BindingList<Step> steps=new BindingList<Step>();
    DataGridView grid=new DataGridView(); Label status=new Label(),summary=new Label(),hint=new Label();
    CheckBox random=new CheckBox(),forever=new CheckBox(),mouse=new CheckBox(),keyboard=new CheckBox(),moves=new CheckBox(),insert=new CheckBox(),autoCapture=new CheckBox(),extraDelay=new CheckBox(),scheduled=new CheckBox();
    NumericUpDown percent=Num(0,100,10,1),speed=Num(.01m,100,1,2),loops=Num(1,1000000,1,0),gap=Num(0,86400,0,2),delay=Num(0,86400000,500,3),key=Num(1,254,65,0),posX=Num(-100000,100000,0,0),posY=Num(-100000,100000,0,0),data=Num(-100000,100000,120,0),extra=Num(0,3600,.2m,3);
    ComboBox kind=new ComboBox(),recordHot=new ComboBox(),playHot=new ComboBox(),stopHot=new ComboBox(),captureHot=new ComboBox(); TextBox note=new TextBox();
    DateTimePicker startAt=new DateTimePicker(),stopAt=new DateTimePicker();
    FlowLayoutPanel settings,editor,toolbar; Button recordButton,playButton;
    Recorder recorder; CancellationTokenSource cancel; bool dirty,loading,closing; string currentFile; int recordStart;
    readonly string root=AppDomain.CurrentDomain.BaseDirectory;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
    int progressLoop,progressStep; double progressDelay; bool scheduledRunning;
    public MainForm() {
        Text="鼠标键盘录制器 · 随机时间版"; Size=new Size(1200,850);MinimumSize=new Size(1020,720);StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Microsoft YaHei UI",9);BackColor=Color.FromArgb(244,247,250);
        Build(); loading=true; LoadOptions();loading=false; ApplyHotkeys();
        steps.ListChanged+=(s,e)=>{if(!loading)dirty=true;UpdateSummary();};
        FormClosing+=OnClose; timer.Interval=150;timer.Tick+=Tick;timer.Start();
    }
    static NumericUpDown Num(decimal min,decimal max,decimal val,int digits) { return new NumericUpDown{Minimum=min,Maximum=max,Value=val,DecimalPlaces=digits,Width=85,ThousandsSeparator=true}; }
    static Label L(string t) {return new Label{Text=t,AutoSize=true,Margin=new Padding(7,7,3,3)};}
    static void Check(CheckBox c,string t,bool value) {c.Text=t;c.AutoSize=true;c.Checked=value;c.Margin=new Padding(8,6,5,3);}
    Button B(string t,EventHandler click) {Button b=new Button{Text=t,AutoSize=true,Height=31,FlatStyle=FlatStyle.Flat,BackColor=Color.White,Margin=new Padding(4)};b.Click+=click;return b;}
    FlowLayoutPanel Row(params Control[] cs) {var p=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Dock=DockStyle.Top,Padding=new Padding(3)};p.Controls.AddRange(cs);return p;}
    void Build() {
        TableLayoutPanel layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=7,Padding=new Padding(14)};
        for(int i=0;i<7;i++)layout.RowStyles.Add(new RowStyle(i==5?SizeType.Percent:SizeType.AutoSize,i==5?100:0));Controls.Add(layout);
        var heading=Row(new Label{Text="操作录制 / 随机回放",Font=new Font(Font.FontFamily,18,FontStyle.Bold),AutoSize=true,ForeColor=Color.FromArgb(20,65,90)},L("本地运行 · 脚本保存在电脑上"));layout.Controls.Add(heading,0,0);
        toolbar=Row();
        toolbar.Controls.AddRange(new Control[]{B("新建",(s,e)=>NewScript()),B("打开脚本",(s,e)=>OpenScript()),B("保存",(s,e)=>SaveScript(false)),B("另存为",(s,e)=>SaveScript(true))});
        recordButton=B("开始录制",(s,e)=>ToggleRecord());playButton=B("开始回放",(s,e)=>TogglePlay());
        toolbar.Controls.AddRange(new Control[]{recordButton,playButton,B("停止",(s,e)=>StopAll()),B("使用说明",(s,e)=>ShowHelp())});layout.Controls.Add(toolbar,0,1);
        settings=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,BackColor=Color.White,Padding=new Padding(5)};
        Check(random,"随机时间 ±",false);Check(forever,"无限循环",false);Check(mouse,"录制鼠标",true);Check(keyboard,"录制键盘",true);Check(moves,"包含移动轨迹",true);
        settings.Controls.Add(Row(random,percent,L("%"),L("速度 ×"),speed,L("次数"),loops,forever,L("轮间等待(秒)"),gap));
        hint.Text="10% 示例：1000 ms → 900～1100 ms；每一步、每一轮独立随机，原始脚本不变。";hint.AutoSize=true;hint.ForeColor=Color.FromArgb(15,115,110);hint.Margin=new Padding(10,3,0,5);settings.Controls.Add(hint);
        foreach(ComboBox c in new[]{recordHot,playHot,stopHot,captureHot}) {c.DropDownStyle=ComboBoxStyle.DropDownList;c.Width=62;for(int i=1;i<=12;i++)c.Items.Add("F"+i);}
        settings.Controls.Add(Row(mouse,keyboard,moves,L("录制"),recordHot,L("回放"),playHot,L("停止"),stopHot,L("取坐标"),captureHot,B("应用热键",(s,e)=>ApplyHotkeys())));
        Check(scheduled,"启用定时",false);foreach(var d in new[]{startAt,stopAt}) {d.Format=DateTimePickerFormat.Custom;d.CustomFormat="yyyy-MM-dd HH:mm:ss";d.Width=225;}
        startAt.Value=DateTime.Now.AddMinutes(5);stopAt.Value=DateTime.Now.AddMinutes(6);
        scheduled.CheckedChanged+=(s,e)=>{if(scheduled.Checked && stopAt.Value<=startAt.Value) {scheduled.Checked=false;MessageBox.Show("停止时间须晚于启动时间。");} scheduledRunning=false;};
        settings.Controls.Add(Row(scheduled,L("开始"),startAt,L("停止"),stopAt,L("到停止时间立即中断")));layout.Controls.Add(settings,0,2);
        editor=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(3)};
        kind.Items.AddRange(Player.Kinds);kind.DropDownStyle=ComboBoxStyle.DropDownList;kind.SelectedIndex=0;kind.Width=110;note.Width=180;
        Check(insert,"插入选中行上方",false);Check(extraDelay,"手动动作后追加等待(秒)",false);Check(autoCapture,"取坐标时添加移动",false);
        editor.Controls.Add(Row(L("动作"),kind,L("前等待(ms)"),delay,L("键值"),key,L("X"),posX,L("Y"),posY,L("滚轮/侧键参数"),data));
        editor.Controls.Add(Row(L("备注"),note,B("添加动作",(s,e)=>AddStep()),B("从选中行读取",(s,e)=>ReadStep()),B("替换选中行",(s,e)=>ReplaceStep()),insert));
        editor.Controls.Add(Row(extraDelay,extra,autoCapture,L("按键值：A=65，S=83，D=68；滚轮：向上120 / 向下-120")));layout.Controls.Add(editor,0,3);
        layout.Controls.Add(Row(B("删除选中",(s,e)=>DeleteSelected()),B("上移",(s,e)=>MoveSelected(-1)),B("下移",(s,e)=>MoveSelected(1)),B("复制选中",(s,e)=>Duplicate()),B("清空",(s,e)=>ClearSteps()),B("示例 A / S / D",(s,e)=>Example()),summary),0,4);
        grid.Dock=DockStyle.Fill;grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;grid.AutoGenerateColumns=false;grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.MultiSelect=true;grid.RowHeadersWidth=55;grid.RowTemplate.Height=28;grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
        grid.Columns.Add(new DataGridViewCheckBoxColumn{HeaderText="启用",DataPropertyName="Enabled",FillWeight=45});
        grid.Columns.Add(new DataGridViewComboBoxColumn{HeaderText="动作",DataPropertyName="Kind",DataSource=Player.Kinds,FillWeight=100});
        Col("前等待(ms)","DelayMs",90);Col("键值","Key",50);Col("X","X",55);Col("Y","Y",55);Col("参数","Data",55);
        grid.Columns.Add(new DataGridViewCheckBoxColumn{HeaderText="扩展键",DataPropertyName="Extended",FillWeight=50});Col("备注","Note",180);
        grid.DataSource=steps;grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(245,249,252);grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(224,236,244);grid.ColumnHeadersHeight=34;
        grid.RowPostPaint+=(s,e)=>{TextRenderer.DrawText(e.Graphics,(e.RowIndex+1).ToString(),Font,new Rectangle(e.RowBounds.Left,e.RowBounds.Top,48,e.RowBounds.Height),Color.Gray,TextFormatFlags.Right|TextFormatFlags.VerticalCenter);};
        grid.DataError+=(s,e)=>{e.ThrowException=false;status.Text="输入无效：时间、坐标、键值和参数须填数字。";};
        grid.CellValueChanged+=(s,e)=>{if(!loading)dirty=true;UpdateSummary();};
        grid.CurrentCellDirtyStateChanged+=(s,e)=>{if(grid.IsCurrentCellDirty&&grid.CurrentCell is DataGridViewCheckBoxCell)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
        grid.CellValidating+=(s,e)=> {string p=grid.Columns[e.ColumnIndex].DataPropertyName;double d;int n;if(p=="DelayMs"&&(!double.TryParse(Convert.ToString(e.FormattedValue),out d)||double.IsNaN(d)||double.IsInfinity(d)||d<0||d>86400000)) {e.Cancel=true;status.Text="等待范围：0～86400000 毫秒。";} else if(new[]{"Key","X","Y","Data"}.Contains(p)&&!int.TryParse(Convert.ToString(e.FormattedValue),out n)){e.Cancel=true;status.Text="此列须输入整数。";}};
        layout.Controls.Add(grid,0,5);status.AutoSize=true;status.Padding=new Padding(5,10,0,2);status.Text="就绪。录制会最小化窗口；使用录制热键结束。";layout.Controls.Add(status,0,6);
        percent.ValueChanged+=(s,e)=>UpdateHint();random.CheckedChanged+=(s,e)=>UpdateHint();UpdateSummary();
        foreach(NumericUpDown n in new[]{percent,speed,loops,gap})n.ValueChanged+=(s,e)=>{if(!loading)dirty=true;};
        foreach(CheckBox c in new[]{random,forever,mouse,keyboard,moves})c.CheckedChanged+=(s,e)=>{if(!loading)dirty=true;};
    }
    void Col(string title,string property,float weight) {grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=title,DataPropertyName=property,FillWeight=weight});}
    void UpdateHint() {hint.Text=string.Format("{0}% 示例：1000 ms → {1:0.##}～{2:0.##} ms；每一步、每轮重新随机，原始脚本不变。",percent.Value,1000*(1-percent.Value/100),1000*(1+percent.Value/100));}
    void UpdateSummary() {summary.AutoSize=true;summary.Margin=new Padding(12,10,0,0);summary.Text=string.Format("{0} 条 · 原始等待 {1:0.###} 秒",steps.Count,steps.Where(s=>s.Enabled).Sum(s=>s.DelayMs)/1000);}
    Settings Options() {return new Settings{Randomize=random.Checked,Percent=percent.Value,Speed=speed.Value,Loops=loops.Value,Gap=gap.Value,Forever=forever.Checked,Mouse=mouse.Checked,Keyboard=keyboard.Checked,Moves=moves.Checked,RecordKey=recordHot.SelectedIndex+112,PlayKey=playHot.SelectedIndex+112,StopKey=stopHot.SelectedIndex+112,CaptureKey=captureHot.SelectedIndex+112};}
    void SetOptions(Settings o) {
        random.Checked=o.Randomize;percent.Value=Math.Max(0,Math.Min(100,o.Percent));speed.Value=Math.Max(.01m,Math.Min(100,o.Speed));loops.Value=Math.Max(1,Math.Min(1000000,o.Loops));gap.Value=Math.Max(0,Math.Min(86400,o.Gap));forever.Checked=o.Forever;mouse.Checked=o.Mouse;keyboard.Checked=o.Keyboard;moves.Checked=o.Moves;
        recordHot.SelectedIndex=Math.Max(0,Math.Min(11,o.RecordKey-112));playHot.SelectedIndex=Math.Max(0,Math.Min(11,o.PlayKey-112));stopHot.SelectedIndex=Math.Max(0,Math.Min(11,o.StopKey-112));captureHot.SelectedIndex=Math.Max(0,Math.Min(11,o.CaptureKey-112));
    }
    JavaScriptSerializer Json() {return new JavaScriptSerializer{MaxJsonLength=100000000};}
    void LoadOptions() {try {string p=Path.Combine(root,"设置.json");SetOptions(File.Exists(p)?Json().Deserialize<Settings>(File.ReadAllText(p)):new Settings());}catch{SetOptions(new Settings());}}
    public static void AtomicWrite(string path,string content) {string temp=path+".tmp";File.WriteAllText(temp,content,new UTF8Encoding(true));if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}
    void SaveOptions() {AtomicWrite(Path.Combine(root,"设置.json"),Json().Serialize(Options()));}
    void ApplyHotkeys() {
        int[] keys={recordHot.SelectedIndex+112,playHot.SelectedIndex+112,stopHot.SelectedIndex+112,captureHot.SelectedIndex+112};
        if(keys.Distinct().Count()!=4){MessageBox.Show("四个快捷键不能重复。");return;}
        for(int i=1;i<=4;i++)Native.UnregisterHotKey(Handle,i);
        List<string> failed=new List<string>();for(int i=0;i<4;i++)if(!Native.RegisterHotKey(Handle,i+1,0x4000,(uint)keys[i]))failed.Add(((Keys)keys[i]).ToString());
        status.Text=failed.Count>0?"热键被占用："+string.Join("、",failed)+"。请换键后应用。":"热键已启用：录制 "+(Keys)keys[0]+" · 回放 "+(Keys)keys[1]+" · 停止 "+(Keys)keys[2]+" · 取坐标 "+(Keys)keys[3];
        hotkeys=keys;hotkeysOK=failed.Count==0;
    }
    int[] hotkeys={119,117,121,118};bool hotkeysOK;
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x312) {int id=m.WParam.ToInt32();if(id==1)ToggleRecord();if(id==2)TogglePlay();if(id==3)StopAll();if(id==4 && recorder==null && cancel==null) {Point p=Cursor.Position;posX.Value=Math.Max(posX.Minimum,Math.Min(posX.Maximum,p.X));posY.Value=Math.Max(posY.Minimum,Math.Min(posY.Maximum,p.Y));if(autoCapture.Checked)InsertStep(new Step{Kind="鼠标移动",X=p.X,Y=p.Y});status.Text="捕获坐标："+p.X+", "+p.Y;} }
        base.WndProc(ref m);
    }
    bool Idle {get{return recorder==null&&cancel==null;}}
    void Busy(bool busy) {settings.Enabled=!busy;editor.Enabled=!busy;grid.Enabled=!busy;foreach(Control c in toolbar.Controls)c.Enabled=!busy;recordButton.Enabled=true;playButton.Enabled=recorder==null;toolbar.Controls[6].Enabled=true;}
    void RestoreWindow() {WindowState=FormWindowState.Normal;Show();Activate();}
    void ToggleRecord() {
        if(recorder!=null){EndRecord();return;}if(cancel!=null)return;
        if(!mouse.Checked&&!keyboard.Checked){MessageBox.Show("至少选择录制鼠标或键盘。");return;}
        if(!hotkeysOK){MessageBox.Show("请先应用可用的快捷键，确保能够结束录制。");return;}
        grid.EndEdit();recordStart=steps.Count;
        recorder=new Recorder{MouseEnabled=mouse.Checked,KeyboardEnabled=keyboard.Checked,MovesEnabled=moves.Checked,Reserved=new HashSet<int>(hotkeys)};
        try {recorder.Start();Busy(true);recordButton.Text="结束录制";status.Text="正在录制… 按 "+(Keys)hotkeys[0]+" 或 "+(Keys)hotkeys[2]+" 结束。";WindowState=FormWindowState.Minimized;}
        catch(Exception ex){recorder.Dispose();recorder=null;MessageBox.Show(ex.Message);}
    }
    void EndRecord() {
        Recorder r=recorder;recorder=null;r.Stop();
        steps.RaiseListChangedEvents=false;foreach(Step s in r.Steps)steps.Add(s);steps.RaiseListChangedEvents=true;steps.ResetBindings();
        Busy(false);recordButton.Text="开始录制";RestoreWindow();status.Text="录制完成，新增 "+(steps.Count-recordStart)+" 条动作。可编辑后保存。";
    }
    async void TogglePlay(bool fromSchedule=false) {
        if(cancel!=null){StopAll();return;}if(recorder!=null)return;
        if(!grid.EndEdit())return;
        List<Step> snapshot=steps.Select(s=>s.Copy()).ToList();if(!snapshot.Any(s=>s.Enabled)){MessageBox.Show("请先录制或添加动作。");return;}
        Settings opts=Options();
        try{Player.Validate(snapshot);}catch(Exception ex){MessageBox.Show(ex.Message);return;}
        if(!hotkeysOK){MessageBox.Show("请先应用可用的快捷键，确保能随时停止。");return;}
        if(snapshot.Any(s=>s.Enabled&&s.Kind.StartsWith("按键")&&hotkeys.Contains(s.Key))){MessageBox.Show("脚本包含当前控制热键，请更改控制热键后再播放。");return;}
        cancel=new CancellationTokenSource();CancellationToken token=cancel.Token;Busy(true);playButton.Text="停止回放";recordButton.Enabled=false;WindowState=FormWindowState.Minimized;
        string result="回放完成。";
        try {
            // Countdown allows the user to focus the target application.
            for(int i=fromSchedule?0:3;i>0;i--){status.Text=i+" 秒后开始回放；按 "+(Keys)hotkeys[2]+" 停止。";await Task.Delay(1000,token);}
            await Task.Run(()=>new Player().Run(snapshot,opts,token,(l,s,d)=>{progressLoop=l;progressStep=s;progressDelay=d;}));
        } catch(OperationCanceledException){result="已停止回放，已释放本次按下的键和鼠标按钮。";}
        catch(Exception ex){result="回放失败："+ex.Message;}
        finally{cancel.Dispose();cancel=null;progressLoop=0;Busy(false);playButton.Text="开始回放";if(!closing)RestoreWindow();status.Text=result;if(closing)Close();}
    }
    void StopAll() {scheduled.Checked=false;if(recorder!=null)EndRecord();if(cancel!=null){cancel.Cancel();status.Text="正在停止…";}}
    void Tick(object sender,EventArgs e) {
        if(recorder!=null)status.Text="正在录制："+recorder.Steps.Count+" 条。按 "+(Keys)hotkeys[0]+" 结束。";
        if(cancel!=null&&progressLoop>0)status.Text=string.Format("回放第 {0} 轮 / 第 {1} 步 · 本步等待 {2:0.###} ms · {3} 停止",progressLoop,progressStep,progressDelay,(Keys)hotkeys[2]);
        if(scheduled.Checked) {
            if(DateTime.Now>=stopAt.Value){scheduled.Checked=false;if(cancel!=null)cancel.Cancel();return;}
            if(!scheduledRunning&&DateTime.Now>=startAt.Value&&Idle){scheduledRunning=true;TogglePlay(true);}
        }
    }
    Step FromEditor() {return new Step{Kind=(string)kind.SelectedItem,DelayMs=(double)delay.Value,Key=(int)key.Value,X=(int)posX.Value,Y=(int)posY.Value,Data=(int)data.Value,Note=note.Text,Extended=IsExtended((int)key.Value)};}
    static bool IsExtended(int k){return new[]{33,34,35,36,37,38,39,40,45,46,91,92,93,111,144,163,165}.Contains(k);}
    int Current {get{return grid.CurrentRow==null?-1:grid.CurrentRow.Index;}}
    void InsertStep(Step s) {if(!Idle)return;int at=insert.Checked&&Current>=0?Current:steps.Count;steps.Insert(at,s);SelectRow(at);}
    void AddStep() {if(!Idle)return;Step s=FromEditor();try{Player.Validate(new[]{s});}catch(Exception ex){MessageBox.Show(ex.Message);return;}InsertStep(s);if(extraDelay.Checked&&s.Kind!="等待"&&s.Kind!="备注"){int at=Current+1;steps.Insert(at,new Step{DelayMs=(double)extra.Value*1000});}}
    void ReadStep() {if(Current<0||!Idle)return;Step s=steps[Current];kind.SelectedItem=s.Kind;delay.Value=(decimal)s.DelayMs;key.Value=Math.Max(1,Math.Min(254,s.Key));posX.Value=Math.Max(posX.Minimum,Math.Min(posX.Maximum,s.X));posY.Value=Math.Max(posY.Minimum,Math.Min(posY.Maximum,s.Y));data.Value=Math.Max(data.Minimum,Math.Min(data.Maximum,s.Data));note.Text=s.Note;}
    void ReplaceStep() {if(Current<0||!Idle)return;Step s=FromEditor();try{Player.Validate(new[]{s});s.Enabled=steps[Current].Enabled;steps[Current]=s;}catch(Exception ex){MessageBox.Show(ex.Message);}}
    int[] Selected() {return grid.SelectedRows.Cast<DataGridViewRow>().Select(r=>r.Index).OrderBy(i=>i).ToArray();}
    void SelectRow(int i) {if(i<0||i>=grid.Rows.Count)return;grid.ClearSelection();grid.Rows[i].Selected=true;grid.CurrentCell=grid.Rows[i].Cells[1];}
    void DeleteSelected() {if(!Idle)return;foreach(int i in Selected().Reverse())steps.RemoveAt(i);}
    void MoveSelected(int delta) {if(!Idle)return;int[] a=Selected();if(a.Length==0||a[0]+delta<0||a[a.Length-1]+delta>=steps.Count)return;foreach(int i in delta>0?a.Reverse():a){Step t=steps[i];steps.RemoveAt(i);steps.Insert(i+delta,t);}grid.ClearSelection();foreach(int i in a)grid.Rows[i+delta].Selected=true;}
    void Duplicate() {if(!Idle)return;int[] a=Selected();if(a.Length==0)return;Step[] copied=a.Select(i=>steps[i].Copy()).ToArray();int at=a.Last()+1;foreach(Step s in copied)steps.Insert(at++,s);}
    void ClearSteps() {if(Idle&&steps.Count>0&&MessageBox.Show("清空当前脚本中的全部动作？","清空",MessageBoxButtons.YesNo)==DialogResult.Yes)steps.Clear();}
    bool SaveBeforeDiscard() {if(!dirty)return true;var r=MessageBox.Show("当前脚本有未保存的修改，是否先保存？","未保存",MessageBoxButtons.YesNoCancel);return r==DialogResult.No||(r==DialogResult.Yes&&SaveScript(false));}
    void NewScript() {if(!Idle||!SaveBeforeDiscard())return;steps.Clear();currentFile=null;dirty=false;Text="鼠标键盘录制器 · 新脚本";}
    void Example() {if(!Idle||!SaveBeforeDiscard())return;steps.Clear();steps.Add(new Step{Kind="按键点击",Key=65,DelayMs=1000});steps.Add(new Step{Kind="按键点击",Key=83,DelayMs=1000});steps.Add(new Step{Kind="按键点击",Key=68,DelayMs=500});random.Checked=true;percent.Value=10;currentFile=null;status.Text="已载入示例：1000/1000/500 ms；开启 ±10% 后为 900～1100 / 900～1100 / 450～550 ms。";}
    bool SaveScript(bool asNew) {
        if(!Idle||!grid.EndEdit())return false;
        try {
            Player.Validate(steps);string path=currentFile;
            if(asNew||string.IsNullOrEmpty(path))using(var d=new SaveFileDialog{Filter="录制脚本 (*.json)|*.json",InitialDirectory=Path.Combine(root,"脚本"),FileName="我的录制.json"}) {Directory.CreateDirectory(d.InitialDirectory);if(d.ShowDialog()!=DialogResult.OK)return false;path=d.FileName;}
            AtomicWrite(path,Json().Serialize(new Script{Steps=steps.ToList(),Options=Options()}));currentFile=path;dirty=false;Text="鼠标键盘录制器 · "+Path.GetFileName(path);status.Text="已保存："+path;return true;
        } catch(Exception ex){MessageBox.Show("保存失败："+ex.Message);return false;}
    }
    void OpenScript() {
        if(!Idle||!SaveBeforeDiscard())return;
        using(var d=new OpenFileDialog{Filter="录制脚本 (*.json)|*.json",InitialDirectory=Path.Combine(root,"脚本")}) {
            if(d.ShowDialog()!=DialogResult.OK)return;
            try {
                Script script=Json().Deserialize<Script>(File.ReadAllText(d.FileName));if(script==null||script.Version!=1||script.Steps==null)throw new InvalidDataException("不支持的脚本格式。");Player.Validate(script.Steps);
                loading=true;steps.Clear();foreach(Step s in script.Steps)steps.Add(s);if(script.Options!=null)SetOptions(script.Options);loading=false;ApplyHotkeys();currentFile=d.FileName;dirty=false;Text="鼠标键盘录制器 · "+Path.GetFileName(currentFile);status.Text="已打开 "+steps.Count+" 条动作。定时启动需手动启用。";
            }catch(Exception ex){loading=false;MessageBox.Show("打开失败："+ex.Message);}
        }
    }
    void ShowHelp() {MessageBox.Show("1. 按录制热键开始，窗口自动最小化；完成后再按一次结束。录制追加到当前脚本尾部。\n2. 回放前选次数/速度/随机浮动，按回放键后有3秒切换到目标窗口。\n3. 停止热键可随时结束。每轮结束及中断时释放本次按下的按键。\n4. 前等待单位为毫秒，1000毫秒=1秒。表格可直接修改，可多选移动或删除。\n5. 随机时间按原始等待×[1-p,1+p]连续均匀抽样，再除以速度；每次重新抽取。\n6. 鼠标使用屏幕绝对坐标，请保持目标窗口位置一致。控制热键不会录入脚本。\n7. 脚本保存为本程序的JSON格式；不兼容原软件的专有格式。不提供驱动模式。\n8. 录制/回放仅在手动启动或已启用的定时任务期间工作。", "使用说明");}
    void OnClose(object sender,FormClosingEventArgs e) {
        if(cancel!=null){e.Cancel=true;closing=true;cancel.Cancel();return;}
        if(recorder!=null)EndRecord();if(!SaveBeforeDiscard()){e.Cancel=true;closing=false;return;}
        try{SaveOptions();}catch{} timer.Stop();for(int i=1;i<=4;i++)Native.UnregisterHotKey(Handle,i);
    }
}
public static class Program {
    [STAThread] public static void Main(string[] args) {
        if(args.Contains("--self-test")){SelfTest.Run();return;}
        Native.SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        if(args.Contains("--input-test")){InputTest.Run();return;}
        bool created;using(var mutex=new Mutex(true,"Local\\MSN_ActionRecorder_RandomTime",out created)){if(!created){MessageBox.Show("录制器已经在运行，请查看任务栏。");return;}Application.Run(new MainForm());}
    }
}
public static class SelfTest {
    static void Assert(bool b,string message){if(!b)throw new Exception(message);}
    public static void Run(){
        var results=new List<string>();
        try {
            Random rng=new Random(20261118);foreach(double t in new[]{0,1,500,1000,86400000})foreach(double p in new[]{0,10,100})for(int i=0;i<10000;i++){double d=Player.Delay(t,1,true,p,rng.NextDouble());Assert(d>=t*(1-p/100)-.000001&&d<=t*(1+p/100)+.000001,"random bounds");}
            Assert(Player.Delay(1000,1,true,10,0)==900,"lower bound");Assert(Player.Delay(1000,1,true,10,1)==1100,"upper bound");Assert(Player.Delay(500,2,false,100,.3)==250,"disabled and speed");results.Add("PASS random bounds: 150000 samples; zero/10/100 percent; disabled; speed");
            var js=new JavaScriptSerializer();var src=new Script{Steps=new List<Step>{new Step{Kind="按键按下",Key=65,DelayMs=1000},new Step{Kind="按键松开",Key=65,DelayMs=30},new Step{Kind="鼠标移动",X=-50,Y=100,DelayMs=500}},Options=new Settings{Randomize=true,Percent=10,Loops=3}};
            var copy=js.Deserialize<Script>(js.Serialize(src));Assert(copy.Steps.Count==3&&copy.Steps[2].X==-50&&copy.Options.Randomize,"round trip");Player.Validate(copy.Steps);results.Add("PASS JSON round-trip, negative monitor coordinates, settings");
            bool bad=false;try{Player.Validate(new[]{new Step{DelayMs=-1}});}catch(InvalidDataException){bad=true;}Assert(bad,"reject negative");bad=false;try{Player.Validate(new[]{new Step{Kind="unknown"}});}catch(InvalidDataException){bad=true;}Assert(bad,"reject unknown");results.Add("PASS invalid script rejection");
            int calls=0;var waits=new List<Step>{new Step{DelayMs=1},new Step{DelayMs=1,Enabled=false}};new Player().Run(waits,new Settings{Loops=3},CancellationToken.None,(a,b,c)=>calls++);Assert(calls==3,"loop count");results.Add("PASS loop count and disabled steps");
            using(var cts=new CancellationTokenSource()){cts.CancelAfter(50);Stopwatch sw=Stopwatch.StartNew();try{new Player().Run(new List<Step>{new Step{DelayMs=100000}},new Settings(),cts.Token,(a,b,c)=>{});}catch(OperationCanceledException){}Assert(sw.ElapsedMilliseconds<500,"cancellation latency");}results.Add("PASS interrupt long wait under 500 ms");
            Assert(Marshal.SizeOf(typeof(Native.INPUT))==(IntPtr.Size==8?40:28),"SendInput layout");results.Add("PASS native SendInput ABI");
            File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"测试结果.txt"),results,Encoding.UTF8);
        }catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"测试结果.txt"),results,Encoding.UTF8);Environment.ExitCode=1;}
    }
}
public static class InputTest {
    public static void Run() {
        Form f=new Form{Text="录制器本地输入自检",Size=new Size(640,350),StartPosition=FormStartPosition.CenterScreen,KeyPreview=true};
        TextBox box=new TextBox{Dock=DockStyle.Top,Multiline=true,Height=80,ImeMode=ImeMode.Disable};
        Label label=new Label{Dock=DockStyle.Fill,Text="正在验证录制与回放。测试仅向此窗口输入 ASD。",TextAlign=ContentAlignment.MiddleCenter};
        Button begin=new Button{Text="开始本地输入自检",Dock=DockStyle.Bottom,Height=40};
        f.Controls.Add(label);f.Controls.Add(box);f.Controls.Add(begin);var downs=new List<int>();var ups=new List<int>();int clicks=0;
        f.KeyDown+=(s,e)=>downs.Add((int)e.KeyCode);f.KeyUp+=(s,e)=>ups.Add((int)e.KeyCode);label.MouseDown+=(s,e)=>clicks++;
        var output=new List<string>();Recorder r=null;
        Action guard=()=>{if(Native.GetForegroundWindow()!=f.Handle)throw new Exception("测试窗口失去焦点，已停止自检输入。");};
        begin.Click+=async(s,e)=>{
            begin.Enabled=false;
            try {
                f.Activate();box.Focus();await Task.Delay(400);guard();
                r=new Recorder{KeyboardEnabled=true,MouseEnabled=true,MovesEnabled=true,CaptureInjected=true};r.Start();
                foreach(int k in new[]{65,83,68}){guard();Native.Key(k,false,false);await Task.Delay(40);Native.Key(k,true,false);await Task.Delay(60);}
                Point p=label.PointToScreen(new Point(label.Width/2,label.Height/2));guard();Native.Move(p.X,p.Y);Native.Mouse(2,0);await Task.Delay(40);Native.Mouse(4,0);await Task.Delay(100);r.Stop();
                if(!downs.SequenceEqual(new[]{65,83,68})||ups.Count!=3||clicks!=1)throw new Exception("窗口接收输入不符合预期。down="+string.Join(",",downs)+" up="+string.Join(",",ups)+" clicks="+clicks+" recorded="+string.Join(",",r.Steps.Select(x=>x.Kind+":"+x.Key)));
                if(r.Steps.Count(x=>x.Kind=="按键按下")!=3||r.Steps.Count(x=>x.Kind=="按键松开")!=3||!r.Steps.Any(x=>x.Kind=="左键按下"))throw new Exception("录制钩子未完整采集。");
                output.Add("PASS native keyboard/mouse hooks and SendInput: A S D and left click");
                downs.Clear();ups.Clear();clicks=0;box.Focus();guard();
                var replay=r.Steps.Select(x=>x.Copy()).ToList();
                await Task.Run(()=>new Player().Run(replay,new Settings{Loops=2,Randomize=true,Percent=10},CancellationToken.None,(a,b,c)=>guard()));
                await Task.Delay(100);if(downs.Count!=6||ups.Count!=6||clicks!=2)throw new Exception("两轮回放计数不正确。");
                output.Add("PASS recorded script playback: two randomized loops, 6 keydowns/6 keyups/2 clicks");
                downs.Clear();ups.Clear();box.Focus();guard();
                using(var cts=new CancellationTokenSource()){cts.CancelAfter(100);try{await Task.Run(()=>new Player().Run(new List<Step>{new Step{Kind="按键按下",Key=65},new Step{DelayMs=5000}},new Settings(),cts.Token,(a,b,c)=>guard()));}catch(OperationCanceledException){}}
                await Task.Delay(100);if(downs.Count!=1||ups.Count!=1)throw new Exception("中断未释放按键。");output.Add("PASS cancellation releases held key");
            } catch(Exception ex){output.Add("FAIL "+ex);Environment.ExitCode=1;}
            finally{if(r!=null)r.Dispose();File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"输入测试结果.txt"),output,Encoding.UTF8);f.Close();}
        };
        Application.Run(f);
    }
}
public static class InputTestEntry {
    [STAThread] public static void Main(){Program.Main(new[]{"--input-test"});}
}
}
