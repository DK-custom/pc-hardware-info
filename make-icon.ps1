# Рисует варианты значка: icons\A..D.ico и icons\variants.png. Выбранный: .\make-icon.ps1 -Use A
param([ValidateSet('A','B','C','D')][string]$Use)
$ErrorActionPreference = 'Stop'
Add-Type -ReferencedAssemblies System.Drawing @"
using System; using System.Collections.Generic; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.IO;
public static class Ico {
  static GraphicsPath RR(float x,float y,float w,float h,float r){ var p=new GraphicsPath(); r*=2; p.AddArc(x,y,r,r,180,90); p.AddArc(x+w-r,y,r,r,270,90); p.AddArc(x+w-r,y+h-r,r,r,0,90); p.AddArc(x,y+h-r,r,r,90,90); p.CloseFigure(); return p; }
  static Color C(int v){ return Color.FromArgb(255,(v>>16)&255,(v>>8)&255,v&255); }
  static void Box(Graphics g,float x,float y,float w,float h,float r,int a,int b){ using(var p=RR(x,y,w,h,r)) using(var br=new LinearGradientBrush(new RectangleF(x-1,y-1,w+2,h+2),C(a),C(b),60f)) g.FillPath(br,p); }
  static void Pins(Graphics g,float x,float y,float s,int n,float t,float len,int a,int b){
    float step=s/n; for(int i=0;i<n;i++){ float o=step*(i+.5f)-t/2;
      Box(g,x+o,y-len,t,s+2*len,t/3,a,b); Box(g,x-len,y+o,s+2*len,t,t/3,a,b); } }
  static void Draw(Graphics g,string v,int size){
    bool small=size<32; int n=small?3:4; float t=small?22:16;
    if(v=="A"){            // чип со списком характеристик
      Pins(g,44,44,168,n,t,34,0x9CC9F5,0x6AA5E0); Box(g,40,40,176,176,30,0x2B8CF0,0x0B4FB3);
      if(small){ Box(g,76,82,104,24,8,0xFFFFFF,0xFFFFFF); Box(g,76,132,104,24,8,0xFFFFFF,0xFFFFFF); }
      else for(int i=0;i<3;i++){ Box(g,72,80+i*38,20,20,6,0x8FE3FF,0x8FE3FF); Box(g,104,80+i*38,i==1?56:80,20,8,0xFFFFFF,0xFFFFFF); } }
    if(v=="B"){            // чип под лупой
      Pins(g,34,34,136,n==4?3:2,t,26,0x8FDCD0,0x5DB8AA); Box(g,30,30,144,144,24,0x18A999,0x0B6B66);
      if(!small) Box(g,62,62,56,56,10,0x7FE8D8,0x4CC9B6);
      using(var p=new Pen(C(0xF2A93B),small?44:36){StartCap=LineCap.Round,EndCap=LineCap.Round}) g.DrawLine(p,194,194,226,226);
      using(var b=new SolidBrush(C(0xDDF6FF))) g.FillEllipse(b,92,92,112,112);
      using(var p=new Pen(C(0xFFFFFF),small?26:20)) g.DrawEllipse(p,92,92,112,112);
      using(var p=new Pen(C(0x23424A),small?12:8)) g.DrawEllipse(p,80,80,136,136);
      Box(g,122,122,52,52,8,0x18A999,0x0B6B66); }
    if(v=="C"){            // монитор с чипом
      Box(g,104,186,48,36,4,0x8D86C9,0x6C64AE); Box(g,72,214,112,20,10,0xB5AEEB,0x8D86C9);
      Box(g,14,26,228,168,24,0x8B7BF2,0x4A35B8); Box(g,32,44,192,132,12,0x251C5C,0x18113F);
      Pins(g,96,78,64,small?2:3,small?16:10,small?20:18,0xB5AEEB,0xB5AEEB); Box(g,92,74,72,72,12,0xD9D3FF,0xA496FF); }
    if(v=="D"){            // модуль памяти
      Box(g,10,62,236,120,16,0x35B46A,0x137A45);
      int c=small?3:4; float w=small?48:38, s=(212f-c*w)/(c-1); for(int i=0;i<c;i++) Box(g,22+i*(w+s),84,w,56,6,0x1E2A2F,0x0F1719);
      int k=small?5:9; float pw=212f/k; for(int i=0;i<k;i++) if(i!=k/2) Box(g,22+i*pw+pw*.14f,160,pw*.72f,38,3,0xFFD46B,0xE0A020); }
  }
  public static Bitmap Render(string v,int size){
    var b=new Bitmap(size,size,PixelFormat.Format32bppArgb); using(var g=Graphics.FromImage(b)){ g.SmoothingMode=SmoothingMode.AntiAlias; g.PixelOffsetMode=PixelOffsetMode.HighQuality; g.ScaleTransform(size/256f,size/256f); Draw(g,v,size);} return b; }
  public static void Save(string v,string file){
    int[] ss={16,20,24,32,40,48,64,128,256}; var png=new List<byte[]>();
    foreach(int s in ss) using(var b=Render(v,s)) using(var m=new MemoryStream()){ b.Save(m,ImageFormat.Png); png.Add(m.ToArray()); }
    using(var w=new BinaryWriter(File.Create(file))){ w.Write((short)0); w.Write((short)1); w.Write((short)ss.Length); int off=6+16*ss.Length;
      for(int i=0;i<ss.Length;i++){ w.Write((byte)(ss[i]&255)); w.Write((byte)(ss[i]&255)); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write(png[i].Length); w.Write(off); off+=png[i].Length; }
      foreach(var p in png) w.Write(p); } }
  public static void Sheet(string file){
    string[] v={"A","B","C","D"}, name={"A. Чип и список","B. Чип под лупой","C. Монитор с чипом","D. Модуль памяти"}; int cw=240;
    using(var b=new Bitmap(cw*4,440)) using(var g=Graphics.FromImage(b)) using(var f=new Font("Segoe UI",11)){
      g.Clear(C(0x202020)); g.FillRectangle(Brushes.White,0,320,cw*4,120); g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAlias;
      for(int i=0;i<4;i++){ g.DrawString(name[i],f,Brushes.White,i*cw+36,14);
        using(var x=Render(v[i],160)) g.DrawImage(x,i*cw+40,50,160,160);
        foreach(int y in new[]{240,350}){ int px=i*cw+40; foreach(int s in new[]{48,32,24,16}){ using(var x=Render(v[i],s)) g.DrawImage(x,px,y+(48-s)/2,s,s); px+=s+14; } } }
      b.Save(file,ImageFormat.Png); } }
}
"@
$dir = "$PSScriptRoot\icons"
[void][IO.Directory]::CreateDirectory($dir)
foreach ($v in 'A','B','C','D') { [Ico]::Save($v, "$dir\$v.ico") }
[Ico]::Sheet("$dir\variants.png")
if ($Use) { Copy-Item "$dir\$Use.ico" "$PSScriptRoot\app.ico" -Force; "Выбран значок $Use" }
