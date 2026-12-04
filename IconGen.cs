using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

class IconGen
{
    static void Main(string[] args)
    {
        string outPath = args.Length > 0 ? args[0] : "app.ico";
        int[] sizes = new int[] { 16, 32, 48, 64, 128, 256 };

        using (FileStream fs = new FileStream(outPath, FileMode.Create))
        using (BinaryWriter bw = new BinaryWriter(fs))
        {
            bw.Write((short)0);
            bw.Write((short)1);
            bw.Write((short)sizes.Length);

            byte[][] pngBuffers = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                using (Bitmap bmp = new Bitmap(sz, sz))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        g.Clear(Color.Transparent);

                        int pad = Math.Max(1, sz / 16);
                        Rectangle box = new Rectangle(pad, pad, sz - pad * 2, sz - pad * 2);

                        // Sharp dark CMD terminal square
                        using (SolidBrush bg = new SolidBrush(Color.FromArgb(6, 10, 6)))
                        {
                            g.FillRectangle(bg, box);
                        }

                        // Phosphor green terminal border
                        float borderW = Math.Max(1.5f, sz / 20f);
                        using (Pen border = new Pen(Color.FromArgb(0, 255, 65), borderW))
                        {
                            g.DrawRectangle(border, box);
                        }

                        // Top terminal titlebar strip on larger sizes
                        if (sz >= 32)
                        {
                            int barH = Math.Max(3, sz / 7);
                            using (SolidBrush barBg = new SolidBrush(Color.FromArgb(14, 42, 18)))
                            {
                                g.FillRectangle(barBg, box.X + 1, box.Y + 1, box.Width - 2, barH);
                            }
                        }

                        // Hacker prompt ">_" inside
                        float fontSize = sz * 0.42f;
                        using (Font font = new Font("Consolas", fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
                        using (SolidBrush green = new SolidBrush(Color.FromArgb(0, 255, 65)))
                        using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        {
                            RectangleF textRect = new RectangleF(box.X, box.Y + (sz >= 32 ? sz * 0.08f : 0), box.Width, box.Height);
                            g.DrawString(">_", font, green, textRect, sf);
                        }
                    }

                    using (MemoryStream ms = new MemoryStream())
                    {
                        bmp.Save(ms, ImageFormat.Png);
                        pngBuffers[i] = ms.ToArray();
                    }
                }
            }

            int offset = 6 + sizes.Length * 16;
            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                bw.Write((byte)(sz >= 256 ? 0 : sz));
                bw.Write((byte)(sz >= 256 ? 0 : sz));
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write((short)1);
                bw.Write((short)32);
                bw.Write(pngBuffers[i].Length);
                bw.Write(offset);
                offset += pngBuffers[i].Length;
            }

            for (int i = 0; i < sizes.Length; i++)
            {
                bw.Write(pngBuffers[i]);
            }
        }
        Console.WriteLine("app.ico successfully generated!");
    }
}
