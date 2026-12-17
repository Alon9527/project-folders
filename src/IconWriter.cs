using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
class IconWriter
{
    static GraphicsPath Rounded(int x, int y, int w, int h, int r)
    {
        var p = new GraphicsPath();
        p.AddArc(x,y,2*r,2*r,180,90);
        p.AddArc(x+w-2*r,y,2*r,2*r,270,90);
        p.AddArc(x+w-2*r,y+h-2*r,2*r,2*r,0,90);
        p.AddArc(x,y+h-2*r,2*r,2*r,90,90);
        p.CloseFigure();
        return p;
    }
    static byte[] Render(int size)
    {
        using(var b=new Bitmap(size,size,PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(b))
        using(var ms=new MemoryStream())
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.ScaleTransform(size/256f,size/256f);
            using(var back=new SolidBrush(Color.FromArgb(23,66,142)))
            using(var tab=Rounded(10,32,100,92,18))
            using(var body=Rounded(10,56,236,156,20))
            using(var face=Rounded(10,80,236,140,20))
            using(var blue=new LinearGradientBrush(new Point(0,79),new Point(10,222),Color.FromArgb(68,165,255),Color.FromArgb(21,93,222)))
            {
                g.FillPath(back,tab); g.FillPath(back,body);
                g.FillPath(blue,face);
                g.FillRectangle(Brushes.White,115,106,26,88);
                g.FillRectangle(Brushes.White,84,137,88,26);
            }
            b.Save(ms,ImageFormat.Png);
            return ms.ToArray();
        }
    }
    static void Main(string[] a)
    {
        int[] sizes={16,20,24,32,40,48,64,128,256};
        byte[][] images=Array.ConvertAll(sizes, Render);
        using(var f=new BinaryWriter(File.Open(a[0],FileMode.CreateNew,FileAccess.Write)))
        {
            f.Write((short)0); f.Write((short)1); f.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++)
            {
                f.Write((byte)sizes[i]); f.Write((byte)sizes[i]); f.Write((short)0);
                f.Write((short)1); f.Write((short)32); f.Write(images[i].Length);
                f.Write(offset); offset+=images[i].Length;
            }
            foreach(byte[] png in images) f.Write(png);
        }
    }
}
