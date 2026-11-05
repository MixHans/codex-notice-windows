using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Security.Principal;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.Win32;

[ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IShellLinkW {
  void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int count,IntPtr data,uint flags);
  void GetIDList(out IntPtr list);void SetIDList(IntPtr list);
  void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder text,int count);void SetDescription([MarshalAs(UnmanagedType.LPWStr)]string text);
  void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder text,int count);void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)]string text);
  void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder text,int count);void SetArguments([MarshalAs(UnmanagedType.LPWStr)]string text);
  void GetHotkey(out short key);void SetHotkey(short key);void GetShowCmd(out int value);void SetShowCmd(int value);
  void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder path,int count,out int index);void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)]string path,int index);
  void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)]string path,uint reserved);void Resolve(IntPtr window,uint flags);void SetPath([MarshalAs(UnmanagedType.LPWStr)]string path);
}
static class Setup {
  static string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"AppData","Local","Programs","CodexNotice");
  static string Shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"Codex 消息通知.lnk");
  const string IconName="CodexNotice-1.0.5.ico";
  const string Key=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\CodexNotice";
  [STAThread]static void Main(string[] args){Application.EnableVisualStyles();bool quiet=Array.IndexOf(args,"/quiet")>=0,remove=Array.IndexOf(args,"/uninstall")>=0;
    #if UNINSTALLER
    remove=true;
    #endif
    try{bool first;using(var mutex=new Mutex(true,@"Local\CodexNotice-"+WindowsIdentity.GetCurrent().User.Value,out first)){if(!first)throw new Exception("请先从托盘退出 Codex 消息通知，再安装或卸载。");
      if(!quiet&&MessageBox.Show(remove?"卸载 Codex 消息通知？\n只移除本工具接入、程序和快捷方式，保留设置、历史和日志。":"安装 Codex 消息通知到当前用户目录？\n无需管理员，不附带或替换 Codex。首次接入需要你亲自审查 Hooks。","Codex 消息通知",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
      if(remove)Uninstall();else Install();
    }if(!quiet&&!remove&&MessageBox.Show("安装完成，是否打开设置？","Codex 消息通知",MessageBoxButtons.YesNo)==DialogResult.Yes)Process.Start(Path.Combine(Root,"CodexNotice.exe"));
    }catch(Exception e){Environment.ExitCode=1;if(!quiet)MessageBox.Show(e.Message,"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
  }
  static void Install(){Directory.CreateDirectory(Root);string stage=Path.Combine(Root,"stage-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stage);
    try{using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"))using(var archive=new ZipArchive(stream,ZipArchiveMode.Read))foreach(var entry in archive.Entries){string path=Path.GetFullPath(Path.Combine(stage,entry.FullName));if(!path.StartsWith(stage+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new Exception("安装包路径无效");Directory.CreateDirectory(Path.GetDirectoryName(path));if(entry.Name!="")entry.ExtractToFile(path);}
      if(!File.Exists(Path.Combine(stage,"CodexNotice.exe")))throw new Exception("安装包缺少程序");
      foreach(string path in Directory.GetFiles(stage)){string target=Path.Combine(Root,Path.GetFileName(path));if(File.Exists(target))File.Replace(path,target,null);else File.Move(path,target);}
      Link(Shortcut);Link(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Codex 消息通知.lnk"));
      string pinned=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
      if(Directory.Exists(pinned))foreach(string path in Directory.GetFiles(pinned,"*.lnk"))UpdatePinnedIcon(path);
      using(var key=Registry.CurrentUser.CreateSubKey(Key)){key.SetValue("DisplayName","Codex 消息通知");key.SetValue("DisplayVersion","1.0.5");key.SetValue("Publisher","xmy953538104");key.SetValue("DisplayIcon",Path.Combine(Root,IconName)+",0");key.SetValue("InstallLocation",Root);key.SetValue("UninstallString","\""+Path.Combine(Root,"Uninstall.exe")+"\" /uninstall");key.SetValue("NoModify",1);key.SetValue("NoRepair",1);}
      foreach(string name in new[]{"CodexNotice.exe","Uninstall.exe",IconName})RefreshIcon(Path.Combine(Root,name));
    }finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
  }
  static void Link(string path){object shortcut=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));try{var link=(IShellLinkW)shortcut;link.SetPath(Path.Combine(Root,"CodexNotice.exe"));link.SetWorkingDirectory(Root);link.SetDescription("轻量 Codex 企微 Webhook 通知 · xmy953538104");link.SetIconLocation(Path.Combine(Root,IconName),0);((IPersistFile)shortcut).Save(path,true);RefreshIcon(path);}finally{Marshal.FinalReleaseComObject(shortcut);}}
  static void UpdatePinnedIcon(string path){object shortcut=null;try{shortcut=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));((IPersistFile)shortcut).Load(path,0);var link=(IShellLinkW)shortcut;var target=new StringBuilder(32768);link.GetPath(target,target.Capacity,IntPtr.Zero,0);if(!String.Equals(target.ToString(),Path.Combine(Root,"CodexNotice.exe"),StringComparison.OrdinalIgnoreCase))return;link.SetIconLocation(Path.Combine(Root,IconName),0);((IPersistFile)shortcut).Save(path,true);RefreshIcon(path);}catch(COMException){}catch(IOException){}catch(UnauthorizedAccessException){}finally{if(shortcut!=null)Marshal.FinalReleaseComObject(shortcut);}}
  static void RefreshIcon(string path){SHChangeNotify(0x2000,0x2005,path,IntPtr.Zero);}
  [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern void SHChangeNotify(int change,uint flags,string path,IntPtr other);
  static void Uninstall(){string app=Path.Combine(Root,"CodexNotice.exe");if(File.Exists(app)){foreach(string command in new[]{"--uninstall-hooks","--uninstall-deepseek"})using(var p=Process.Start(new ProcessStartInfo(app,command){UseShellExecute=false,CreateNoWindow=true})){if(!p.WaitForExit(8000)||p.ExitCode!=0)throw new Exception("无法安全移除接入，未删除程序，请在设置中先停用接入。");}}
    foreach(string name in new[]{Shortcut,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Codex 消息通知.lnk")})if(File.Exists(name))File.Delete(name);
    using(var run=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true))if(run!=null)run.DeleteValue("CodexNotice",false);Registry.CurrentUser.DeleteSubKeyTree(Key,false);
    foreach(string name in new[]{"CodexNotice.exe","CodexNotice.exe.config","README.md","README-中文.md",IconName,"DeepSeekNotice-1.0.5.mjs"}){string path=Path.Combine(Root,name);if(File.Exists(path))File.Delete(path);}
    // The running 12 KB uninstaller is kept; no delayed shell deletion touches other directories.
  }
}
