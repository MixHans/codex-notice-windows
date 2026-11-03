using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using CodexNotice;

static class PackageTests {
  static List<string> checks=new List<string>();
  static void Check(bool ok,string name){if(!ok)throw new Exception(name);checks.Add(name);}
  static bool Matches(Bitmap actual,int size){using(var expected=Art.Draw(size)){long diff=0;int pixels=0;for(int y=0;y<size;y++)for(int x=0;x<size;x++){var a=actual.GetPixel(x,y);var b=expected.GetPixel(x,y);diff+=Math.Abs(a.A-b.A);if(a.A>100&&b.A>100){diff+=Math.Abs(a.R-b.R)+Math.Abs(a.G-b.G)+Math.Abs(a.B-b.B);pixels+=3;}pixels++;}return diff/(double)pixels<3;}}
  [STAThread]static int Main(string[] args){try{string root=Path.GetFullPath(args[0]);string[] names={"CodexNotice.exe","CodexNotice-Setup-1.0.3-x64.exe","Uninstall.exe"};using(var preview=new Bitmap(630,190))using(var g=Graphics.FromImage(preview))using(var font=new Font("Segoe UI",10)){g.Clear(Color.FromArgb(247,249,251));for(int i=0;i<names.Length;i++){IntPtr large,small;Check(ExtractIconEx(Path.Combine(root,names[i]),0,out large,out small,1)==2&&large!=IntPtr.Zero&&small!=IntPtr.Zero,"embedded_icon_present_"+names[i]);try{using(var icon=Icon.FromHandle(large))using(var bitmap=icon.ToBitmap()){Check(bitmap.Width==32&&Matches(bitmap,32),"embedded_large_matches_mint_"+names[i]);g.DrawImage(bitmap,20+i*205,50);}using(var icon=Icon.FromHandle(small))using(var bitmap=icon.ToBitmap()){Check(bitmap.Width==16&&Matches(bitmap,16),"embedded_small_matches_mint_"+names[i]);g.DrawImage(bitmap,85+i*205,58);}g.DrawString(i==0?"Application":i==1?"Installer":"Uninstaller",font,Brushes.Black,20+i*205,20);}finally{if(large!=IntPtr.Zero)DestroyIcon(large);if(small!=IntPtr.Zero)DestroyIcon(small);}}g.DrawString("32 px + 16 px / extracted from executable resources",font,Brushes.DimGray,20,135);preview.Save(Path.Combine(root,"application-icons.png"),ImageFormat.Png);}
      byte[] ico=File.ReadAllBytes(Path.Combine(root,"app.ico"));Check(ico.SequenceEqual(File.ReadAllBytes(Path.Combine(root,"CodexNotice-1.0.3.ico"))),"shortcut_icon_identical_to_embedded_source");var setup=Assembly.LoadFile(Path.Combine(root,names[1]));using(var stream=setup.GetManifestResourceStream("payload"))using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){Check(zip.Entries.Count==5,"installer_contains_five_expected_files");foreach(var entry in zip.Entries)using(var from=entry.Open())using(var buffer=new MemoryStream()){from.CopyTo(buffer);Check(buffer.ToArray().SequenceEqual(File.ReadAllBytes(Path.Combine(root,entry.FullName))),"installer_payload_matches_"+entry.FullName);}}
      Console.WriteLine(Json.Write(new{passed=checks.Count,checks=checks,installedShortcutVisualChecked=false}));return 0;
    }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}}
  [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern uint ExtractIconEx(string file,int index,out IntPtr large,out IntPtr small,uint count);
  [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
}
