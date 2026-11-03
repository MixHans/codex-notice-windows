using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodexNotice;

sealed class DesktopFake : IVirtualDesktopManager {
  public HashSet<IntPtr> Current=new HashSet<IntPtr>();public List<IntPtr> Moved=new List<IntPtr>();public Guid Target;public int CheckError,MoveError;
  public int IsWindowOnCurrentVirtualDesktop(IntPtr w,out bool current){current=Current.Contains(w);return CheckError;}
  public int GetWindowDesktopId(IntPtr w,out Guid desktop){desktop=Target;return 0;}
  public int MoveWindowToDesktop(IntPtr w,ref Guid desktop){Moved.Add(w);Target=desktop;if(MoveError>=0)Current.Add(w);return MoveError;}
}
static class WindowsTests {
  public static void Run(Action<bool,string> check){
    var area=new Rectangle(-1920,0,1920,1040);var box=new Rectangle(-1800,50,590,585);
    check(WindowAccess.Clamp(box,area)==box,"visible_negative_monitor_position_kept");
    check(area.Contains(WindowAccess.Clamp(new Rectangle(2500,100,590,585),area)),"removed_monitor_full_window_recovered");
    check(area.Contains(WindowAccess.Clamp(new Rectangle(-50,-100,590,585),area)),"partial_title_and_body_clamped");
    check(WindowAccess.Clamp(new Rectangle(0,0,4000,3000),area)==area,"oversize_window_fits_small_workarea");
    var one=new IntPtr(1);var two=new IntPtr(2);var desktop=Guid.NewGuid();int anchors=0;var fake=new DesktopFake();
    check(WindowAccess.MoveToCurrent(new[]{one,two},fake,()=>{anchors++;return desktop;})&&fake.Moved.SequenceEqual(new[]{one,two})&&fake.Target==desktop&&anchors==1,"desktop_moves_owner_and_modal_once");
    check(WindowAccess.MoveToCurrent(new[]{one,two},fake,()=>{throw new Exception("unexpected anchor");}),"current_desktop_no_anchor_or_move");
    fake=new DesktopFake();check(!WindowAccess.MoveToCurrent(new[]{one},fake,()=>Guid.Empty)&&fake.Moved.Count==0,"unknown_desktop_never_moves_window");
    fake=new DesktopFake {MoveError=unchecked((int)0x80070005)};check(!WindowAccess.MoveToCurrent(new[]{one},fake,()=>desktop),"desktop_move_failure_reported");
    fake=new DesktopFake {CheckError=unchecked((int)0x80004005)};check(!WindowAccess.MoveToCurrent(new[]{one},fake,()=>desktop)&&fake.Moved.Count==0,"desktop_query_failure_no_move");
    using(var form=new NoticeForm {StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(80,80,590,585)}){
      form.Show();Application.DoEvents();var normal=form.Bounds;form.WindowState=FormWindowState.Minimized;Application.DoEvents();Ui.Fit(form);check(form.WindowState==FormWindowState.Minimized&&form.RestoreBounds==normal,"display_change_preserves_minimized_restore_bounds");form.WindowState=FormWindowState.Normal;
      check(SendMessage(form.Handle,0x7f,IntPtr.Zero,IntPtr.Zero)!=IntPtr.Zero&&SendMessage(form.Handle,0x7f,new IntPtr(1),IntPtr.Zero)!=IntPtr.Zero,"caption_and_taskbar_have_explicit_icons");
      bool preserved=false,recovered=false,targeted=false;using(var dialog=new NoticeForm {StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(90,90,600,450)}){var input=new TextBox {Text="尚未保存的设置"};dialog.Controls.Add(input);dialog.Shown+=(s,e)=>dialog.BeginInvoke((Action)(()=>{try{dialog.Location=new Point(-30000,14000);WindowAccess.Bring(form);preserved=!IsWindowEnabled(form.Handle)&&input.Text=="尚未保存的设置";recovered=Screen.FromPoint(Cursor.Position).WorkingArea.Contains(dialog.Bounds);targeted=WindowAccess.ActivePopup(form)==dialog.Handle;}finally{dialog.Close();}}));dialog.ShowDialog(form);}
      check(preserved,"restore_keeps_modal_and_unsaved_input");check(recovered,"restore_recovers_active_modal_bounds");check(targeted,"restore_targets_active_modal");form.Hide();WindowAccess.Bring(form);check(form.Visible&&Screen.FromPoint(Cursor.Position).WorkingArea.Contains(form.Bounds),"hidden_window_returns_to_invoking_monitor");
    }
  }
  public static int Live(string output){object manager=null;string prior=Files.Root;string temp=Path.Combine(Path.GetTempPath(),"CodexNotice-测试-"+Guid.NewGuid().ToString("N"));try{Files.Root=temp;Files.Prepare();manager=WindowAccess.DesktopManager();var api=(IVirtualDesktopManager)manager;Guid current=WindowAccess.CurrentDesktop(api);if(current==Guid.Empty)throw new Exception("current_desktop_unknown");var ids=new HashSet<Guid>();EnumWindows((w,l)=>{Guid id;if(api.GetWindowDesktopId(w,out id)>=0&&id!=Guid.Empty)ids.Add(id);return true;},IntPtr.Zero);Guid other=ids.FirstOrDefault(id=>id!=current);bool moved=false,modalMoved=false;int monitorTrips=0;using(var form=new MainWindow(new Engine(new Config(),new Fake()),false) {Text="Codex 消息通知 · 窗口恢复自检",StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(80,80,590,585)}){form.Show();Application.DoEvents();WindowAccess.Bring(form);Application.DoEvents();var targetArea=Screen.FromPoint(Cursor.Position).WorkingArea;var baseline=form.Size;uint baselineDpi=GetDpiForWindow(form.Handle);var otherScreen=Screen.AllScreens.FirstOrDefault(screen=>screen.WorkingArea!=targetArea);if(otherScreen!=null)for(int trip=0;trip<3;trip++){form.Location=new Point(otherScreen.WorkingArea.Left+40,otherScreen.WorkingArea.Top+40);Application.DoEvents();WindowAccess.Bring(form);Application.DoEvents();if(!targetArea.Contains(form.Bounds)||GetDpiForWindow(form.Handle)!=baselineDpi||Math.Abs(form.Width-baseline.Width)>3||Math.Abs(form.Height-baseline.Height)>3)throw new Exception("mixed_dpi_monitor_roundtrip_changed_size: "+baseline+" -> "+form.Size);monitorTrips++;}if(other!=Guid.Empty){Marshal.ThrowExceptionForHR(api.MoveWindowToDesktop(form.Handle,ref other));bool wasCurrent;Marshal.ThrowExceptionForHR(api.IsWindowOnCurrentVirtualDesktop(form.Handle,out wasCurrent));if(wasCurrent)throw new Exception("test_window_did_not_leave_current_desktop");WindowAccess.Bring(form);bool now;Marshal.ThrowExceptionForHR(api.IsWindowOnCurrentVirtualDesktop(form.Handle,out now));moved=now;if(!moved)throw new Exception("test_window_not_recovered");using(var dialog=new NoticeForm {Text="未保存输入保留自检",Size=new Size(400,240)}){var input=new TextBox {Text="保留此输入"};dialog.Controls.Add(input);dialog.Shown+=(s,e)=>dialog.BeginInvoke((Action)(()=>{try{int result=api.MoveWindowToDesktop(form.Handle,ref other);WindowAccess.Bring(form);bool ownerNow,popupNow;modalMoved=result>=0&&api.IsWindowOnCurrentVirtualDesktop(form.Handle,out ownerNow)>=0&&ownerNow&&api.IsWindowOnCurrentVirtualDesktop(dialog.Handle,out popupNow)>=0&&popupNow&&input.Text=="保留此输入"&&!IsWindowEnabled(form.Handle);}finally{dialog.Close();}}));dialog.ShowDialog(form);}if(!modalMoved)throw new Exception("modal_group_not_recovered");}}
      File.WriteAllText(output,Json.Write(new{publicDesktopApi=true,discoveredDesktops=ids.Count,currentDesktopKnown=true,connectedMonitors=Screen.AllScreens.Length,mixedDpiMonitorRoundtrips=monitorTrips,crossDesktopRoundtrip=moved,modalRoundtrip=modalMoved,skipReason=other==Guid.Empty?"no_other_desktop_discovered":"",physicalMonitorUnplugTested=false,screenControlUsed=false}));return 0;
    }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}finally{if(manager!=null)Marshal.FinalReleaseComObject(manager);Files.Root=prior;if(Directory.Exists(temp))Directory.Delete(temp,true);}}
  delegate bool EnumWindow(IntPtr window,IntPtr data);
  [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr window);
  [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr window);
  [DllImport("user32.dll")]static extern bool EnumWindows(EnumWindow callback,IntPtr data);
  [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,int message,IntPtr w,IntPtr l);
}
