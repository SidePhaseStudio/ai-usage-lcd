$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies 'System.Drawing.Common','System.Drawing.Primitives','System.Private.Windows.GdiPlus','System.Private.Windows.Core','System.Collections' -TypeDefinition @'
using System;
using System.IO;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
public static class LcdIconGenerator
{
    static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath(); float d = r * 2;
        p.AddArc(x,y,d,d,180,90); p.AddArc(x+w-d,y,d,d,270,90);
        p.AddArc(x+w-d,y+h-d,d,d,0,90); p.AddArc(x,y+h-d,d,d,90,90); p.CloseFigure(); return p;
    }
    static void Fill(Graphics g, Color c, float x, float y, float w, float h, float r)
    { using(var p=Round(x,y,w,h,r)) using(var b=new SolidBrush(c)) g.FillPath(b,p); }
    public static Bitmap Draw(int size)
    {
        var bitmap = new Bitmap(size,size,PixelFormat.Format32bppArgb);
        using(var g=Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent); g.SmoothingMode=SmoothingMode.AntiAlias;
            g.ScaleTransform(size/256f,size/256f);
            Fill(g,Color.FromArgb(13,18,25),4,4,248,248,48);
            Fill(g,Color.FromArgb(172,188,207),27,44,202,146,17);
            Fill(g,Color.FromArgb(24,32,43),36,53,184,128,10);
            Fill(g,Color.FromArgb(46,57,72),48,67,75,98,6);
            Fill(g,Color.FromArgb(46,57,72),133,67,75,98,6);
            // Two subscription cards; chunky marks remain distinct at tray sizes.
            Fill(g,Color.FromArgb(96,216,185),59,80,53,22,4);
            Fill(g,Color.FromArgb(96,216,185),59,120,34,30,4);
            Fill(g,Color.FromArgb(230,166,119),144,80,53,22,4);
            Fill(g,Color.FromArgb(230,166,119),144,120,45,30,4);
            Fill(g,Color.FromArgb(172,188,207),115,187,26,24,3);
            Fill(g,Color.FromArgb(172,188,207),84,210,88,10,5);
        }
        return bitmap;
    }
    public static void Generate(string directory)
    {
        int[] sizes={16,20,24,32,40,48,64,128,256};
        var payloads=new List<byte[]>();
        foreach(int size in sizes)
        { using(var bitmap=Draw(size)) using(var stream=new MemoryStream()) { bitmap.Save(stream,ImageFormat.Png); payloads.Add(stream.ToArray()); } }
        using(var writer=new BinaryWriter(File.Create(Path.Combine(directory,"app.ico"))))
        {
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
            uint offset=(uint)(6+16*sizes.Length);
            for(int i=0;i<sizes.Length;i++)
            {
                writer.Write((byte)(sizes[i]==256?0:sizes[i])); writer.Write((byte)(sizes[i]==256?0:sizes[i]));
                writer.Write((byte)0); writer.Write((byte)0); writer.Write((ushort)1); writer.Write((ushort)32);
                writer.Write((uint)payloads[i].Length); writer.Write(offset); offset+=(uint)payloads[i].Length;
            }
            foreach(var payload in payloads) writer.Write(payload);
        }
        using(var bitmap=Draw(256)) bitmap.Save(Path.Combine(directory,"app-icon.png"),ImageFormat.Png);
    }
}
'@
[LcdIconGenerator]::Generate($PSScriptRoot)
Write-Output 'Generated multi-resolution app.ico and app-icon.png.'
