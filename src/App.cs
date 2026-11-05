using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CodexNotice {
  public sealed class Card : Panel {
    public Card(){Padding=new Padding(16);DoubleBuffered=true;}
    protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);using(var pen=new Pen(ForeColor==Color.White?Color.FromArgb(65,72,80):Color.FromArgb(220,227,232)))e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);}
  }
  public static class Theme {
    public static bool Dark(Config c) {if(c.Theme=="dark")return true;if(c.Theme=="light")return false;try{using(var key=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")){if(Convert.ToInt32(key.GetValue("CurrentBuildNumber","0"))<22000)return false;}using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))return Convert.ToInt32(key.GetValue("AppsUseLightTheme",1))==0;}catch{return false;}}
    public static void Apply(Control root,Config c){bool dark=Dark(c);Paint(root,dark);var form=root as Form;if(form!=null){int enabled=dark?1:0;try{DwmSetWindowAttribute(form.Handle,20,ref enabled,4);}catch{}}}
    static void Paint(Control c,bool dark){var preview=c as MessagePreview;if(preview!=null){preview.ApplyTheme(dark);return;}c.BackColor=dark?Color.FromArgb(28,32,38):Color.FromArgb(247,249,251);c.ForeColor=dark?Color.White:Color.FromArgb(30,42,48);if(c is TextBoxBase || c is ListView || c is CheckedListBox || c is ComboBox)c.BackColor=dark?Color.FromArgb(40,46,54):Color.White;var b=c as Button;if(b!=null){b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=dark?Color.FromArgb(70,86,91):Color.FromArgb(207,222,223);b.BackColor=dark?Color.FromArgb(36,70,66):Color.FromArgb(229,245,240);}foreach(Control child in c.Controls)Paint(child,dark);}
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int length);
  }
  public static class Ui {
    public static Label Label(string text,int size=10){return new Label {Text=text,AutoSize=true,Font=new Font("Microsoft YaHei UI",size),Margin=new Padding(0,6,0,6),MaximumSize=new Size(670,0)};}
    public static Button Button(string text,EventHandler click){var b=new Button {Text=text,AutoSize=true,Height=34,MinimumSize=new Size(90,32),Margin=new Padding(4)};b.Click+=click;return b;}
    public static TextBox Input(bool multi=false){return new TextBox {Multiline=multi,Dock=DockStyle.Top,Height=multi?110:30,ScrollBars=multi?ScrollBars.Vertical:ScrollBars.None,Margin=new Padding(0,5,0,10)};}
    public static Panel Page(TabControl tabs,string title){var tab=new TabPage(title){Padding=new Padding(16),AutoScroll=true};tabs.TabPages.Add(tab);return tab;}
    public static FlowLayoutPanel Stack(Control parent){var p=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};parent.Controls.Add(p);return p;}
    // Moving first lets WM_DPICHANGED resize the window before the final work-area clamp.
    public static void Fit(Form f,Rectangle? target=null){if(f.WindowState!=FormWindowState.Normal)return;Rectangle area=target??Screen.FromRectangle(f.Bounds).WorkingArea;Rectangle fit=WindowAccess.Clamp(f.Bounds,area);if(f.Location!=fit.Location)f.Location=fit.Location;fit=WindowAccess.Clamp(f.Bounds,area);f.MaximumSize=Size.Empty;f.MinimumSize=new Size(Math.Min(f.MinimumSize.Width,fit.Width),Math.Min(f.MinimumSize.Height,fit.Height));f.Bounds=fit;}
    public static void Error(Exception e){Log.Write("warn","ui_operation_failed");MessageBox.Show(e.Message,"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
  }
  public sealed class MainWindow : NoticeForm {
    readonly Engine engine;Discovery discovery=new Discovery();readonly NotifyIcon tray;readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
    Label codex=Ui.Label(""),push=Ui.Label(""),component=Ui.Label(""),count=Ui.Label("0",28),detail=Ui.Label(""),footer=Ui.Label("v1.0.5 · xmy953538104",9);
    bool ticking,exiting;Task<Discovery> checkTask;DateTime lastCheck=DateTime.MinValue;
    public MainWindow(Engine engine,bool live=true){
      this.engine=engine;Text="Codex 消息通知";Font=new Font("Microsoft YaHei UI",10);Size=new Size(590,585);MinimumSize=new Size(510,500);MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
      var root=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(22),ColumnCount=1,RowCount=5};root.RowStyles.Add(new RowStyle(SizeType.Absolute,55));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,75));root.RowStyles.Add(new RowStyle(SizeType.Absolute,52));root.RowStyles.Add(new RowStyle(SizeType.Absolute,30));Controls.Add(root);
      var title=Ui.Label("Codex 消息通知",20);root.Controls.Add(title,0,0);
      var box=new Card {Dock=DockStyle.Fill};root.Controls.Add(box,0,1);var statuses=Ui.Stack(box);statuses.Controls.Add(codex);statuses.Controls.Add(push);statuses.Controls.Add(component);statuses.Controls.Add(detail);
      var metrics=new FlowLayoutPanel {Dock=DockStyle.Fill};metrics.Controls.Add(count);metrics.Controls.Add(Ui.Label("今日已发送\n系统本地时间 00:00 自动重置",9));root.Controls.Add(metrics,0,2);
      var actions=new FlowLayoutPanel {Dock=DockStyle.Fill};actions.Controls.Add(Ui.Button("测试推送",(s,e)=>Guard(()=>{engine.Test();return Task.FromResult(0);})));actions.Controls.Add(Ui.Button("设置",(s,e)=>Settings()));actions.Controls.Add(Ui.Button("重新检测",async(s,e)=>await Check()));actions.Controls.Add(Ui.Button("切换主题",(s,e)=>{engine.Config.Theme=Theme.Dark(engine.Config)?"light":"dark";engine.Config.Save();Theme.Apply(this,engine.Config);}));root.Controls.Add(actions,0,3);root.Controls.Add(footer,0,4);
      var menu=new ContextMenuStrip();menu.Items.Add("打开主窗口",null,(s,e)=>Restore());menu.Items.Add("设置",null,(s,e)=>Settings());menu.Items.Add("暂停 / 恢复推送",null,(s,e)=>{engine.Config.Enabled=!engine.Config.Enabled;engine.Config.Save();RefreshStatus();});menu.Items.Add("测试推送",null,(s,e)=>engine.Test());menu.Items.Add("退出",null,(s,e)=>{exiting=true;Close();});
      tray=new NotifyIcon {Text="Codex 消息通知",Icon=Art.Icon(SystemInformation.SmallIconSize.Width),ContextMenuStrip=menu,Visible=true};tray.DoubleClick+=(s,e)=>Restore();
      FormClosing+=(s,e)=>{if(!exiting){e.Cancel=true;Hide();}};
      Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=DisplayChanged;
      Microsoft.Win32.SystemEvents.UserPreferenceChanged+=PreferenceChanged;
      timer.Interval=1500;timer.Tick+=async(s,e)=>{if(ticking)return;ticking=true;try{await engine.Tick();RefreshStatus();if(DateTime.UtcNow-lastCheck>TimeSpan.FromMinutes(10))await Check();}catch{Log.Write("warn","component_tick_failed");component.Text="● 运行组件：发生异常，请查看日志";}finally{ticking=false;}};
      Shown+=async(s,e)=>{Ui.Fit(this,Screen.FromPoint(Cursor.Position).WorkingArea);Theme.Apply(this,engine.Config);RefreshStatus();if(!live)return;timer.Start();await Check();RefreshStatus();if(engine.Config.Webhook=="")Settings();};
    }
    async void Guard(Func<Task> action){try{await action();}catch(Exception e){Ui.Error(e);}}
    Task<Discovery> Check(){if(checkTask!=null&&!checkTask.IsCompleted)return checkTask;return checkTask=CheckCore();}
    async Task<Discovery> CheckCore(){codex.Text="● Codex：正在检测公开协议…";try{discovery=await Discovery.Check(engine.Config);lastCheck=DateTime.UtcNow;foreach(var chat in discovery.Chats){engine.State.Chats.RemoveAll(c=>c.Id==chat.Id);engine.State.Chats.Add(chat);}engine.State.Chats=engine.State.Chats.Take(500).ToList();engine.Save();}finally{RefreshStatus();}return discovery;}
    void RefreshStatus(){count.Text=engine.State.Today.ToString();codex.Text="● Codex："+(discovery.Error!=""?"检查未完成":discovery.Version==""?"尚未检测":discovery.Version)+"\n   "+discovery.Hooks;push.Text="● 企微推送："+(engine.Config.Webhook==""?"待填写 Webhook":!engine.Config.Enabled?"已暂停":engine.State.LastError!=""?"异常 · "+engine.State.LastError:engine.State.LastSend==""?"待测试":"最近一次投递成功");component.Text="● 运行组件：队列监听运行中 · 待发 "+engine.State.Outbox.Count(d=>d.Status=="pending")+" · 失败 "+engine.State.Outbox.Count(d=>d.Status=="failed");detail.Text="DeepSeek："+(!engine.Config.DeepSeekEnabled?"推送已关闭":DeepSeek.Status())+"\n最近真实事件："+(engine.State.LastEvent==""?"尚未收到，未验证自动接入":engine.State.LastEvent)+"\n通知范围："+(engine.Config.Scope=="all"?"全部会话（已识别子代理除外）":"已选项目 "+engine.Config.Projects.Count+" / 会话 "+engine.Config.Threads.Count)+"\n仅提醒，回答和审批始终在原 Codex 完成。";}
    void Settings(){Restore();if(WindowAccess.ActivePopup(this)!=Handle)return;using(var dialog=new SettingsWindow(engine,discovery,async()=>await Check())){dialog.ShowDialog(this);}Theme.Apply(this,engine.Config);RefreshStatus();}
    public void Restore(){WindowAccess.Bring(this);}
    void DisplayChanged(object s,EventArgs e){if(!IsDisposed&&IsHandleCreated)BeginInvoke((Action)(()=>{if(!IsDisposed)WindowAccess.FitFamily(this);}));}
    void PreferenceChanged(object s,UserPreferenceChangedEventArgs e){if(!IsDisposed&&IsHandleCreated)BeginInvoke((Action)(()=>Theme.Apply(this,engine.Config)));}
    protected override void WndProc(ref Message m){if(m.Msg==Program.RestoreMessage){Restore();m.Result=IntPtr.Zero;return;}base.WndProc(ref m);}
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);WindowAccess.Mark(Handle,true);}
    protected override void OnHandleDestroyed(EventArgs e){WindowAccess.Mark(Handle,false);base.OnHandleDestroyed(e);}
    protected override void Dispose(bool disposing){if(disposing){timer.Stop();timer.Dispose();tray.Visible=false;var trayIcon=tray.Icon;tray.Dispose();if(trayIcon!=null)trayIcon.Dispose();Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=DisplayChanged;Microsoft.Win32.SystemEvents.UserPreferenceChanged-=PreferenceChanged;}base.Dispose(disposing);}
  }
  public sealed class SettingsWindow : NoticeForm {
    readonly Engine engine;readonly Config draft; readonly TextBox webhook=Ui.Input(),codexPath=Ui.Input();readonly CheckBox enabled=new CheckBox {Text="启用通知",AutoSize=true},startup=new CheckBox {Text="开机自启（登录当前用户后驻留托盘）",AutoSize=true},debug=new CheckBox {Text="调试模式（默认关闭；不记录原始工具内容和密钥）",AutoSize=true};
    readonly ComboBox theme=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=220};
    readonly ScopeEditor scopeEditor;readonly TemplateEditor templateEditor;readonly CheckBox deepSeekEnabled=new CheckBox {Text="推送 DeepSeek Harness 全部主线的轮次结束（独立于 Codex 范围）",AutoSize=true};
    public SettingsWindow(Engine engine,Discovery discovery,Func<Task<Discovery>> recheck){
      this.engine=engine;draft=Json.Read<Config>(Json.Write(engine.Config));Text="设置 · Codex 消息通知";Font=new Font("Microsoft YaHei UI",10);Size=new Size(1040,780);MinimumSize=new Size(850,600);StartPosition=FormStartPosition.CenterParent;
      var tabs=new TabControl {Dock=DockStyle.Fill};var bottom=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=54,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(8)};Controls.Add(tabs);Controls.Add(bottom);bottom.Controls.Add(Ui.Button("保存设置",(s,e)=>Save()));bottom.Controls.Add(Ui.Button("取消",(s,e)=>Close()));
      var p=Ui.Stack(Ui.Page(tabs,"连接与外观"));p.Controls.Add(Ui.Label("企微群 Webhook（仅在本机加密保存）",12));webhook.Width=660;webhook.Dock=DockStyle.None;webhook.UseSystemPasswordChar=true;try{webhook.Text=draft.Url;}catch{}p.Controls.Add(webhook);var reveal=new CheckBox {Text="显示地址（请留意周围屏幕）",AutoSize=true};reveal.CheckedChanged+=(s,e)=>webhook.UseSystemPasswordChar=!reveal.Checked;p.Controls.Add(reveal);enabled.Checked=draft.Enabled;p.Controls.Add(enabled);deepSeekEnabled.Checked=draft.DeepSeekEnabled;p.Controls.Add(deepSeekEnabled);startup.Checked=draft.Startup;p.Controls.Add(startup);p.Controls.Add(Ui.Label("界面主题"));theme.Items.AddRange(new object[]{"跟随系统（仅 Windows 11；其他系统使用浅色）","浅色","深色"});theme.SelectedIndex=draft.Theme=="light"?1:draft.Theme=="dark"?2:0;p.Controls.Add(theme);p.Controls.Add(Ui.Label("Codex 引擎：自动发现；也可选择已安装的 codex.exe"));codexPath.Dock=DockStyle.None;codexPath.Width=660;codexPath.Text=draft.CodexPath;p.Controls.Add(codexPath);p.Controls.Add(Ui.Button("选择引擎",(s,e)=>{using(var f=new OpenFileDialog {Filter="Codex 引擎|codex.exe"})if(f.ShowDialog(this)==DialogResult.OK)codexPath.Text=f.FileName;}));p.Controls.Add(Ui.Label("v1.0.5   作者：xmy953538104",10));
      var hookPage=Ui.Stack(Ui.Page(tabs,"AI 接入"));hookPage.Controls.Add(Ui.Label("只观察事件，不控制任务",14));hookPage.Controls.Add(Ui.Label("结束 / 中断 / 审批来自官方 Hooks。普通提问使用不等待答案的提醒规则，原生输入框和审批照常显示。不能从无活动时间推断暂停或失败。"));hookPage.Controls.Add(Ui.Label("检测结果："+discovery.Version+"\n"+discovery.Hooks+"\n"+discovery.Error));hookPage.Controls.Add(Ui.Button("启用 / 修复接入",(s,e)=>{try{Hooks.Install(Application.ExecutablePath,false,true);MessageBox.Show(this,"已备份并合并，仅替换旧助手拥有的 Hook 和问题桥规则。\n请点击“审查 Hooks”，在 CLI 输入 /hooks，由你本人审查 [CodexNotice passive notifications] 五项。\n不自动信任，不改认证和审批策略。旧会话是否加载以真实事件为准。","需要本人审查");}catch(Exception ex){Ui.Error(ex);}}));hookPage.Controls.Add(Ui.Button("审查 Hooks",(s,e)=>{try{string path=Discovery.Find(draft.CodexPath);Process.Start(new ProcessStartInfo(path,"--no-alt-screen"){UseShellExecute=true,WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)});}catch(Exception ex){Ui.Error(ex);}}));hookPage.Controls.Add(Ui.Button("仅停用本工具接入",(s,e)=>{try{Hooks.Install(Application.ExecutablePath,true);MessageBox.Show("已移除本工具 Hook 和标记规则，其他配置保留。");}catch(Exception ex){Ui.Error(ex);}}));hookPage.Controls.Add(Ui.Button("重新检测",async(s,e)=>{await recheck();MessageBox.Show("检测完成，请回主窗口查看当前状态。");}));hookPage.Controls.Add(Ui.Label("Codex 配置："+Files.Home+"\n不会修改 config.toml、认证、沙箱或 Codex 版本。"));
      hookPage.Controls.Add(Ui.Label("DeepSeek Harness · 主线轮次结束",14));hookPage.Controls.Add(Ui.Label(DeepSeek.Status()+"\n只观察 session/event 的 turn/end；不接管原生输入或审批，不转发命令和原始错误。所有已确认结束原因共用“本轮结束”模板，摘要说明正常、异常、取消或限制。"));hookPage.Controls.Add(Ui.Button("启用 / 修复 DeepSeek 接入",(s,e)=>{try{DeepSeek.Install(Application.ExecutablePath);MessageBox.Show(this,"已备份并合并桌面 profile 的通知插件。支持 HMR 时会自动加载，请回主窗口看 DeepSeek 状态。若未加载，在 DeepSeek 当前任务结束后重开一次；无需重审 Codex Hooks。","DeepSeek 通知接入");}catch(Exception ex){Ui.Error(ex);}}));hookPage.Controls.Add(Ui.Button("仅停用 DeepSeek 接入",(s,e)=>{try{DeepSeek.Install(Application.ExecutablePath,true);MessageBox.Show(this,"已仅移除本工具的 DeepSeek 插件条目，其他插件和设置保留。","已停用");}catch(Exception ex){Ui.Error(ex);}}));
      var scopePage=Ui.Page(tabs,"通知范围");scopePage.AutoScroll=false;scopeEditor=new ScopeEditor(draft,engine.State.Chats,recheck);scopePage.Controls.Add(scopeEditor);
      var templatePage=Ui.Page(tabs,"消息模板");templatePage.AutoScroll=false;templateEditor=new TemplateEditor(draft);templatePage.Controls.Add(templateEditor);
      var historyPage=Ui.Page(tabs,"历史 · 最多50条");var history=new ListView {Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,MultiSelect=false};history.Columns.Add("时间",180);history.Columns.Add("事件",130);history.Columns.Add("投递状态",95);history.Columns.Add("项目",170);foreach(var h in engine.State.History){var item=new ListViewItem(h.At){Tag=h};item.SubItems.Add(Safe.Label(h.Kind));item.SubItems.Add(h.Status);item.SubItems.Add(h.Project);history.Items.Add(item);}var historyBody=Ui.Input(true);historyBody.Dock=DockStyle.Bottom;historyBody.Height=160;historyBody.ReadOnly=true;history.SelectedIndexChanged+=(s,e)=>{if(history.SelectedItems.Count>0){var h=(HistoryItem)history.SelectedItems[0].Tag;historyBody.Text=h.Body+"\r\n\r\n错误代码："+h.Error;}};var retry=Ui.Button("重试选中失败项",(s,e)=>{if(history.SelectedItems.Count>0){var h=(HistoryItem)history.SelectedItems[0].Tag;MessageBox.Show(engine.Retry(h.Id)?"已重新排队，请回主窗口查看。":"该项已投递或不在失败队列。若此前超时，重试可能重复送达。 ");}});retry.Dock=DockStyle.Bottom;historyPage.Controls.Add(history);historyPage.Controls.Add(historyBody);historyPage.Controls.Add(retry);
      var logs=Ui.Stack(Ui.Page(tabs,"诊断与日志"));debug.Checked=draft.Debug;logs.Controls.Add(debug);logs.Controls.Add(Ui.Label("普通模式记录组件启动、事件接入、发送结果与错误码。\n调试模式增加事件分类、去重与筛选记录；始终不记录原始命令、工具输出、认证或完整对话。\n滚动日志最多约 4 MiB；历史只保留最近 50 条。"));logs.Controls.Add(Ui.Button("打开日志目录",(s,e)=>Process.Start("explorer.exe",Files.At("logs"))));logs.Controls.Add(Ui.Button("查看运行日志",(s,e)=>{using(var f=new NoticeForm {Text="运行日志（脱敏）",Size=new Size(760,520),StartPosition=FormStartPosition.CenterParent}){var t=Ui.Input(true);t.Dock=DockStyle.Fill;t.ReadOnly=true;t.Text=File.Exists(Files.At("logs/runtime.log"))?File.ReadAllText(Files.At("logs/runtime.log")):"尚无日志";f.Controls.Add(t);Theme.Apply(f,engine.Config);f.ShowDialog(this);}}));logs.Controls.Add(Ui.Button("导出诊断（不含密钥或消息正文）",(s,e)=>{using(var d=new SaveFileDialog {Filter="JSON|*.json",FileName="CodexNotice-诊断.json"})if(d.ShowDialog(this)==DialogResult.OK)Files.Atomic(d.FileName,Json.Write(new{version="1.0.5",author="xmy953538104",os=Environment.OSVersion.ToString(),data=Files.Root,codexHome=Files.Home,codexVersion=discovery.Version,hooks=discovery.Hooks,lastEvent=engine.State.LastEvent,lastSend=engine.State.LastSend,lastError=engine.State.LastError,queued=engine.State.Outbox.Count,webhookConfigured=draft.Webhook!="",scope=draft.Scope,projectCount=draft.Projects.Count,threadCount=draft.Threads.Count}));}));logs.Controls.Add(Ui.Label("数据目录："+Files.Root+"\n配置文件：settings.json（地址为 Windows DPAPI 密文）\n作者：xmy953538104   版本：1.0.5"));
      Shown+=(s,e)=>{Ui.Fit(this);Theme.Apply(this,draft);};
    }
    void Save(){try{scopeEditor.Store();templateEditor.Store();string url=webhook.Text.Trim();if(url!=""&&!Safe.Url(url))throw new Exception("请填写企微群机器人的完整 HTTPS Webhook 地址，或留空稍后配置。");draft.Webhook=url==""?"":Files.Protect(url);draft.CodexPath=codexPath.Text.Trim();if(draft.CodexPath!="")Discovery.Find(draft.CodexPath);draft.Enabled=enabled.Checked;draft.DeepSeekEnabled=deepSeekEnabled.Checked;draft.Startup=startup.Checked;draft.Debug=debug.Checked;draft.Theme=theme.SelectedIndex==1?"light":theme.SelectedIndex==2?"dark":"system";draft.Save();using(var run=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")){if(draft.Startup)run.SetValue("CodexNotice","\""+Application.ExecutablePath+"\" --tray");else run.DeleteValue("CodexNotice",false);}engine.Config=draft;Log.Debug=draft.Debug;Log.Write("info","settings_saved");DialogResult=DialogResult.OK;Close();}catch(Exception ex){Ui.Error(ex);}}
  }
  public static class Program {
    public static readonly int RestoreMessage=(int)RegisterWindowMessage("CodexNotice.Show.1");
    [STAThread] public static void Main(string[] args){
      try{Console.InputEncoding=new UTF8Encoding(false);}catch(IOException){}try{Console.OutputEncoding=new UTF8Encoding(false);}catch(IOException){}Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
      try {
        if(args.Contains("--hook")){Capture.Stdin();return;}
        Files.Prepare();
        if(args.Contains("--needs-input")||args.Contains("--input-resolved")||args.Contains("--paused")) {string session=Environment.GetEnvironmentVariable("CODEX_THREAD_ID")??"";var raw=new Dictionary<string,object>{{"hook_event_name",args.Contains("--needs-input")?"NeedsInput":args.Contains("--paused")?"Paused":"InputResolved"},{"session_id",session},{"tool_use_id",Guid.NewGuid().ToString("N")},{"cwd",Environment.CurrentDirectory}};Capture.Save(Event.Parse(raw));return;}
        if(args.Contains("--install-hooks")){Hooks.Install(Application.ExecutablePath,false,args.Contains("--replace-old"));return;}
        if(args.Contains("--uninstall-hooks")){Hooks.Install(Application.ExecutablePath,true);return;}
        if(args.Contains("--install-deepseek")){DeepSeek.Install(Application.ExecutablePath);return;}
        if(args.Contains("--uninstall-deepseek")){DeepSeek.Install(Application.ExecutablePath,true);return;}
        if(args.Contains("--doctor")){var d=Discovery.Check(Config.Load()).GetAwaiter().GetResult();var bytes=Encoding.UTF8.GetBytes(Json.Write(new{version=d.Version,hooks=d.Hooks,error=d.Error,data=Files.Root,webhookConfigured=Config.Load().Webhook!="",deepseek=DeepSeek.Status(),deepseekHome=DeepSeek.Home}));using(var stdout=Console.OpenStandardOutput())stdout.Write(bytes,0,bytes.Length);return;}
        if(args.Contains("--icon")){Art.Export(args[Array.IndexOf(args,"--icon")+1]);return;}
        Files.Migrate(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexNotice","data"));
        bool first;using(var mutex=new Mutex(true,@"Local\CodexNotice-"+WindowsIdentity.GetCurrent().User.Value,out first)) {if(!first){if(!args.Contains("--tray"))WindowAccess.SignalExisting(RestoreMessage);return;}var config=Config.Load();config.SaveTemplateUpgrade();try{if(DeepSeek.Configured())DeepSeek.Install(Application.ExecutablePath);}catch{Log.Write("warn","deepseek_repair_failed");}Log.Debug=config.Debug;Log.Write("info","application_started","v1.0.5");using(var window=new MainWindow(new Engine(config,new Webhook()))){if(args.Contains("--tray")){window.Shown+=(s,e)=>window.Hide();}Application.Run(window);}Log.Write("info","application_stopped");}
      }catch(Exception ex){Log.Write("error","startup_failed");if(!args.Any(a=>a.StartsWith("--")))MessageBox.Show(ex.Message,"Codex 消息通知无法启动");Environment.ExitCode=1;}
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern uint RegisterWindowMessage(string value);

  }
}
