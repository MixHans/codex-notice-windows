using System;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace CodexNotice {
  public class NoticeForm : Form {
    Icon small,big;
    public NoticeForm(){Icon=Art.Icon(48);}
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);UpdateIcons();}
    protected override void OnShown(EventArgs e){Ui.Fit(this);base.OnShown(e);}
    protected override void OnActivated(EventArgs e){Ui.Fit(this);base.OnActivated(e);}
    void UpdateIcons(){int dpi=96;try{dpi=(int)GetDpiForWindow(Handle);if(dpi==0)dpi=96;}catch(EntryPointNotFoundException){}var oldSmall=small;var oldBig=big;small=Art.Icon(16*dpi/96);big=Art.Icon(32*dpi/96);SendMessage(Handle,0x80,IntPtr.Zero,small.Handle);SendMessage(Handle,0x80,new IntPtr(1),big.Handle);if(oldSmall!=null)oldSmall.Dispose();if(oldBig!=null)oldBig.Dispose();}
    protected override void WndProc(ref Message m){base.WndProc(ref m);if(m.Msg==0x2e0)UpdateIcons();}
    protected override void Dispose(bool disposing){var icon=Icon;base.Dispose(disposing);if(disposing){if(small!=null){small.Dispose();small=null;}if(big!=null){big.Dispose();big=null;}if(icon!=null)icon.Dispose();}}
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,int message,IntPtr w,IntPtr l);
  }

  [ComImport,Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  public interface IVirtualDesktopManager {
    [PreserveSig]int IsWindowOnCurrentVirtualDesktop(IntPtr window,[MarshalAs(UnmanagedType.Bool)]out bool current);
    [PreserveSig]int GetWindowDesktopId(IntPtr window,out Guid desktop);
    [PreserveSig]int MoveWindowToDesktop(IntPtr window,ref Guid desktop);
  }
  public static class WindowAccess {
    const string Marker="CodexNotice.MainWindow.1";
    sealed class DesktopAnchor : Form {
      public DesktopAnchor(){ShowInTaskbar=true;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;Bounds=new Rectangle(Cursor.Position,new Size(1,1));Opacity=0;}
      protected override bool ShowWithoutActivation {get{return true;}}
    }
    public static Rectangle Clamp(Rectangle bounds,Rectangle area){int w=Math.Max(1,Math.Min(bounds.Width,area.Width)),h=Math.Max(1,Math.Min(bounds.Height,area.Height));if(!area.IntersectsWith(bounds))return new Rectangle(area.Left+(area.Width-w)/2,area.Top+(area.Height-h)/2,w,h);return new Rectangle(Math.Max(area.Left,Math.Min(bounds.Left,area.Right-w)),Math.Max(area.Top,Math.Min(bounds.Top,area.Bottom-h)),w,h);}
    public static void Mark(IntPtr window,bool add){if(add)SetProp(window,Marker,new IntPtr(1));else RemoveProp(window,Marker);}
    public static bool SignalExisting(int message){for(int i=0;i<20;i++){IntPtr found=IntPtr.Zero;EnumWindows((w,l)=>{if(GetProp(w,Marker)==IntPtr.Zero)return true;found=w;return false;},IntPtr.Zero);if(found!=IntPtr.Zero){uint pid;GetWindowThreadProcessId(found,out pid);AllowSetForegroundWindow(pid);return PostMessage(found,message,IntPtr.Zero,IntPtr.Zero);}Thread.Sleep(50);}Log.Write("warn","window_activation_target_missing");return false;}
    static List<IntPtr> Family(Form root){var result=new List<IntPtr>{root.Handle};uint pid;uint thread=GetWindowThreadProcessId(root.Handle,out pid);EnumThreadWindows(thread,(w,l)=>{if(w!=root.Handle&&IsWindowVisible(w)&&OwnedBy(w,root.Handle))result.Add(w);return true;},IntPtr.Zero);return result.OrderBy(w=>Depth(w,root.Handle)).ToList();}
    static bool OwnedBy(IntPtr window,IntPtr root){for(int i=0;i<32&&window!=IntPtr.Zero;i++){if(window==root)return true;window=GetWindow(window,4);}return false;}
    static int Depth(IntPtr window,IntPtr root){int d=0;while(window!=root&&window!=IntPtr.Zero&&d<32){window=GetWindow(window,4);d++;}return d;}
    public static bool MoveToCurrent(IEnumerable<IntPtr> windows,IVirtualDesktopManager manager,Func<Guid> desktop){Guid target=Guid.Empty;bool ok=true;foreach(var window in windows){bool current;int hr=manager.IsWindowOnCurrentVirtualDesktop(window,out current);if(hr<0){ok=false;continue;}if(current)continue;if(target==Guid.Empty)target=desktop();if(target==Guid.Empty)return false;if(manager.MoveWindowToDesktop(window,ref target)<0)ok=false;}return ok;}
    public static IVirtualDesktopManager DesktopManager(){return (IVirtualDesktopManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")));}
    public static Guid CurrentDesktop(IVirtualDesktopManager manager){using(var anchor=new DesktopAnchor()){anchor.Show();Guid id;return manager.GetWindowDesktopId(anchor.Handle,out id)>=0?id:Guid.Empty;}}
    public static IntPtr ActivePopup(Form root){IntPtr current=root.Handle;for(int i=0;i<32;i++){IntPtr next=GetLastActivePopup(current);if(next==current||next==IntPtr.Zero||!OwnedBy(next,root.Handle)||!IsWindowVisible(next))break;current=next;}return current;}
    public static void Bring(Form root){var windows=Family(root);object manager=null;try{manager=DesktopManager();if(!MoveToCurrent(windows,(IVirtualDesktopManager)manager,()=>CurrentDesktop((IVirtualDesktopManager)manager)))Log.Write("warn","window_desktop_move_failed");}catch(COMException){Log.Write("warn","window_desktop_unavailable");}finally{if(manager!=null)Marshal.FinalReleaseComObject(manager);}
      Rectangle area=Screen.FromPoint(Cursor.Position).WorkingArea;root.Show();foreach(var window in windows){var form=Control.FromHandle(window) as Form;if(form!=null){if(form.WindowState!=FormWindowState.Normal)form.WindowState=FormWindowState.Normal;Ui.Fit(form,area);}else FitNative(window,area);}IntPtr active=ActivePopup(root);BringWindowToTop(active);if(!SetForegroundWindow(active))Log.Write("info","window_foreground_not_granted");Log.Write("info","window_restored");}
    static void FitNative(IntPtr window,Rectangle? area){if(IsIconic(window))return;Rect r;if(!GetWindowRect(window,out r))return;var bounds=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);Rectangle work=area??Screen.FromRectangle(bounds).WorkingArea;var fit=Clamp(bounds,work);SetWindowPos(window,IntPtr.Zero,fit.X,fit.Y,0,0,0x15);if(!GetWindowRect(window,out r))return;fit=Clamp(Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom),work);SetWindowPos(window,IntPtr.Zero,fit.X,fit.Y,fit.Width,fit.Height,0x14);}
    public static void FitFamily(Form root){foreach(var window in Family(root)){var form=Control.FromHandle(window) as Form;if(form!=null)Ui.Fit(form);else FitNative(window,null);}}
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int Left,Top,Right,Bottom;}
    delegate bool EnumWindow(IntPtr window,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumWindows(EnumWindow callback,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint thread,EnumWindow callback,IntPtr data);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool SetProp(IntPtr window,string name,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetProp(IntPtr window,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr RemoveProp(IntPtr window,string name);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")]static extern IntPtr GetLastActivePopup(IntPtr window);
    [DllImport("user32.dll")]static extern bool BringWindowToTop(IntPtr window);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,int message,IntPtr w,IntPtr l);
  }
}
