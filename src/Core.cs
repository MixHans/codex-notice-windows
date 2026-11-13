using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace CodexNotice {
  public static class Json {
    public static string Write(object value) { return new JavaScriptSerializer { MaxJsonLength=2097152 }.Serialize(value); }
    public static T Read<T>(string value) { return new JavaScriptSerializer { MaxJsonLength=2097152 }.Deserialize<T>(value); }
    public static Dictionary<string,object> Obj(object value) { return value as Dictionary<string,object> ?? new Dictionary<string,object>(); }
    public static string S(Dictionary<string,object> value,string key) { object v; return value.TryGetValue(key,out v) && v is string ? (string)v : ""; }
    public static IEnumerable<object> Rows(object v) { var values=v as IList;return values==null?new object[0]:values.Cast<object>(); }
  }
  public static class Files {
    public static string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex-notice","data");
    public static string Home { get { return Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex"); } }
    public static string At(string name) { return Path.Combine(Root,name); }
    public static void Migrate(string legacy) {
      // Packaged desktop parents can virtualize LocalAppData; migrate from the interactive user's view once.
      if(File.Exists(At("settings.json")) || !File.Exists(Path.Combine(legacy,"settings.json")))return;
      foreach(string name in new[]{"settings.json","state.json"}) {string from=Path.Combine(legacy,name);if(File.Exists(from)&&!File.Exists(At(name)))File.Copy(from,At(name));}
      string logs=Path.Combine(legacy,"logs");if(Directory.Exists(logs))foreach(string from in Directory.GetFiles(logs,"runtime.log*")){string to=At("logs/"+Path.GetFileName(from));if(!File.Exists(to))File.Copy(from,to);}
      Log.Write("info","legacy_data_migrated","已保留本机密文设置及历史；旧目录未删除");
    }
    public static void Prepare() {
      Directory.CreateDirectory(Root);
      var security=new DirectorySecurity(); security.SetAccessRuleProtection(true,false);
      security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
      Directory.SetAccessControl(Root,security);
      Directory.CreateDirectory(At("queue")); Directory.CreateDirectory(At("logs"));
    }
    public static void Atomic(string path,string text) {
      Directory.CreateDirectory(Path.GetDirectoryName(path)); string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
      try { File.WriteAllText(temp,text,new UTF8Encoding(false)); if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path); }
      finally { if(File.Exists(temp)) File.Delete(temp); }
    }
    public static string Hash(string value) { using(var h=SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","").ToLowerInvariant(); }
    public static string Protect(string value) { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value),null,DataProtectionScope.CurrentUser)); }
    public static string Unprotect(string value) { return String.IsNullOrEmpty(value)?"":Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value),null,DataProtectionScope.CurrentUser)); }
  }
  public sealed class Template {
    public string Type="text";
    public const string LegacyBody="【{event}】{project}\n{summary}\n会话：{session}\n时间：{time}\n{action}";
    public string Body=LegacyBody;
    public void Validate() {if(!new[]{"text","markdown"}.Contains(Type)||Body==null||Body.Length>12000)throw new Exception("模板无效，只支持文本和企微 Markdown");foreach(Match m in Regex.Matches(Body,@"\{([^{}]+)\}"))if(!new[]{"event","project","summary","session","turn","time","action"}.Contains(m.Groups[1].Value))throw new Exception("模板含未知变量："+m.Groups[1].Value);}
    public static Template Recommended(string kind) {
      string title,content;
      switch(kind) {
        case "progress":title="🚀 任务开始 / 继续";content="进展：{summary}";break;
        case "needs_input":title="❓ 待你回复";content="问题：<font color=\"warning\">{summary}</font>\n**操作：{action}**";break;
        case "approval":title="⏸️ 待你审批";content="申请：<font color=\"warning\">{summary}</font>\n**操作：{action}**";break;
        case "ended":title="🏁 本轮执行结束";content="摘要：{summary}\n{action}";break;
        case "interrupted":title="⏹️ 任务已中断";content="情况：<font color=\"warning\">{summary}</font>\n{action}";break;
        case "paused":title="⏸️ 任务明确暂停";content="情况：<font color=\"warning\">{summary}</font>\n{action}";break;
        case "test":title="🧪 通知测试";content="<font color=\"info\">{summary}</font>\n{action}";break;
        default:throw new ArgumentException("该状态没有已接入的推荐模板");
      }
      return new Template {Type="markdown",Body="### "+title+"｜{project}\n> 会话：{session}\n\n"+content+"\n<font color=\"comment\">{time}</font>"};
    }
  }
  public sealed class Config {
    public int Version=1,TemplateRevision=0;
    [ScriptIgnore] public bool TemplatesUpgraded;
    public bool Enabled=true,Startup=false,Debug=false,DeepSeekEnabled=true;
    public string Webhook="",Theme="system",Scope="all",CodexPath="";
    public List<string> Projects=new List<string>(),Threads=new List<string>(),ExcludedThreads=new List<string>();
    public Dictionary<string,Template> Templates=new Dictionary<string,Template>();
    public static readonly string[] Kinds={"progress","needs_input","approval","ended","interrupted","paused","test"};
    public Config() { foreach(string kind in Kinds) Templates[kind]=Template.Recommended(kind); }
    public static Config Load() { if(!File.Exists(Files.At("settings.json"))) return new Config(); var c=Json.Read<Config>(File.ReadAllText(Files.At("settings.json"))); c.Validate();c.UpgradeTemplates();return c; }
    public void UpgradeTemplates() {
      if(TemplateRevision>=1)return;
      foreach(string k in Kinds)if(Templates[k].Type=="text"&&Templates[k].Body==Template.LegacyBody)Templates[k]=Template.Recommended(k);
      TemplateRevision=1;TemplatesUpgraded=true;
    }
    public void SaveTemplateUpgrade() {
      if(!TemplatesUpgraded)return;
      string path=Files.At("settings.json");if(File.Exists(path)){Directory.CreateDirectory(Files.At("backups"));File.Copy(path,Files.At("backups/settings.before-templates-"+DateTime.UtcNow.ToString("yyyyMMddHHmmssfff")+".json"));}
      Save();Log.Write("info","default_templates_updated","仅更新未改动的旧默认模板，用户自定义模板保留");
    }
    public void Validate() {
      if(Version!=1 || !new[]{"all","selected"}.Contains(Scope) || !new[]{"light","dark","system"}.Contains(Theme) || Projects==null || Threads==null || ExcludedThreads==null || Templates==null || Projects.Count>500 || Threads.Count>500 || ExcludedThreads.Count>2000) throw new Exception("设置结构无法识别，已停止通知，请修复本地配置");
      foreach(string p in Projects) if(!Path.IsPathRooted(p)) throw new Exception("项目需要绝对路径");
      foreach(string t in Threads.Concat(ExcludedThreads)) if(!Regex.IsMatch(t??"",@"^[\w-]{1,120}$")) throw new Exception("会话编号格式无效");
      foreach(string k in Kinds) { if(!Templates.ContainsKey(k)) Templates[k]=Template.Recommended(k);if(Templates[k]==null)throw new Exception("模板无效");Templates[k].Validate(); }
    }
    public void Save() { Validate();TemplateRevision=1;Files.Atomic(Files.At("settings.json"),Json.Write(this));TemplatesUpgraded=false; }
    [ScriptIgnore] public string Url { get { return Files.Unprotect(Webhook); } }
  }
  public static class Safe {
    public static string Brief(string text,int limit=260) {
      string s=text??"";
      s=Regex.Replace(s,@"```[\s\S]*?(?:```|$)","[代码省略]");
      s=Regex.Replace(s,@"https?://\S+","[链接省略]",RegexOptions.IgnoreCase);
      s=Regex.Replace(s,@"(?i)(?:api[_-]?key|token|secret|password|密码|密钥|验证码)\s*[:=：]\s*[^\s,，;；]+","[敏感字段省略]");
      s=Regex.Replace(s,@"\b[A-Za-z0-9_+/=-]{28,}\b","[长标识省略]");
      s=Regex.Replace(s,@"[\x00-\x08\x0b\x0c\x0e-\x1f]","");
      s=s.Replace("<","〈").Replace(">","〉").Replace("@","＠");
      if(Regex.IsMatch(s,@"[`{}$=]|\b(?:node|python|powershell|cmd|bash|curl|npm|pnpm)(?:\.exe)?\s+",RegexOptions.IgnoreCase)) return "内容含代码或命令，已省略，请回原会话查看。";
      return Utf8(s.Trim(),limit*3);
    }
    public static string Utf8(string s,int max) {
      if(Encoding.UTF8.GetByteCount(s)<=max) return s;
      const string tail="…（已省略）"; int budget=max-Encoding.UTF8.GetByteCount(tail),used=0,end=0;
      while(end<s.Length) { int n=Char.IsHighSurrogate(s[end]) && end+1<s.Length && Char.IsLowSurrogate(s[end+1])?2:1; int bytes=Encoding.UTF8.GetByteCount(s.Substring(end,n)); if(used+bytes>budget) break; used+=bytes; end+=n; }
      return s.Substring(0,end)+tail;
    }
    public static bool Url(string value) {
      Uri uri; return Uri.TryCreate(value,UriKind.Absolute,out uri) && uri.Scheme=="https" && uri.Host=="qyapi.weixin.qq.com" && uri.IsDefaultPort && uri.AbsolutePath=="/cgi-bin/webhook/send" && String.IsNullOrEmpty(uri.UserInfo) && String.IsNullOrEmpty(uri.Fragment) && Regex.IsMatch(uri.Query,@"^\?key=[A-Za-z0-9_-]{8,200}$");
    }
    public static string MarkdownValue(string text) {return Regex.Replace(text,@"[\\`*_\[\]#|]",m=>"\\"+m.Value);}
    public static string Label(string kind) { switch(kind) { case "progress":return "任务开始 / 继续";case "needs_input":return "需要回答";case "approval":return "需要审批";case "ended":return "本轮执行结束";case "interrupted":return "任务已中断";case "paused":return "任务明确暂停";case "failed":return "任务明确失败";default:return "测试通知"; } }
  }
  public sealed class Event {
    public string Provider="codex";
    public string Id="",Kind="",Session="",Turn="",Request="",Project="",Cwd="",Summary="",At="",Source="";
    public long Order;
    public bool Resolved;
    public static Event Parse(Dictionary<string,object> raw) {
      string name=Json.S(raw,"hook_event_name"),session=Json.S(raw,"session_id"),turn=Json.S(raw,"turn_id");
      if(!Regex.IsMatch(session,@"^[\w-]{1,120}$") || Json.S(raw,"agent_id")!="" || Json.S(raw,"subagent_id")!="") return null;
      var e=new Event { Session=session,Turn=Regex.IsMatch(turn,@"^[\w-]{1,120}$")?turn:"",Request=Json.S(raw,"tool_use_id"),Cwd=Json.S(raw,"cwd"),At=DateTime.UtcNow.ToString("o"),Order=DateTime.UtcNow.Ticks,Source=name };
      try { e.Project=Safe.Brief(new DirectoryInfo(e.Cwd).Name,80); } catch { e.Project="未确认项目"; }
      switch(name) {
        case "SessionStart":e.Kind="catalog"; break;
        case "UserPromptSubmit":e.Kind="progress";e.Summary="已收到新的任务输入，执行结果尚未确认。";break;
        case "PermissionRequest":e.Kind="approval";if(e.Request=="")e.Request=Guid.NewGuid().ToString("N");e.Summary=Safe.Brief(Json.S(Json.Obj(raw.ContainsKey("tool_input")?raw["tool_input"]:null),"description"));if(e.Summary=="") e.Summary="有操作等待审批，请回 Codex 核对真实范围。";break;
        case "NeedsInput":e.Kind="needs_input";e.Summary="Codex 有问题等待你回答，请查看原聊天。";break;
        case "Paused":e.Kind="paused";e.Summary="已显式标记本任务暂停，请回原会话查看原因。";break;
        case "InputResolved":e.Kind="resolved";e.Resolved=true;break;
        case "Stop":if(e.Turn=="")return null;e.Kind="ended";e.Summary=Safe.Brief(Regex.Split(Json.S(raw,"last_assistant_message"),@"\r?\n\s*\r?\n")[0]);if(e.Summary=="")e.Summary="本轮执行已结束，具体结果请查看原聊天。";break;
        case "Interrupt":if(e.Turn=="")return null;e.Kind="interrupted";e.Summary="收到 Codex 主线程的真实中断事件，请回原会话查看。";break;
        default:return null;
      }
      e.Id=Files.Hash(e.Session+"|"+e.Turn+"|"+e.Kind+"|"+e.Request);return e;
    }
    public string Key { get { return Session+"|"+Turn; } }
  }
  public static class Capture {
    public static void Save(Event e) {
      if(e==null)return; string dir=Files.At("queue"); Directory.CreateDirectory(dir);
      if(Directory.GetFiles(dir,"*.json").Length>=500)throw new Exception("queue_full");
      Files.Atomic(Path.Combine(dir,Guid.NewGuid().ToString("N")+".json"),Json.Write(e));
    }
    public static void Stdin() {
      try {
        var read=Task.Run(()=> { using(var stdin=new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false,true),true)) {var b=new char[4096];var s=new StringBuilder();int n;while((n=stdin.Read(b,0,b.Length))>0){s.Append(b,0,n);if(s.Length>1048576)throw new Exception("oversize");}return s.ToString();} });
        if(!read.Wait(1500)) return;
        Save(Event.Parse(Json.Read<Dictionary<string,object>>(read.Result)));
      } catch { Log.Write("warn","hook_capture_failed","输入无效或本地队列不可写；未控制 Codex"); }
      // Stop accepts an empty object. No event returns a decision or modifies input.
      var bytes=Encoding.UTF8.GetBytes("{}");using(var stdout=Console.OpenStandardOutput())stdout.Write(bytes,0,bytes.Length);
    }
  }
  public static class Log {
    static readonly object gate=new object(); public static bool Debug;
    public static void Write(string level,string code,string detail="") {
      if(level=="debug" && !Debug)return;
      try { lock(gate) { Directory.CreateDirectory(Files.At("logs"));string path=Files.At("logs/runtime.log");if(File.Exists(path)&&new FileInfo(path).Length>1048576){for(int i=3;i>=1;i--){string to=path+"."+i,from=i==1?path:path+"."+(i-1);if(File.Exists(to))File.Delete(to);if(File.Exists(from))File.Move(from,to);}} File.AppendAllText(path,Json.Write(new{time=DateTimeOffset.Now.ToString("o"),level=level,code=code,detail=Safe.Brief(detail,160)})+"\n",new UTF8Encoding(false));} } catch { }
    }
  }
  public sealed class Delivery {
    public Event Event;
    public string Body="",Type="text",Status="pending",Error="";
    public int Attempts;
    public DateTime Next=DateTime.UtcNow;
  }
  public sealed class HistoryItem {
    public string Id="",At="",Kind="",Project="",Session="",Body="",Status="",Error="";
  }
  public sealed class Chat {
    public string Id="",Title="",Cwd="",Kind="unknown";
    public override string ToString(){return Title+"  ["+Id+"]";}
  }
  public sealed class State {
    public int Version=1;
    public List<string> Seen=new List<string>();
    public Dictionary<string,string> Waiting=new Dictionary<string,string>(),Terminal=new Dictionary<string,string>();
    public List<Delivery> Outbox=new List<Delivery>();
    public List<HistoryItem> History=new List<HistoryItem>();
    public List<Chat> Chats=new List<Chat>();
    public List<DateTime> Attempts=new List<DateTime>();
    public string Day="",LastEvent="",LastSend="",LastError="";
    public int Today;
  }
  public interface ITransport { Task<string> Post(string url,string payload); }
  public sealed class Webhook : ITransport {
    public async Task<string> Post(string url,string payload) {
      if(!Safe.Url(url))return "invalid_webhook";
      try {
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        using(var handler=new HttpClientHandler { AllowAutoRedirect=false }) using(var client=new HttpClient(handler) { Timeout=TimeSpan.FromSeconds(4),MaxResponseContentBufferSize=8192 }) using(var response=await client.PostAsync(url,new StringContent(payload,Encoding.UTF8,"application/json"))) {
          if(!response.IsSuccessStatusCode)return "http_"+(int)response.StatusCode;
          using(var stream=await response.Content.ReadAsStreamAsync()) { byte[] bytes=new byte[8193]; int total=0,n; while(total<bytes.Length && (n=await stream.ReadAsync(bytes,total,bytes.Length-total))>0)total+=n;if(total>8192)return "unexpected_response";return Result(Encoding.UTF8.GetString(bytes,0,total)); }
        }
      } catch(TaskCanceledException){return "network_timeout";} catch{return "network_error";}
    }
    public static string Result(string value) {
      try {var r=Json.Read<Dictionary<string,object>>(value);object code;if(r==null || !r.TryGetValue("errcode",out code) || !(code is int))return "unexpected_response";return (int)code==0?"":"wecom_"+code;}catch{return "unexpected_response";}
    }
  }
  public sealed class Engine {
    public Config Config;
    public State State;
    readonly ITransport transport;
    public Engine(Config config,ITransport transport) {
      this.Config=config;this.transport=transport;
      State=File.Exists(Files.At("state.json"))?Json.Read<State>(File.ReadAllText(Files.At("state.json"))):new State();
      if(State==null || State.Version!=1 || State.History==null || State.Outbox==null)throw new Exception("运行状态损坏，未开始发送，请查看日志");
      ResetDay(DateTime.Now);foreach(var d in State.Outbox.Where(x=>x.Status=="sending")){d.Status="failed";d.Error="delivery_unknown_after_restart";}DiscardOutsideScope();Save();
    }
    public void ResetDay(DateTime localNow) { string day=localNow.ToString("yyyy-MM-dd");if(State.Day!=day){State.Day=day;State.Today=0;} }
    public bool Allowed(Event e) {
      if(e.Provider=="deepseek")return Config.DeepSeekEnabled;
      if(Config.ExcludedThreads.Contains(e.Session))return false;
      var chat=State.Chats.FirstOrDefault(c=>c.Id==e.Session);if(chat!=null && chat.Kind=="secondary")return false;
      return Config.Scope=="all" || Config.Threads.Contains(e.Session) || Config.Projects.Any(p=>Within(e.Cwd,p));
    }
    public static bool Within(string path,string root) { try {string p=Path.GetFullPath(path).TrimEnd('\\','/'),r=Path.GetFullPath(root).TrimEnd('\\','/');return p.Equals(r,StringComparison.OrdinalIgnoreCase)||p.StartsWith(r+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);}catch{return false;} }
    public void Remember(Event e) {
      if(e.Provider=="deepseek")return;
      if(State.Chats.Any(c=>c.Id==e.Session))return;
      State.Chats.Insert(0,new Chat {Id=e.Session,Title=e.Project,Cwd=e.Cwd});if(State.Chats.Count>500)State.Chats.RemoveRange(500,State.Chats.Count-500);
    }
    public void Ingest(Event e) {
      if(e==null)return;State.LastEvent=e.At;Remember(e);
      if(State.Seen.Contains(e.Id)) {Log.Write("debug","event_duplicate",e.Kind);return;}
      State.Seen.Add(e.Id);if(State.Seen.Count>2000)State.Seen.RemoveRange(0,State.Seen.Count-2000);
      Log.Write("debug","event_received",e.Kind+" "+e.Session);
      if(e.Kind=="progress" || e.Kind=="resolved")State.Waiting.Remove(e.Session);
      if(e.Kind=="needs_input"||e.Kind=="paused"){State.Waiting[e.Session]=e.Kind;State.Outbox.RemoveAll(d=>d.Status=="pending"&&d.Event.Session==e.Session&&d.Event.Kind=="ended");}
      // Approval completion has no stable Hook; do not retain a wait that would hide the later Stop.
      if(e.Kind=="catalog" || e.Kind=="resolved")return;
      if(!Allowed(e)){Log.Write("debug","event_filtered",e.Kind);return;}
      if(!Config.Enabled){Log.Write("debug","event_paused",e.Kind);return;}
      if(e.Kind=="ended" && State.Waiting.ContainsKey(e.Session)) {Log.Write("debug","stop_waiting_not_completion");return;}
      if(e.Kind=="ended" || e.Kind=="interrupted") {
        if(State.Terminal.ContainsKey(e.Key))return;
        var old=State.Outbox.FirstOrDefault(d=>d.Event.Key==e.Key && new[]{"ended","interrupted"}.Contains(d.Event.Kind));
        if(old!=null) {if(e.Kind=="interrupted" && old.Status=="pending"){State.Outbox.Remove(old);}else return;}
      }
      Queue(e);
    }
    public string Render(Event e) {return Render(Config.Templates[e.Kind],e);}
    public static string Render(Template t,Event e) {
      string action=e.Kind=="needs_input"?"请回到原 Codex 会话回答。":e.Kind=="approval"?"请回到原 Codex 审批窗口核对并处理。":e.Kind=="test"?"这是发送器测试，不代表自动事件接入已验证。":"请到原 Codex 会话查看详情。";
      if(e.Provider=="deepseek")action="请到原 DeepSeek Harness 聊天查看本轮结果。";
      var values=new Dictionary<string,string>{{"event",Safe.Label(e.Kind)},{"project",Safe.Brief(e.Project,80)},{"summary",Safe.Brief(e.Summary,180)},{"session",e.Session},{"turn",e.Turn},{"time",new DateTimeOffset(DateTime.Parse(e.At).ToLocalTime()).ToString("yyyy-MM-dd HH:mm:ss zzz")},{"action",action}};
      foreach(string key in values.Keys.ToArray()){values[key]=Safe.Brief(values[key],600);if(t.Type=="markdown")values[key]=Safe.MarkdownValue(values[key]);}
      Func<string> compose=()=>Regex.Replace(t.Body,@"\{([^{}]+)\}",m=>values.ContainsKey(m.Groups[1].Value)?values[m.Groups[1].Value]:"");
      string body=compose();int limit=t.Type=="markdown"?4096:2048;
      if(t.Type=="markdown"&&Encoding.UTF8.GetByteCount(body)>limit){foreach(string key in values.Keys.ToArray())values[key]=Safe.Utf8(values[key],240);body=compose();if(Encoding.UTF8.GetByteCount(body)>limit)body=Regex.Replace(body,@"<[^>\r\n]*>","");}
      return Safe.Utf8(body,limit);
    }
    public void Queue(Event e) {
      if(State.Outbox.Count>=200){State.LastError="outbox_full";Log.Write("warn","outbox_full");return;}
      State.Outbox.Add(new Delivery {Event=e,Type=Config.Templates[e.Kind].Type,Body=Render(e),Next=DateTime.UtcNow.AddSeconds(e.Kind=="ended"||e.Kind=="interrupted"?4:0)});
    }
    public void Test() { var e=new Event {Id=Guid.NewGuid().ToString("N"),Kind="test",Project="Codex 消息通知",Session="本机测试",Summary="企微 Webhook 测试消息。",At=DateTime.UtcNow.ToString("o")};Queue(e);Save(); }
    public void Save() {Files.Atomic(Files.At("state.json"),Json.Write(State));}
    public int DiscardOutsideScope(){var removed=State.Outbox.Where(d=>d.Status!="sending"&&d.Event.Kind!="test"&&!Allowed(d.Event)).ToList();foreach(var d in removed){State.Outbox.Remove(d);foreach(var h in State.History.Where(h=>h.Id==d.Event.Id)){h.Status="cancelled";h.Error="scope_changed";}}if(removed.Count>0)Log.Write("info","queued_notifications_cancelled",removed.Count.ToString());return removed.Count;}
    public void ApplyConfig(Config config){Config=config;DiscardOutsideScope();Save();}
    public void Drain() {
      var events=new List<KeyValuePair<string,Event>>();
      foreach(string path in Directory.GetFiles(Files.At("queue"),"*.json").Take(500))try {if(new FileInfo(path).Length>16000)throw new Exception("oversize");var e=Json.Read<Event>(File.ReadAllText(path));if(e==null || !new[]{"codex","deepseek"}.Contains(e.Provider) || (e.Provider=="deepseek"&&e.Kind!="ended") || !new[]{"catalog","progress","needs_input","resolved","approval","ended","interrupted","paused"}.Contains(e.Kind))throw new Exception("shape");events.Add(new KeyValuePair<string,Event>(path,e));}catch{Log.Write("warn","queue_parse_failed");File.Delete(path);}
      foreach(var pair in events.OrderBy(p=>p.Value.Order)) {Ingest(pair.Value);Save();File.Delete(pair.Key);}
    }
    public async Task Tick() {
      ResetDay(DateTime.Now);Drain();if(DiscardOutsideScope()>0)Save();
      State.Attempts.RemoveAll(t=>DateTime.UtcNow-t>TimeSpan.FromSeconds(60));
      if(State.Attempts.Count>=18)return;
      if(State.Attempts.Count>0 && DateTime.UtcNow-State.Attempts.Last()<TimeSpan.FromSeconds(3.5))return;
      var d=State.Outbox.FirstOrDefault(x=>x.Status=="pending" && x.Next<=DateTime.UtcNow && (Config.Enabled||x.Event.Kind=="test"));if(d==null)return;
      string url;try {url=Config.Url;}catch{State.LastError="config_decrypt_failed";return;}
      if(String.IsNullOrEmpty(url)){State.LastError="webhook_empty";return;}
      if(!Safe.Url(url)){State.LastError="invalid_webhook";return;}
      if((d.Event.Kind=="ended"||d.Event.Kind=="interrupted") && State.Terminal.ContainsKey(d.Event.Key)){State.Outbox.Remove(d);Save();return;}
      d.Status="sending";d.Attempts++;State.Attempts.Add(DateTime.UtcNow);Save();var started=System.Diagnostics.Stopwatch.StartNew();Log.Write("debug","delivery_started",d.Event.Kind+" attempt "+d.Attempts);
      string result;try {result=await transport.Post(url,Json.Write(new Dictionary<string,object>{{"msgtype",d.Type},{d.Type,new{content=d.Body}}}));}catch{result="transport_error";}
      d.Error=result;State.LastError=result;Log.Write("debug","delivery_finished",d.Event.Kind+" elapsed_ms "+started.ElapsedMilliseconds);
      if(result=="") {d.Status="delivered";State.Today++;State.LastSend=DateTimeOffset.Now.ToString("o");if(d.Event.Kind=="ended"||d.Event.Kind=="interrupted")State.Terminal[d.Event.Key]=d.Event.Kind;Log.Write("info","delivery_ok",d.Event.Kind);}
      else if(d.Event.Kind!="test"&&!Allowed(d.Event)){d.Status="cancelled";d.Error="scope_changed";State.LastError="";Log.Write("info","sending_retry_cancelled_by_scope");}
      else {bool retry=new[]{"network_error","network_timeout","transport_error","http_429","http_500","http_502","http_503","wecom_45009"}.Contains(result);d.Status=retry && d.Attempts<3?"pending":"failed";d.Next=DateTime.UtcNow.AddSeconds(result=="wecom_45009"?60:Math.Pow(2,d.Attempts)*2);Log.Write("warn","delivery_failed",result);}
      State.History.RemoveAll(h=>h.Id==d.Event.Id);State.History.Insert(0,new HistoryItem {Id=d.Event.Id,At=DateTimeOffset.Now.ToString("o"),Kind=d.Event.Kind,Project=d.Event.Project,Session=d.Event.Session,Body=d.Body,Status=d.Status,Error=d.Error});if(State.History.Count>50)State.History.RemoveRange(50,State.History.Count-50);
      State.Outbox.RemoveAll(x=>x.Status=="delivered"||x.Status=="cancelled");if(State.Terminal.Count>1000){foreach(string k in State.Terminal.Keys.Take(State.Terminal.Count-1000).ToArray())State.Terminal.Remove(k);}Save();
    }
    public bool Retry(string id) {var d=State.Outbox.FirstOrDefault(x=>x.Event.Id==id && x.Status=="failed");if(d==null)return false;if(d.Event.Kind!="test"&&!Allowed(d.Event)){DiscardOutsideScope();Save();return false;}d.Status="pending";d.Attempts=0;d.Next=DateTime.UtcNow;Save();return true;}
  }
}
