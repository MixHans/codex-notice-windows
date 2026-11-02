using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CodexNotice {
  // Native paths follow the supplied mint arrow/inbox reference; small sizes omit decorative shading.
  public static class Art {
    public static readonly int[] Sizes={16,20,24,32,48,64,128,256};
    static readonly Lazy<byte[]> icons=new Lazy<byte[]>(Build);

    static GraphicsPath Round(float x,float y,float width,float height,float radius) {
      var path=new GraphicsPath();float d=radius*2;
      path.AddArc(x,y,d,d,180,90);path.AddArc(x+width-d,y,d,d,270,90);
      path.AddArc(x+width-d,y+height-d,d,d,0,90);path.AddArc(x,y+height-d,d,d,90,90);
      path.CloseFigure();return path;
    }
    public static Bitmap Draw(int size) {
      var bitmap=new Bitmap(size,size,PixelFormat.Format32bppArgb);
      using(var g=Graphics.FromImage(bitmap)) {
        g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.Transparent);
        g.ScaleTransform(size/16f,size/16f);
        using(var tile=Round(.5f,.5f,15,15,3.4f)) {
          if(size<48)using(var fill=new SolidBrush(Color.FromArgb(28,33,36)))g.FillPath(fill,tile);
          else using(var fill=new LinearGradientBrush(new PointF(1,1),new PointF(14,16),Color.FromArgb(52,59,63),Color.FromArgb(14,18,20)))g.FillPath(fill,tile);
          using(var edge=new Pen(Color.FromArgb(size<48?80:115,112,123,126),.15f))g.DrawPath(edge,tile);
        }
        g.TranslateTransform(.8f,.8f);g.ScaleTransform(.9f,.9f);
        using(var box=new GraphicsPath()) {
          box.AddLines(new[]{new PointF(5.35f,8.6f),new PointF(4.55f,8.6f),new PointF(3.1f,11.05f),new PointF(3.1f,12.25f)});
          box.AddBezier(3.1f,12.25f,3.1f,12.7f,3.4f,12.95f,3.9f,12.95f);
          box.AddLine(3.9f,12.95f,12.1f,12.95f);
          box.AddBezier(12.1f,12.95f,12.6f,12.95f,12.9f,12.7f,12.9f,12.25f);
          box.AddLines(new[]{new PointF(12.9f,12.25f),new PointF(12.9f,11.05f),new PointF(11.45f,8.6f),new PointF(10.65f,8.6f)});
          using(var pen=new Pen(Color.FromArgb(236,243,244),size<=24?1.15f:1.05f)) {
            pen.StartCap=LineCap.Round;pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
            if(size>=48)using(var shade=new LinearGradientBrush(new PointF(3,9),new PointF(13,14),Color.White,Color.FromArgb(176,196,199))) {pen.Brush=shade;g.DrawPath(pen,box);}
            else g.DrawPath(pen,box);
          }
        }
        using(var arrow=new GraphicsPath()) {
          arrow.AddPolygon(new[]{new PointF(8,3.15f),new PointF(4.9f,6.65f),new PointF(6.8f,6.12f),new PointF(6.8f,10.7f),new PointF(9.2f,10.7f),new PointF(9.2f,6.12f),new PointF(11.1f,6.65f)});
          if(size<48)using(var mint=new SolidBrush(Color.FromArgb(111,239,193)))g.FillPath(mint,arrow);
          else using(var mint=new LinearGradientBrush(new PointF(6,3),new PointF(9,11),Color.FromArgb(174,255,219),Color.FromArgb(27,178,132)))g.FillPath(mint,arrow);
        }
      }
      return bitmap;
    }
    static byte[] Build() {
      var frames=new List<byte[]>();foreach(int size in Sizes)using(var bitmap=Draw(size))using(var frame=new MemoryStream()){bitmap.Save(frame,ImageFormat.Png);frames.Add(frame.ToArray());}
      using(var buffer=new MemoryStream())using(var writer=new BinaryWriter(buffer)) {
        writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)Sizes.Length);
        uint offset=(uint)(6+16*Sizes.Length);
        for(int i=0;i<Sizes.Length;i++){writer.Write((byte)(Sizes[i]==256?0:Sizes[i]));writer.Write((byte)(Sizes[i]==256?0:Sizes[i]));writer.Write((byte)0);writer.Write((byte)0);writer.Write((ushort)1);writer.Write((ushort)32);writer.Write((uint)frames[i].Length);writer.Write(offset);offset+=(uint)frames[i].Length;}
        foreach(var frame in frames)writer.Write(frame);return buffer.ToArray();
      }
    }
    public static Icon Icon(int size=32) {
      if(size>=256)using(var bitmap=Draw(size)){IntPtr handle=bitmap.GetHicon();try{return (Icon)System.Drawing.Icon.FromHandle(handle).Clone();}finally{DestroyIcon(handle);}}
      using(var stream=new MemoryStream(icons.Value))using(var icon=new Icon(stream,size,size))return (Icon)icon.Clone();
    }
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr handle);
    public static void Export(string path) {
      string folder=Path.GetDirectoryName(Path.GetFullPath(path));Directory.CreateDirectory(folder);File.WriteAllBytes(path,icons.Value);
      foreach(int size in Sizes)using(var bitmap=Draw(size))bitmap.Save(Path.Combine(folder,"icon-"+size+".png"),ImageFormat.Png);
      using(var preview=new Bitmap(1040,390))using(var g=Graphics.FromImage(preview))using(var font=new Font("Segoe UI",10)) {
        g.Clear(Color.FromArgb(248,250,251));
        using(var dark=new SolidBrush(Color.FromArgb(28,32,38)))g.FillRectangle(dark,0,190,1040,200);
        int x=18;
        foreach(int size in Sizes) {
          using(var bitmap=Draw(size)) {int drawn=Math.Min(size,128);g.DrawImage(bitmap,new Rectangle(x+8,35,drawn,drawn));g.DrawImage(bitmap,new Rectangle(x+8,225,drawn,drawn));}
          g.DrawString(size+" px",font,Brushes.DimGray,x,12);g.DrawString(size+" px",font,Brushes.Silver,x,202);x+=size>=64?160:92;
        }
        preview.Save(Path.Combine(folder,"icons-preview.png"),ImageFormat.Png);
      }
    }
  }
}
