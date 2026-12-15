using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal enum Mood { Neutral, Happy, Shy, Angry, Sad, Sleepy }

internal sealed class PetCanvas : FrameworkElement
{
    public static readonly string[] MoodNames = { "平静", "开心", "害羞", "生气", "难过", "困倦" };
    public const double CanvasHeight = 255;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly DispatcherTimer timer;
    private readonly VisualCollection layers;
    private const double CameraWidth = 4.25;
    private readonly Viewport3DVisual viewport;
    private readonly Transform3DGroup pose = new Transform3DGroup();
    internal static readonly string[] QualityNames={"节能 · 15 帧","标准 · 30 帧","精致 · 60 帧","游戏 · 8 帧"};
    internal int Quality=1, Mode;
    internal static readonly string[] ModeNames={"工作","散步陪伴","互动","睡眠"};
    internal double Side=1;
    internal Action<double> OnTravel;
    internal bool Talking;
    private string line;
    private double lineEnd;
    internal void Say(string value)
    {
        line=value;
        lineEnd=Seconds+Math.Max(5,Math.Min(14,value.Length*.2));
    }
    private void DrawLine(DrawingContext dc,double t)
    {
        if(String.IsNullOrEmpty(line) || t>lineEnd || Solo) return;
        var text=new FormattedText(line,System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,new Typeface("Microsoft YaHei UI"),11.5,Paint(22,43,71),1);
        text.MaxTextWidth=211;
        text.MaxLineCount=3;
        text.Trimming=TextTrimming.CharacterEllipsis;
        double w=Math.Min(211,text.Width)+20;
        var box=new Rect((256-w)*.5,249-text.Height-12,w,text.Height+12);
        dc.PushOpacity(Math.Min(1,(lineEnd-t)*2));
        dc.DrawRoundedRectangle(Paint(242,250,255,244),new Pen(Paint(122,193,229),.8),box,9,9);
        dc.DrawText(text,new Point(box.X+10,box.Y+5));
        dc.Pop();
    }
    internal bool Direct3D=true;
    internal string GraphicsError;
    internal bool Accelerated { get { return renderer!=null; } }
    private StudioRenderer renderer;
    private readonly DrawingVisual surface=new DrawingVisual();
    private readonly DrawingVisual overlay = new DrawingVisual();
    internal readonly InputBubbles Bubbles = new InputBubbles();
    private static readonly Lazy<BitmapSource> DogPhoto = new Lazy<BitmapSource>(LoadDogPhoto);
    private readonly Model3DGroup stage = new Model3DGroup();
    private readonly AxisAngleRotation3D yaw = new AxisAngleRotation3D(new Vector3D(0,1,0), 0);
    private readonly AxisAngleRotation3D pitch = new AxisAngleRotation3D(new Vector3D(1,0,0), 0);
    private readonly ModelVisual3D meshVisual = new ModelVisual3D();
    private readonly ModelVisual3D workspace = new ModelVisual3D();
    internal WorkRig Worker { get { return model.Worker; } }
    internal ArmSkin Skin { get { return model.Skin; } }
    internal bool Rigged { get { return model.Skin!=null; } }
    private Model3D photoSource;
    internal bool IsPhotoSkin { get { return photoSource!=null; } }
    public bool Solo { get; private set; }
    internal bool HideBubbles;
    internal void SetSolo(bool value)
    {
        EndDemo();
        if(OnTravel!=null) OnTravel(0);
        Solo=value;
        stage.Children.Remove(Desk.Shape);
        if (!value) stage.Children.Add(Desk.Shape);
        if(Rigged && Skin.FootShadow!=null)
        {
            stage.Children.Remove(Skin.FootShadow);
            if(!value) stage.Children.Add(Skin.FootShadow);
        }
        if (IsPhotoSkin)
        {
            stage.Children.Remove(model.Shape);
            if (!value && Rigged) stage.Children.Insert(0,model.Shape);
            meshVisual.Content=value ? photoSource : Rigged ? null : model.Shape;
        }
        Bubbles.Clear();
        ResetView();
    }
    private readonly Transform3DGroup avatarOrbit=new Transform3DGroup();
    private readonly AxisAngleRotation3D meshYaw = new AxisAngleRotation3D(new Vector3D(0,1,0),0);
    private readonly AxisAngleRotation3D meshPitch = new AxisAngleRotation3D(new Vector3D(1,0,0),0);
    private readonly ScaleTransform3D meshFit = new ScaleTransform3D();
    private PetModel model;
    private readonly WorkRig driver=new WorkRig();
    internal bool CanExpress { get { return (!HasMesh && (Worker==null || Worker.Human)) || (Rigged && Skin.HasFace); } }
    private double viewYaw, viewPitch;
    private BitmapSource picture;
    private Mood mood;

    internal readonly PetDesk Desk = new PetDesk();
    internal double Seconds { get { return clock.Elapsed.TotalSeconds; } }
    internal Point3D OnScreen(Point3D point) { return avatarOrbit.Transform(point); }
    internal double ViewYaw { get { return viewYaw; } }
    public BitmapSource Picture { get { return picture; } }
    public bool Puppy { get; private set; }
    public bool HasMesh { get; private set; }
    public Mood Expression { get { return mood; } set { mood = value; InvalidateVisual(); } }

    public PetCanvas()
    {
        viewport = new Viewport3DVisual {
            Camera = new OrthographicCamera(new Point3D(0,0,6), new Vector3D(0,0,-1), new Vector3D(0,1,0), CameraWidth)
                { NearPlaneDistance = 0.5, FarPlaneDistance = 12 }
        };
        Model3DGroup lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(129,127,132)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(191,181,165),new Vector3D(.60,-.85,-1)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(98,131,148),new Vector3D(-1,-.4,.62)));
        viewport.Children.Add(new ModelVisual3D { Content = lights });
        var center = new Point3D(0,-.08,.44);
        pose.Children.Add(new RotateTransform3D(yaw, center));
        pose.Children.Add(new RotateTransform3D(pitch, center));
        pose.Children.Add(new TranslateTransform3D(0,.19,0));
        workspace.Content=stage;
        workspace.Transform=pose;
        viewport.Children.Add(workspace);
        stage.Children.Add(Desk.Shape);
        var modelPose = new Transform3DGroup();
        var modelCenter = new Point3D(0,.54,.05);
        modelPose.Children.Add(new RotateTransform3D(meshYaw,modelCenter));
        modelPose.Children.Add(new RotateTransform3D(meshPitch,modelCenter));
        meshFit.CenterY = modelCenter.Y;
        meshFit.CenterZ = modelCenter.Z;
        modelPose.Children.Add(meshFit);
        modelPose.Children.Add(new TranslateTransform3D(0,.19,0));
        meshVisual.Transform = modelPose;
        viewport.Children.Add(meshVisual);
        layers = new VisualCollection(this) { viewport, overlay };
        Desk.InputPulse += ShowInputBubble;
        SetCharacter(null, HasDogPhoto);
        timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(25) };
        timer.Tick += delegate {
            double now=Seconds;
            UpdateScene(now);
            bool resting=now-Desk.LastInput>5 && demoFrame<0 && now-gestureStart>4 &&
                !IsMouseOver && !IsMouseCaptured && !Desk.HasInput && !Talking &&
                !(Rigged && Skin.Motion!=null && (Skin.Motion.Walk>0 || Skin.Motion.Returning));
            int rate=Quality==0?15:Quality==1?30:Quality==2?60:8;
            if(resting) rate=Math.Min(rate,Quality==0?10:15);
            double cost=!resting && (Quality==1 || Quality==2)?1000*(Seconds-now):0;
            var interval=TimeSpan.FromMilliseconds(Math.Max(4,Math.Round(1000.0/rate-cost)));
            if(timer.Interval!=interval) timer.Interval=interval;
        };
        IsVisibleChanged += delegate {
            timer.IsEnabled = IsVisible;
            if (!IsVisible)
            {
                StopRenderer();
                EndDemo();
                Desk.Release(Seconds);
                Bubbles.Clear();
            }
        };
        timer.IsEnabled = IsVisible;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public void SetCharacter(BitmapSource image, bool puppy, Model3D mesh = null, bool worker = false, bool human = false, bool photo = false, bool scholar = false)
    {
        StopRenderer();
        line=null;
        picture = puppy ? DogPhoto.Value : image;
        Puppy = puppy;
        HasMesh = mesh != null;
        photoSource=photo ? mesh : null;
        if(model!=null && Rigged && Skin.FootShadow!=null) stage.Children.Remove(Skin.FootShadow);
        if (model != null) stage.Children.Remove(model.Shape);
        ArmSkin binding=mesh==null ? null : LuffyMesh.Bind(mesh);
        if(binding!=null && binding.FittedHuman) photoSource=mesh;
        if(worker || human || scholar || binding!=null)
        {
            driver.Wear(human,scholar,binding);
            model=new PetModel(driver,binding);
        }
        else model=mesh==null ? new PetModel(picture,puppy) : new PetModel(mesh,photo);
        meshVisual.Content = HasMesh && !Rigged ? model.Shape : null;
        if (!HasMesh || Rigged) stage.Children.Insert(0, model.Shape);
        workspace.Transform=pose;
        avatarOrbit.Children.Clear();
        double pivot=binding!=null && binding.DeskAvatar ? -.19 : .54;
        meshFit.CenterY=pivot;
        var orbit=(Transform3DGroup)meshVisual.Transform;
        ((RotateTransform3D)orbit.Children[0]).CenterY=pivot;
        ((RotateTransform3D)orbit.Children[1]).CenterY=pivot;
        if(binding!=null && binding.DeskAvatar)
        {
            avatarOrbit.Children.Add(new TranslateTransform3D(0,-binding.CenterY,0));
            avatarOrbit.Children.Add(new RotateTransform3D(yaw));
            avatarOrbit.Children.Add(new RotateTransform3D(pitch));
            double s=binding.ViewScale;
            avatarOrbit.Children.Add(new ScaleTransform3D(s,s,s));
        }
        Desk.Theme(binding!=null && binding.Motion!=null ? binding.Motion.Name : null);
        Desk.SetArms(model);
        SetSolo(Solo && !Rigged);
    }

    private void ShowInputBubble(string id, string label, Point3D origin, double time)
    {
        if (Solo || HideBubbles || (Mode==3 && Rigged && Skin.Motion!=null)) return;
        if (id != null && Array.IndexOf(PetDesk.ModifierKeys, id) < 0)
        {
            var modifiers = new List<string>();
            foreach (string key in PetDesk.ModifierKeys)
            {
                if (!Desk.Held(key)) continue;
                Bubbles.Remove(key);
                string name = key.Substring(2);
                if (!modifiers.Contains(name)) modifiers.Add(name);
            }
            if (modifiers.Count != 0) label = string.Join(" + ", modifiers) + " + " + label;
        }
        Bubbles.Start(id, label, origin, time, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    internal static readonly bool HasDogPhoto =
        Assembly.GetExecutingAssembly().GetManifestResourceInfo("DogPhoto.jpg")!=null;

    private static BitmapSource LoadDogPhoto()
    {
        using (Stream original = Assembly.GetExecutingAssembly().GetManifestResourceStream("DogPhoto.jpg"))
        {
            BitmapSource image = BitmapDecoder.Create(original, BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad).Frames[0];
            image.Freeze();
            return image;
        }
    }

    protected override int VisualChildrenCount { get { return layers.Count; } }
    protected override Visual GetVisualChild(int index) { return layers[index]; }

    public void RotateView(double dx, double dy)
    {
        viewYaw = (viewYaw + dx * .85) % 360;
        viewPitch = Math.Max(HasMesh ? -82 : -64, Math.Min(HasMesh ? 74 : 38, viewPitch + dy * .65));
        if (Puppy)
        {
            viewYaw = Math.Max(-20, Math.Min(20, viewYaw));
            viewPitch = Math.Max(-11, Math.Min(12, viewPitch));
        }
        InvalidateVisual();
    }

    public void ResetView()
    {
        viewYaw = 0;
        viewPitch = 0;
        InvalidateVisual();
    }

    private double gestureStart=double.NegativeInfinity;
    internal void StartGesture()
    {
        EndDemo();
        gestureStart=Seconds;
        if(Rigged && Skin.Player!=null) Skin.Player.Greet(gestureStart);
    }

    private int demoFrame=-1;
    private double demoStart;
    internal void StartDemo()
    {
        if(Worker==null) return;
        gestureStart=double.NegativeInfinity;
        demoStart=Seconds;
        Desk.Release(demoStart);
        Bubbles.Clear();
        demoFrame=0;
    }
    private void EndDemo()
    {
        gestureStart=double.NegativeInfinity;
        if(demoFrame<0) return;
        demoFrame=-1;
        Desk.Release(Seconds);
        Bubbles.Clear();
    }
    private double InputTime()
    {
        double now=Seconds;
        if(timer.IsEnabled && (Quality==1 || Quality==2) && now-Desk.LastInput>5)
            timer.Interval=TimeSpan.FromMilliseconds(8);
        return now;
    }
    public void SetKey(string id, string label, bool down) { EndDemo(); Desk.Key(id,label,down,InputTime()); }
    public void MoveMouse(int dx, int dy) { if(demoFrame<0) { gestureStart=double.NegativeInfinity; Desk.Move(dx,dy,InputTime()); } }
    public void UpdateMouseButtons(int buttons) { if((buttons&5)!=0) EndDemo(); Desk.Buttons(buttons,InputTime()); }
    public void ScrollMouse(int delta) { EndDemo(); Desk.Scroll(delta,InputTime()); }

    internal void UpdateScene(double seconds,double? hover=null)
    {
        yaw.Angle = HasMesh && (!Rigged || !Solo) ? 0 : viewYaw + (Worker != null ? -9 : picture == null ? -15 : 0);
        pitch.Angle = HasMesh && (!Rigged || !Solo) ? 26 : viewPitch + (Worker!=null ? 28 : picture == null ? 28 : Puppy ? 25 : 20);
        bool avatar=Rigged && Skin.DeskAvatar;
        if(avatar && !Solo)
        {
            workspace.Transform=avatarOrbit;
            yaw.Angle=viewYaw;
            pitch.Angle=22+viewPitch;
        }
        else if (HasMesh && !Solo)
        {
            // Use the same orbit for both objects, keeping the original keyboard inclination.
            var orbit = (Transform3DGroup)meshVisual.Transform;
            if (workspace.Transform==pose)
            {
                var combined = new Transform3DGroup();
                combined.Children.Add(new RotateTransform3D(pitch,new Point3D(0,-.08,.44)));
                combined.Children.Add(orbit);
                workspace.Transform=combined;
            }
        }
        else if (workspace.Transform!=pose) workspace.Transform=pose;
        meshYaw.Angle = viewYaw;
        meshPitch.Angle = viewPitch;
        // Keep the raised foot and hair clear of the keyboard and viewport at steep angles.
        if (HasMesh)
        {
            double fit = 1 - Math.Min(Solo ? .20 : .31, Math.Abs(viewPitch) / (Solo ? 140 : 100));
            meshFit.ScaleX = meshFit.ScaleY = meshFit.ScaleZ = fit;
        }
        while(demoFrame>=0 && seconds>=demoStart+demoFrame*.05)
        {
            Desk.DemoFrame(demoFrame,demoStart+demoFrame*.05);
            if(++demoFrame==240) demoFrame=-1;
        }
        double since=seconds-gestureStart;
        double idle=since>=0 && since<3.5 ? 6.5+since : -1;
        if(demoFrame>100)
        {
            double elapsed=seconds-demoStart;
            idle=elapsed<8.8?18+elapsed-5:33+elapsed-8.8;
        }
        Mood shown=mood;
        if(Rigged && Skin.Motion!=null)
        {
            if(!Solo && demoFrame<0 && since>=3.5 && IsMouseOver && !IsMouseCaptured && ActualWidth>0 && ActualHeight>0)
            {
                var p=System.Windows.Input.Mouse.GetPosition(this);
                double x=(p.X/ActualWidth-.5)*4;
                if(p.Y<ActualHeight*.46 && Math.Abs(x)<1) hover=x;
            }
            var m=Skin.Motion;
            if(Mode==2 && !Solo && !hover.HasValue && IsVisible && !IsMouseCaptured)
            {
                var local=System.Windows.Input.Mouse.GetPosition(this);
                if(local.X>-ActualWidth && local.X<2*ActualWidth && local.Y>-ActualHeight && local.Y<ActualHeight)
                    hover=Math.Max(-1,Math.Min(1,(local.X/ActualWidth-.5)*1.5));
            }
            int live=Solo || demoFrame>=0 || since<3.5 ? 0 : Mode;
            double quiet=Desk.HasInput?0:Math.Max(0,seconds-Desk.LastInput);
            // A parked pointer should not prevent all future idle gestures.
            m.HoverX=IsVisible && quiet>9 ? null : hover;
            m.Talking=Talking;
            shown=m.Respond(seconds,live,quiet,mood,DateTime.Now.Hour);
            m.Travel(seconds,live,quiet);
            if(OnTravel!=null) OnTravel(m.Excursion);
            m.LookAhead*=Side;
            yaw.Angle+=m.Facing*Side*(m.Animal?29:CrewMotion.WalkYaw);
            pitch.Angle-=m.WalkPose*(m.Animal?11:19);
            bool visible=!Solo && m.Walk<.35 && !m.Napping;
            if(Skin.Player!=null && Skin.Player.Resting(seconds,idle>=0?idle:quiet)) visible=false;
            if(visible!=stage.Children.Contains(Desk.Shape))
            {
                if(visible) stage.Children.Add(Desk.Shape);
                else { stage.Children.Remove(Desk.Shape); Bubbles.Clear(); }
            }
            if(m.Napping) idle=0;
        }
        if(Rigged && Skin.Player!=null) Skin.Player.Cpu=!Direct3D || GraphicsError!=null;
        Desk.Animate(seconds,model,avatar && !Skin.HasFace ? Mood.Neutral : shown,idle);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        if(Direct3D && Rigged && (!Solo || (photoSource!=null && Skin.ProfileUV!=null)) && GraphicsError==null)
        {
            try
            {
                if(renderer==null) renderer=new StudioRenderer();
                double factor=!IsVisible ? 2 : Quality==2?1.8:Quality==1?1.24:1;
                int w=(int)Math.Ceiling(ActualWidth*factor),h=(int)Math.Ceiling(ActualHeight*factor);
                var bitmap=renderer.Render(Solo?photoSource:stage,Solo?meshVisual.Transform:workspace.Transform,
                    w,h,Quality==1 || Quality==2?4:1,Skin,Solo?viewYaw:yaw.Angle);
                if(layers[0]!=surface) { layers.Remove(viewport);layers.Insert(0,surface); }
                using(var dc=surface.RenderOpen()) dc.DrawImage(bitmap,new Rect(0,0,ActualWidth,ActualHeight));
            }
            catch(Exception ex)
            {
                GraphicsError=ex.ToString();
                StopRenderer();
                if(Skin.Player!=null) Skin.Player.ApplyCpu();
            }
        }
        else if(renderer!=null) StopRenderer();
        using (DrawingContext drawing = overlay.RenderOpen())
        {
            drawing.PushTransform(new ScaleTransform(ActualWidth/256,ActualHeight/CanvasHeight));
            Rect face = Puppy ? new Rect(Project(new Point3D(-.49,1.12,.16)),
                Project(new Point3D(.49,-.62,.16))) : Rect.Empty;
            if (HasMesh || Worker!=null || picture!=null && !Puppy)
                face=avatar && Skin.Motion!=null && Skin.Motion.Small ? new Rect(69,0,118,151) :
                    avatar ? new Rect(87,0,82,103) : new Rect(80,25,96,78);
            Bubbles.Draw(drawing, Project, face, seconds);
            DrawLine(drawing,seconds);
            drawing.Pop();
        }
    }

    internal void StopRenderer()
    {
        if(renderer==null) return;
        if(layers[0]==surface) { layers.Remove(surface); layers.Insert(0,viewport); }
        using(surface.RenderOpen()) {}
        renderer.Dispose();
        renderer=null;
    }

    private Point Project(Point3D local)
    {
        Point3D point = workspace.Transform.Transform(local);
        double scale = 256 / CameraWidth;
        double yScale = ActualWidth * CanvasHeight / (ActualHeight * CameraWidth);
        return new Point(128 + point.X*scale, CanvasHeight/2 - point.Y*yScale);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        viewport.Viewport = new Rect(0,0,ActualWidth,ActualHeight);
    }

    // Keep gaps between the pet and devices available for dragging.
    protected override HitTestResult HitTestCore(PointHitTestParameters target)
    {
        double x = target.HitPoint.X / ActualWidth, y = target.HitPoint.Y / ActualHeight;
        return x >= .06 && x <= .94 && y >= .07 && y <= .91
            ? new PointHitTestResult(this, target.HitPoint) : null;
    }

    internal static Brush Paint(byte r, byte g, byte b, byte alpha = 255)
    {
        SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(alpha,r,g,b));
        brush.Freeze();
        return brush;
    }
}
