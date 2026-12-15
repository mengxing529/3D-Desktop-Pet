using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

// One per loaded GLB, shared by the desktop and the preview. The original stays frozen.
internal sealed class CrewFace
{
    private readonly BitmapSource atlas;
    private readonly Material original;
    private readonly string name;
    private readonly double x1,x2,y,w,h,mx,my,mw;
    private readonly Color skin;
    private Mood mode;
    private Material awake,blink;

    internal CrewFace(BitmapSource source,Material basis,string character)
    {
        name=character;
        atlas=source;
        original=awake=basis;
        // Visible eyelids and mouth centers, in pixels of the 1774 x 887 UV atlas.
        switch(name)
        {
            case "五档路飞": x1=348; x2=391.5; y=128; w=10.7; h=9.6; mx=370; my=155; mw=30; skin=Color.FromRgb(255,205,163); break;
            case "乔巴": x1=293.5; x2=405.5; y=362; w=25.5; h=25.5; mx=349; my=444; mw=45; skin=Color.FromRgb(223,169,115); break;
            case "索隆": x1=314; y=70.5; w=9; h=3.9; mx=331; my=96; mw=14; skin=Color.FromRgb(230,179,150); break;
            case "山治": x1=359; y=83; w=9.2; h=4; mx=376; my=105; mw=11; skin=Color.FromRgb(251,199,171); break;
            case "娜美": x1=349; x2=385; y=84; w=9.5; h=8.4; mx=368; my=108; mw=11; skin=Color.FromRgb(255,225,203); break;
            case "罗宾": x1=316; x2=352.5; y=87; w=9.4; h=5.9; mx=334; my=109; mw=10; skin=Color.FromRgb(238,202,187); break;
        }
    }

    internal float LipWeight(Point uv)
    {
        double u=(uv.X*1774-mx)/mw, v=(uv.Y*887-my)/w;
        return (float)(.041*Math.Exp(-u*u-v*v*.55)*Math.Tanh(v*2));
    }
    internal bool Calibrated { get { return w>0; } }
    internal Material Get(Mood mood,bool closed)
    {
        if(mode!=mood)
        {
            mode=mood;
            awake=mood==Mood.Neutral ? original : null;
            blink=null;
        }
        if(mood==Mood.Sleepy || mood==Mood.Happy) closed=true;
        if(closed) return blink ?? (blink=Paint(true));
        return awake ?? (awake=Paint(false));
    }

    private Material Paint(bool closed)
    {
        var visual=new DrawingVisual();
        using(var d=visual.RenderOpen())
        {
            d.DrawImage(atlas,new Rect(0,0,atlas.PixelWidth,atlas.PixelHeight));
            Eye(d,x1,-1,closed);
            if(x2>0) Eye(d,x2,1,closed);
            if(mode!=Mood.Neutral) Mouth(d);
        }
        var result=new RenderTargetBitmap(atlas.PixelWidth,atlas.PixelHeight,96,96,PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return LuffyMesh.Surface(result,true);
    }

    private static readonly Brush Ink=PetCanvas.Paint(64,32,33);
    private static void Arc(DrawingContext d,double x,double y,double width,double curve,double thickness)
    {
        var path=new StreamGeometry();
        using(var c=path.Open())
        {
            c.BeginFigure(new Point(x-width,y),false,false);
            c.QuadraticBezierTo(new Point(x,y+curve),new Point(x+width,y),true,true);
        }
        d.DrawGeometry(null,new Pen(Ink,thickness) { StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round },path);
    }

    private void Eye(DrawingContext d,double x,int side,bool closed)
    {
        if(closed)
        {
            var shade=Color.FromRgb((byte)(skin.R*.91),(byte)(skin.G*.86),(byte)(skin.B*.84));
            d.DrawEllipse(new LinearGradientBrush(shade,skin,90),null,new Point(x,y),w,h);
            bool joy=mode==Mood.Happy;
            Arc(d,x,y+(joy?.25:-.05)*h,w*.85,joy?-w*.93:h*.7,Math.Max(1.8,w*.21));
        }
        if(mode==Mood.Happy || mode==Mood.Shy)
        {
            var blush=new RadialGradientBrush(Color.FromArgb(mode==Mood.Shy?(byte)205:(byte)132,249,78,93),
                Color.FromArgb(0,255,99,108));
            d.DrawEllipse(blush,null,new Point(x+side*w*.27,y+h+w*.49),w*1.13,w*.52);
        }
        if(mode==Mood.Angry || mode==Mood.Sad)
        {
            double slope=mode==Mood.Angry?1:-1;
            var pen=new Pen(Ink,w*.29) { StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round };
            d.DrawLine(pen,new Point(x-side*w*.91,y-h*.8+w*.41*slope),
                new Point(x+side*w*.91,y-h*.8-w*.41*slope));
            if(mode==Mood.Sad)
            {
                var drop=new Point(x+side*w*.45,y+h+w*.36);
                d.DrawEllipse(PetCanvas.Paint(116,201,252,228),new Pen(Brushes.White,.7),drop,w*.25,w*.55);
                d.DrawEllipse(Brushes.White,null,drop,w*.11,w*.12);
            }
        }
    }

    private void Mouth(DrawingContext d)
    {
        bool grin=name=="五档路飞" || name=="乔巴";
        if(mode==Mood.Happy && grin) return;
        var cover=new SolidColorBrush(skin);
        if(grin)
        {
            // Cover the teeth only. Leave the scar and muzzle intact.
            bool fur=name=="乔巴";
            double top=fur?431:144, bottom=fur?466:169;
            var outline=new StreamGeometry();
            using(var c=outline.Open())
            {
                c.BeginFigure(new Point(mx-mw,top),true,true);
                c.QuadraticBezierTo(new Point(mx,top-3),new Point(mx+mw,top),true,true);
                c.BezierTo(new Point(mx+mw*.83,bottom+8),new Point(mx-mw*.83,bottom+8),
                    new Point(mx-mw,top),true,true);
            }
            d.DrawGeometry(cover,null,outline);
        }
        else d.DrawEllipse(cover,null,new Point(mx,my),mw+1,4.5);
        if(mode==Mood.Sleepy)
            d.DrawEllipse(PetCanvas.Paint(111,44,48),null,new Point(mx,my),w*.29,w*.38);
        else
        {
            double curve=mode==Mood.Happy?.93:mode==Mood.Shy?.42:mode==Mood.Sad?-.64:-.26;
            Arc(d,mx,my-curve*w*.18,mw*(grin?.54:.81),w*curve,Math.Max(1.65,w*.18));
        }
    }
}
