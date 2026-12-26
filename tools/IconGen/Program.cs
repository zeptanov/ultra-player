using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class Program
{
    static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2f;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static Bitmap Render(int size)
    {
        // render at 4x for quality then downscale
        int ss = size * 4;
        using (var big = new Bitmap(ss, ss, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(big))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                float pad = ss * 0.04f;
                var rect = new RectangleF(pad, pad, ss - 2 * pad, ss - 2 * pad);
                using (var bg = RoundRect(rect, ss * 0.225f))
                using (var brush = new LinearGradientBrush(new RectangleF(0, 0, ss, ss), Color.FromArgb(0x74, 0x82, 0xFF), Color.FromArgb(0x4A, 0x57, 0xD6), 90f))
                    g.FillPath(brush, bg);
                // subtle top highlight line
                using (var hl = RoundRect(new RectangleF(rect.X + ss * 0.012f, rect.Y + ss * 0.012f, rect.Width - ss * 0.024f, rect.Height - ss * 0.024f), ss * 0.215f))
                using (var pen = new Pen(Color.FromArgb(40, 255, 255, 255), ss * 0.014f))
                    g.DrawPath(pen, hl);
                // play triangle (rounded), optically centered slightly right
                float cx = ss * 0.535f, cy = ss * 0.5f;
                float w = ss * 0.30f, h = ss * 0.36f;
                var pts = new[]
                {
                    new PointF(cx - w * 0.42f, cy - h * 0.5f),
                    new PointF(cx + w * 0.58f, cy),
                    new PointF(cx - w * 0.42f, cy + h * 0.5f),
                };
                using (var tri = new GraphicsPath())
                {
                    tri.AddPolygon(pts);
                    using (var pen = new Pen(Color.White, ss * 0.075f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawPath(pen, tri);
                }
            }
            var outp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g2 = Graphics.FromImage(outp))
            {
                g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g2.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g2.CompositingQuality = CompositingQuality.HighQuality;
                g2.Clear(Color.Transparent);
                g2.DrawImage(big, new Rectangle(0, 0, size, size), new Rectangle(0, 0, ss, ss), GraphicsUnit.Pixel);
            }
            return outp;
        }
    }

    static byte[] ToPng(Bitmap bmp)
    {
        using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
    }

    static byte[] ToDib(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var pix = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + (h - 1 - y) * data.Stride, pix, y * w * 4, w * 4);
        bmp.UnlockBits(data);
        // AND mask rows (padded to 32 bits), all zeros (alpha channel defines transparency)
        int maskStride = ((w + 31) / 32) * 4;
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(40); bw.Write(w); bw.Write(h * 2); bw.Write((short)1); bw.Write((short)32);
            bw.Write(0); bw.Write(w * h * 4 + maskStride * h); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
            bw.Write(pix);
            bw.Write(new byte[maskStride * h]);
            return ms.ToArray();
        }
    }

    static void Main(string[] args)
    {
        string outPath = args.Length > 0 ? args[0] : "ultra.ico";
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var images = new List<(int size, byte[] data, bool png)>();
        foreach (int s in sizes)
        {
            using (var bmp = Render(s))
            {
                if (s >= 256) images.Add((s, ToPng(bmp), true));
                else images.Add((s, ToDib(bmp), false));
            }
        }
        using (var fs = File.Create(outPath))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write((short)0); bw.Write((short)1); bw.Write((short)images.Count);
            int offset = 6 + 16 * images.Count;
            foreach (var img in images)
            {
                bw.Write((byte)(img.size >= 256 ? 0 : img.size));
                bw.Write((byte)(img.size >= 256 ? 0 : img.size));
                bw.Write((byte)0); bw.Write((byte)0);
                bw.Write((short)1); bw.Write((short)32);
                bw.Write(img.data.Length); bw.Write(offset);
                offset += img.data.Length;
            }
            foreach (var img in images) bw.Write(img.data);
        }
        Console.WriteLine("written " + outPath + " (" + new FileInfo(outPath).Length + " bytes)");
    }
}
