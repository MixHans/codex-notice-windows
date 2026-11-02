using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace CodexNotice {
  public sealed class Discovery {
    public string Path="",Version="",Error="",Hooks="尚未核对",Checked="";
    public int Trusted,Total;
    public List<Chat> Chats=new List<Chat>();
    public static string Find(string configured) {
      if(!String.IsNullOrWhiteSpace(configured)){if(System.IO.Path.IsPathRooted(configured)&&File.Exists(configured)&&System.IO.Path.GetFileName(configured).Equals("codex.exe",StringComparison.OrdinalIgnoreCase))return configured;throw new Exception("请选择已安装的实际 codex.exe");}
      foreach(var p in Process.GetProcessesByName("codex").OrderByDescending(x=>x.Id)){try {string path=p.MainModule.FileName;if(File.Exists(path))return path;}catch{}finally{p.Dispose();}}
      string root=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OpenAI","Codex","bin");
      if(Directory.Exists(root)){string result=Directory.GetDirectories(root).Select(d=>System.IO.Path.Combine(d,"codex.exe")).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();if(result!=null)return result;}
      foreach(string dir in (Environment.GetEnvironmentVariable("PATH")??"").Split(';')){try{string path=System.IO.Path.Combine(dir.Trim('"'),"codex.exe");if(File.Exists(path))return path;}catch{}}
      throw new Exception("未找到 Codex 引擎；启动已安装的桌面应用后重新检测，或在设置选择 codex.exe");
    }
    public static async Task<Discovery> Check(Config config) {
      var result=new Discovery {Checked=DateTimeOffset.Now.ToString("o")};
      try {
        result.Path=Find(config.CodexPath);
        using(var p=new Process {StartInfo=new ProcessStartInfo(result.Path,"--version"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}}){p.Start();var output=p.StandardOutput.ReadToEndAsync();if(!await Task.Run(()=>p.WaitForExit(5000))){p.Kill();throw new Exception("Codex 版本探测超时");}result.Version=Safe.Brief(await output,80);}
        using(var rpc=new Rpc(result.Path)) {
          await rpc.Start();
          var hooks=await rpc.Call("hooks/list",new{cwds=new[]{Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}});
          foreach(var group in Json.Rows(hooks.ContainsKey("data")?hooks["data"]:null)) foreach(var item in Json.Rows(Json.Obj(group).ContainsKey("hooks")?Json.Obj(group)["hooks"]:null)) {
            var h=Json.Obj(item);if(Json.S(h,"statusMessage")!=CodexNotice.Hooks.Marker)continue;result.Total++;if(h.ContainsKey("enabled")&&h["enabled"] is bool && (bool)h["enabled"] && new[]{"trusted","managed"}.Contains(Json.S(h,"trustStatus")))result.Trusted++;
          }
          result.Hooks=result.Total==0?"未接入 Hooks":result.Trusted+" / "+result.Total+" 项已信任";
          string cursor=null;
          for(int page=0;page<5;page++) {
            var rows=await rpc.Call("thread/list",new{limit=100,cursor=cursor});
            foreach(var item in Json.Rows(rows.ContainsKey("data")?rows["data"]:null)) {
              var t=Json.Obj(item);string id=Json.S(t,"id");if(!Regex.IsMatch(id,@"^[\w-]{1,120}$"))continue;
              result.Chats.Add(new Chat {Id=id,Title=Safe.Brief(Json.S(t,"name")!=""?Json.S(t,"name"):Json.S(t,"preview"),80),Cwd=Json.S(t,"cwd"),Kind=ThreadKind(t)});
            }
            cursor=Json.S(rows,"nextCursor");if(cursor=="")break;
          }
        }
        Log.Write("info","codex_discovery_ok",result.Version+"; "+result.Hooks);
      } catch(Exception e) {result.Error="无法完成公开协议检测；请查看 Codex 路径、版本和诊断。没有升级、降级或修改 Codex。";Log.Write("warn","codex_discovery_failed",e.Message);}
      return result;
    }
    public static string ThreadKind(Dictionary<string,object> thread) {object source;var details=Json.Obj(thread.TryGetValue("source",out source)?source:null);object sub;return Json.S(thread,"parentThreadId")!="" || (details.TryGetValue("subAgent",out sub)&&sub!=null)?"secondary":"unknown";}
  }
  public sealed class Rpc : IDisposable {
    readonly Process process;StreamWriter input; readonly Dictionary<int,TaskCompletionSource<Dictionary<string,object>>> pending=new Dictionary<int,TaskCompletionSource<Dictionary<string,object>>>();int sequence;
    public Rpc(string path){process=new Process {StartInfo=new ProcessStartInfo(path,"app-server"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8}};process.OutputDataReceived+=(s,e)=>Receive(e.Data);process.ErrorDataReceived+=(s,e)=>{};}
    public async Task Start(){process.Start();input=new StreamWriter(process.StandardInput.BaseStream,new UTF8Encoding(false)){NewLine="\n",AutoFlush=true};process.BeginOutputReadLine();process.BeginErrorReadLine();await Call("initialize",new{clientInfo=new{name="codex_notice",title="只读通知配置检查",version="1.0.0"},capabilities=new{experimentalApi=true}});input.WriteLine(Json.Write(new{method="initialized",@params=new{}}));}
    void Receive(string line){if(String.IsNullOrEmpty(line)||line.Length>2097152)return;try{var m=Json.Read<Dictionary<string,object>>(line);object id;if(!m.TryGetValue("id",out id)||!(id is int))return;TaskCompletionSource<Dictionary<string,object>> t;lock(pending){if(!pending.TryGetValue((int)id,out t))return;pending.Remove((int)id);}if(m.ContainsKey("error"))t.TrySetException(new Exception("公开协议请求失败"));else t.TrySetResult(Json.Obj(m.ContainsKey("result")?m["result"]:null));}catch{}}
    public async Task<Dictionary<string,object>> Call(string method,object args){Log.Write("debug","rpc_request",method);int id=Interlocked.Increment(ref sequence);var t=new TaskCompletionSource<Dictionary<string,object>>(TaskCreationOptions.RunContinuationsAsynchronously);lock(pending)pending[id]=t;input.WriteLine(Json.Write(new{id=id,method=method,@params=args}));if(await Task.WhenAny(t.Task,Task.Delay(8000))!=t.Task)throw new Exception("公开协议超时："+method);return await t.Task;}
    public void Dispose(){try{if(!process.HasExited){process.StandardInput.Close();if(!process.WaitForExit(1000))process.Kill();}}catch{}process.Dispose();}
  }
  public static class Hooks {
    public const string Marker="[CodexNotice passive notifications]";
    public static readonly string[] Events={"SessionStart","UserPromptSubmit","PermissionRequest","Stop","Interrupt"};
    const string Start="<!-- codex-notice:start -->",End="<!-- codex-notice:end -->";
    public static Dictionary<string,object> Merge(Dictionary<string,object> source,string command,bool removeOld) {
      var result=Json.Read<Dictionary<string,object>>(Json.Write(source));object hv;
      if(result.TryGetValue("hooks",out hv)&&!(hv is Dictionary<string,object>))throw new Exception("已有 hooks 结构无法安全合并");
      var all=Json.Obj(result.ContainsKey("hooks")?result["hooks"]:null);
      foreach(string name in all.Keys.ToArray()) {
        if(!(all[name] is object[] || all[name] is System.Collections.ArrayList))throw new Exception("已有事件结构无法安全合并");
        var groups=new List<object>();foreach(var v in Json.Rows(all[name])){var group=Json.Obj(v);if(!group.ContainsKey("hooks") || !(group["hooks"] is object[] || group["hooks"] is System.Collections.ArrayList))throw new Exception("已有 Hook 列表无法安全合并");var kept=Json.Rows(group["hooks"]).Where(h=>Json.S(Json.Obj(h),"statusMessage")!=Marker && !(removeOld && Json.S(Json.Obj(h),"statusMessage")=="[CodexWeCom native notifications]")).ToArray();if(kept.Length>0){group["hooks"]=kept;groups.Add(group);}}
        if(groups.Count>0)all[name]=groups.ToArray();else all.Remove(name);
      }
      if(command!=null)foreach(string name in Events){var groups=new List<object>(all.ContainsKey(name)?Json.Rows(all[name]):new object[0]);groups.Add(new{hooks=new[]{new{type="command",command=command,commandWindows=command,statusMessage=Marker,async=false,timeout=3}}});all[name]=groups.ToArray();}
      result["hooks"]=new SortedDictionary<string,object>(all,StringComparer.Ordinal);return result;
    }
    public static void Install(string exe,bool remove=false,bool migrate=false) {
      Directory.CreateDirectory(Files.Home);string path=Path.Combine(Files.Home,"hooks.json"),agents=Path.Combine(Files.Home,"AGENTS.md");
      string before=File.Exists(path)?File.ReadAllText(path):"",rules=File.Exists(agents)?File.ReadAllText(agents):"";
      string invoke="& '"+exe.Replace("'","''")+"' --hook";
      string command="powershell.exe -NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(invoke));
      string next=Json.Write(Merge(before==""?new Dictionary<string,object>():Json.Read<Dictionary<string,object>>(before),remove?null:command,migrate));
      string nextRules=Regex.Replace(rules,@"\r?\n?<!-- codex-notice:start -->[\s\S]*?<!-- codex-notice:end -->\r?\n?","");
      if(migrate)nextRules=Regex.Replace(nextRules,@"\r?\n?<!-- codex-wecom-native:start -->[\s\S]*?<!-- codex-wecom-native:end -->\r?\n?","");
      if(!remove)nextRules+="\n"+Start+"\n普通阻塞问题：先在原 Codex 聊天中显示完整问题，然后执行下列命令，仅发送企微提醒，立即返回，再照常使用 Codex 原生提问/选择工具。它不等待回答，不批准操作，不替换或隐藏原生表单。若当前入口尚未验证提问 Hook，则即使有提问工具也应执行；这是依赖模型的尽力而为补充。没有问题、密钥、命令正文随命令发送。所有阻塞问题回答完、继续工作之前，执行同一命令的 --input-resolved。通知失败不阻止原流程；不自动处理权限。\n\n& '"+exe.Replace("'","''")+"' --needs-input\n\n清除等待：\n& '"+exe.Replace("'","''")+"' --input-resolved\n"+End+"\n";
      BackupWrite(path,before,next);BackupWrite(agents,rules,nextRules);Log.Write("info",remove?"hooks_removed":"hooks_installed",migrate?"仅替换旧助手拥有的 Hook 和规则":"保留其他配置");
    }
    static void BackupWrite(string path,string before,string next){if(before==next)return;if(File.Exists(path)&&File.ReadAllText(path)!=before)throw new Exception("文件刚被修改，请重试，未覆盖");if(before!=""){string backup=Files.At("backups");Directory.CreateDirectory(backup);File.WriteAllText(Path.Combine(backup,Path.GetFileName(path)+"."+DateTime.UtcNow.ToString("yyyyMMddHHmmssfff")+".bak"),before,new UTF8Encoding(false));}Files.Atomic(path,next);}
  }
}
