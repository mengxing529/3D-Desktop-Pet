using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

internal sealed class InputBubbles
{
    private const double PopAt = 1.30, DisappearAt = 1.50;
    private static readonly Typeface Font = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
        FontWeights.Bold, FontStretches.Normal);
    private static readonly LinearGradientBrush Glass = MakeGlass();
    private static readonly Pen Rim = new Pen(PetCanvas.Paint(184,251,255,229),.8);
    private static readonly Pen Aura = new Pen(PetCanvas.Paint(23,194,255,56),3.2);
    private static readonly Brush Shadow = PetCanvas.Paint(3,31,92,210);
    private readonly List<Bubble> items = new List<Bubble>();
    private readonly List<Rect> occupied = new List<Rect>();

    private static LinearGradientBrush MakeGlass()
    {
        var g = new LinearGradientBrush { StartPoint = new Point(.13,0), EndPoint = new Point(.84,1) };
        g.GradientStops.Add(new GradientStop(Color.FromRgb(185,255,255),0));
        g.GradientStops.Add(new GradientStop(Color.FromRgb(0,217,255),.24));
        g.GradientStops.Add(new GradientStop(Color.FromRgb(14,119,232),.63));
        g.GradientStops.Add(new GradientStop(Color.FromRgb(57,123,255),1));
        g.Freeze();
        return g;
    }

    private sealed class Bubble
    {
        public string Id, Label;
        public int Repeats;
        public Point3D Origin;
        public double Start, Width;
        public FormattedText Text;
    }
    public int Count { get { return items.Count; } }
    public int BurstCount(double now) { return items.FindAll(b => now-b.Start >= PopAt && now-b.Start < DisappearAt).Count; }
    public void Clear() { items.Clear(); }
    public void Remove(string id) { items.RemoveAll(b => b.Id == id); }
    public bool HasLabel(string label) { return items.Exists(b => b.Text.Text == label); }

    public void Start(string id, string label, Point3D origin, double seconds, double dpi)
    {
        Bubble old = items.FindLast(b => b.Id == id && b.Label == label && seconds-b.Start < .48);
        int repeats = old == null ? 1 : old.Repeats+1;
        if (old != null) items.Remove(old);
        string caption = repeats == 1 ? label : label + " ×" + repeats;
        var text = new FormattedText(caption, CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
            Font,caption.Length > 10 ? 11 : 12.5,Brushes.White,dpi);
        text.MaxTextWidth = 157;
        text.MaxLineCount = 1;
        text.Trimming = TextTrimming.CharacterEllipsis;
        if (items.Count >= 5) items.RemoveAt(0);
        items.Add(new Bubble { Id=id, Label=label, Repeats=repeats, Text=text, Origin=origin,
            Width=Math.Max(26,Math.Ceiling(text.Width)+13), Start=seconds });
    }

    internal static double Opacity(double age)
    {
        if (age < .12) return .85*Math.Max(0,age)/.12;
        if (age < .4) return .85;
        if (age < .9) return .85-.60*(age-.4);
        if (age < 1.3) return .55-.875*(age-.9);
        return Math.Max(0,1.5-age);
    }

    public void Draw(DrawingContext d, Func<Point3D, Point> project, Rect face, double now)
    {
        items.RemoveAll(b => now-b.Start >= DisappearAt);
        occupied.Clear();
        for (int i=items.Count-1;i>=0;i--)
        {
            Bubble b=items[i];
            double age=Math.Max(0, now-b.Start);
            Point source=project(b.Origin);
            double rise=1-Math.Pow(1-age/DisappearAt,2);
            double x=source.X+(source.X<128 ? -1 : 1)*(5+12*rise+2*Math.Sin(5*age));
            double y=source.Y-25-32*rise;
            Rect box=Place(x,y,b.Width,face);
            if (box.IsEmpty) continue;
            var center=new Point(box.X+box.Width/2, box.Y+10.5);
            double scale=.70+.30*Math.Min(1,age/.12)+.045*Math.Sin(Math.PI*Math.Min(1,age/.28));
            d.PushOpacity(Opacity(age));
            d.PushTransform(new ScaleTransform(scale,scale,center.X,center.Y));
            d.DrawRoundedRectangle(null,Aura,box,10.5,10.5);
            d.DrawRoundedRectangle(Glass,Rim,box,10.5,10.5);
            var point = new Point(center.X-b.Text.Width/2,center.Y-b.Text.Height/2-.55);
            var ink=b.Text.BuildGeometry(point);
            d.DrawGeometry(Brushes.White,new Pen(Shadow,1.05),ink);
            d.DrawText(b.Text,point);
            d.Pop();
            d.Pop();
            if (age >= PopAt)
            {
                double t=(age-PopAt)/.20;
                d.PushOpacity(.46*(1-t));
                for(int k=0;k<4;k++)
                    d.DrawEllipse(Glass,null,new Point(center.X+(k%2==0?1:-1)*(box.Width/2+5*t),
                        center.Y+(k<2?1:-1)*(4+7*t)),1.3-t,1.3-t);
                d.Pop();
            }
        }
    }

    private Rect Place(double x, double y, double w, Rect face)
    {
        for(int row=0; row<7; row++)
        {
            double top=Math.Max(3,Math.Min(231,y-10.5))+(row%2==1?-1:1)*((row+1)/2)*24;
            if (top<3 || top>231) continue;
            for(int i=0;i<17;i++)
            {
                double left=x-w/2+(i%2==1?-1:1)*((i+1)/2)*(w+3);
                Rect box=new Rect(Math.Max(3,Math.Min(253-w,left)),top,w,21);
                if ((!face.IsEmpty && box.IntersectsWith(face)) || occupied.Exists(r=>r.IntersectsWith(box))) continue;
                occupied.Add(box);
                return box;
            }
        }
        return Rect.Empty;
    }
}
