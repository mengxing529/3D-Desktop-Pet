using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

internal sealed class PetDesk
{
    public readonly Model3DGroup Shape = new Model3DGroup();
    public event Action<string, string, Point3D, double> InputPulse;
    private readonly DiffuseMaterial Shell=new DiffuseMaterial(), Keys=new DiffuseMaterial(),
        Modifier=new DiffuseMaterial(), MouseBody=new DiffuseMaterial(), deck=new DiffuseMaterial();
    private static readonly Material Rail=Glow(0,169,227), LightKey = Glow(9,216,255), LightLeft = Glow(34,231,255), LightRight = Glow(55,135,255);
    private readonly AxisAngleRotation3D wheel = new AxisAngleRotation3D(new Vector3D(1,0,0),0);
    private double wheelAngle, wheelTime = -10, wheelDirection;
    internal double WheelAngle { get { return wheel.Angle; } }
    private readonly Dictionary<string, Control> layout = new Dictionary<string, Control>();
    private readonly Dictionary<string, Control> active = new Dictionary<string, Control>();
    private readonly Model3DGroup mouse = new Model3DGroup();
    private readonly TranslateTransform3D mousePosition = new TranslateTransform3D(MouseHomeX, 0, MouseHomeZ);
    private readonly Control leftButton, rightButton;
    private readonly GeometryModel3D[] trail = new GeometryModel3D[10];
    private readonly Point3D[] trailPoints = new Point3D[10];
    private readonly double[] trailTimes = new double[10];
    private Arm keyboardArm, mouseArm;
    private Control lastKey, modifier, previousKey;
    private double previousStroke=-10, lastPointer=-10;
    private int finger;
    private double mouseDownLeft=-10,mouseDownRight=-10;
    private double lastInput;
    internal double LastInput { get { return lastInput; } }
    internal bool HasInput { get { return active.Count>0 || leftButton.Held || rightButton.Held; } }
    private double lastKeystroke = -10;
    private double lastContact = -10;
    private Control contactKey;
    private double targetX, targetZ, offsetX, offsetZ, lastMove = -10, lastTrack = -10, lastFrame = -1;
    private int trailIndex;

    private const double Surface = -.86;
    private const double KeyboardY = -.738, KeyboardFront = -.02;
    private const double MouseHomeX = -1.02;
    private const double MouseY = -.69;
    private const double MouseHomeZ = .94;
    internal static readonly string[] ModifierKeys = {
        "L Ctrl", "R Ctrl", "L Alt", "R Alt", "L Shift", "R Shift", "L Win", "R Win"
    };

    internal void Theme(string name)
    {
        switch(name)
        {
            case "五档路飞": Palette(0xbfcde4,0x607aaa,0x8556bb,0xe6efff); break;
            case "索隆": Palette(0x142f2a,0x2e6252,0x71903c,0x59846e); break;
            case "山治": Palette(0x101522,0x293041,0xac7740,0x41465a); break;
            case "娜美": Palette(0xf2bc7b,0x276078,0xc36028,0x68c8c8); break;
            case "乔巴": Palette(0xc45678,0x824465,0x49719f,0xf092a8); break;
            case "罗宾": Palette(0x33233f,0x57416f,0x9d4367,0x795c8c); break;
            default: Palette(0x131c2f,0x2f3a52,0x213454,0x3a4c6b); break;
        }
    }

    private static Brush Tint(int rgb)
    {
        return PetCanvas.Paint((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
    }

    private void Palette(int shell,int cap,int mod,int mouseTint)
    {
        Shell.Brush=Tint(shell);
        Keys.Brush=Tint(cap);
        Modifier.Brush=Tint(mod);
        MouseBody.Brush=Tint(mouseTint);
        deck.Brush=Tint(0x101726);
    }

    public PetDesk()
    {
        Theme(null);
        Shape.Children.Add(Box(.54,-.803,1.08 + KeyboardFront,2.04,.099,1.09,Shell));
        Shape.Children.Add(Box(.54,-.825,1.08+KeyboardFront,2.053,.024,1.103,Rail));
        Shape.Children.Add(Box(.54,-.762,1.08+KeyboardFront,1.95,.022,1.003,deck));
        for (int i=0;i<3;i++) Shape.Children.Add(Box(-.318+.067*i,-.739,1.496,.043,.012,.025,i==0 ? LightLeft : Rail));

        AddRow(1.51, "Esc F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 F11 F12");
        AddRow(1.35, "Backtick 1 2 3 4 5 6 7 8 9 0 Minus Equal Backspace:1.4");
        AddRow(1.19, "Tab:1.35 Q W E R T Y U I O P LBracket RBracket Backslash");
        AddRow(1.03, "CapsLock:1.55 A S D F G H J K L Semicolon Quote Enter:1.65");
        AddRow(.87, "L_Shift:1.8 Z X C V B N M Comma Period Slash R_Shift:1.4 ↑");
        AddRow(.71, "L_Ctrl:1.3 L_Win L_Alt Space:4.4 R_Alt R_Win Menu R_Ctrl:1.2 ← ↓ →");

        for (int i = 0; i < trail.Length; i++)
        {
            trailTimes[i] = -10;
            trail[i] = PetModel.Ellipsoid(0,0,0,1,1,1,Rail);
            trail[i].Transform = new MatrixTransform3D(Matrix3D.Identity);
            Shape.Children.Add(trail[i]);
        }

        mouse.Transform = mousePosition;
        mouse.Children.Add(PetModel.Ellipsoid(0,-.787,-.026,.216,.075,.323,Shell));
        mouse.Children.Add(PetModel.Ellipsoid(0,-.785,-.026,.221,.052,.328,Rail));
        mouse.Children.Add(PetModel.Ellipsoid(0,-.739,-.078,.215,.132,.277,MouseBody));
        mouse.Children.Add(PetModel.Ellipsoid(0,-.66,-.153,.065,.025,.021,Rail));
        leftButton = new Control(mouse, .102, MouseY, .146, .183, .246, Keys, LightLeft, true);
        rightButton = new Control(mouse,-.102, MouseY, .146, .183, .246, Keys, LightRight, true);
        var scroll = new Model3DGroup();
        var turn = new Transform3DGroup();
        turn.Children.Add(new RotateTransform3D(wheel));
        turn.Children.Add(new TranslateTransform3D(0,-.641,.142));
        scroll.Transform = turn;
        scroll.Children.Add(PetModel.Ellipsoid(0,0,0,.039,.066,.066,Shell));
        for (int i=0;i<10;i++)
        {
            double a=i*Math.PI/5;
            scroll.Children.Add(PetModel.Ellipsoid(0,.061*Math.Cos(a),.061*Math.Sin(a),.026,.008,.008,i==0?LightLeft:Rail));
        }
        mouse.Children.Add(scroll);
        Shape.Children.Add(mouse);
    }

    public void SetArms(PetModel model)
    {
        Shape.Transform=model.Skin==null ? Transform3D.Identity : model.Skin.WorkArea;
        for(int i=0;i<trail.Length;i++) trailTimes[i]=double.NegativeInfinity;
        if (keyboardArm != null)
        {
            Shape.Children.Remove(keyboardArm.Shape);
            Shape.Children.Remove(mouseArm.Shape);
            keyboardArm = mouseArm = null;
        }
        if (model.Fur == null) return;
        keyboardArm = new Arm(model.Fur, model.Paw, .40);
        mouseArm = new Arm(model.Fur, model.Paw, -.40);
        Shape.Children.Add(keyboardArm.Shape);
        Shape.Children.Add(mouseArm.Shape);
    }

    public bool Held(string label) { Control key; return active.TryGetValue(label, out key) && key.Held; }
    public double KeyLift(string label) { Control key; return active.TryGetValue(label, out key) ? key.Lift : 0; }
    public bool LeftHeld { get { return leftButton.Held; } }
    public bool RightHeld { get { return rightButton.Held; } }
    public double LeftLift { get { return leftButton.Lift; } }
    public double RightLift { get { return rightButton.Lift; } }
    public Point MouseOffset { get { return new Point(offsetX, offsetZ); } }

    internal bool FingerOnKey(string id,Point3D p)
    {
        var key=layout[id];
        return Math.Abs(p.X-key.X)<.04 && Math.Abs(p.Z-key.Z)<.04 &&
            Math.Abs(p.Y-(KeyboardY+.033+key.Lift))<.032;
    }
    internal bool PalmOnMouse(Point3D p)
    {
        return Math.Abs(p.X-mousePosition.OffsetX)<.005 && Math.Abs(p.Z+.046-mousePosition.OffsetZ)<.005;
    }

    public void Key(string id, string label, bool down, double time)
    {
        Control control;
        if (!active.TryGetValue(id, out control))
        {
            if (!down) return;
            if (!layout.TryGetValue(id, out control))
            {
                int slot = 0;
                while (HasExtraAt(slot)) slot++;
                if(extraKeys.TryGetValue(slot,out control)) Shape.Children.Add(control.Shape);
                else extraKeys[slot]=control=new Control(Shape, .97 - (slot % 4) * .29, KeyboardY,
                    .52 + KeyboardFront - slot / 4 * .15, .275, .135, Modifier, LightKey) { ExtraSlot = slot };
            }
            active.Add(id, control);
        }
        lastInput=time;
        if (control.Change(down, time) && down)
        {
            lastContact=time;
            contactKey=control;
            if (Array.IndexOf(ModifierKeys,id)>=0) modifier=control;
            else
            {
                previousKey=lastKey;
                previousStroke=lastKeystroke;
                lastKey=control; lastKeystroke=time; finger^=1;
            }
            Emit(id, label, new Point3D(control.X, KeyboardY + .08, control.Z), time);
        }
    }

    private void Emit(string id, string label, Point3D location, double time)
    {
        if (InputPulse != null) InputPulse(id, label, Shape.Transform.Transform(location), time);
    }

    private readonly Dictionary<int,Control> extraKeys=new Dictionary<int,Control>();
    private bool HasExtraAt(int slot)
    {
        foreach (Control key in active.Values)
            if (key.ExtraSlot == slot) return true;
        return false;
    }

    public void Move(int dx, int dy, double time)
    {
        // The pet's right is negative X when viewed from the front. Forward is positive Z.
        targetX = Clamp(targetX - dx * .0040, -.215, .215);
        targetZ = Clamp(targetZ - dy * .0043, -.23, .23);
        lastPointer = lastMove = lastInput = time;
    }

    public void Buttons(int buttons, double time)
    {
        lastPointer=lastInput=time;
        if ((buttons & 1)!=0) mouseDownLeft=time;
        if ((buttons & 4)!=0) mouseDownRight=time;
        if ((buttons & 1) != 0 && leftButton.Change(true, time))
            Emit(null, "左键", mousePosition.Transform(new Point3D(leftButton.X, MouseY + .08, leftButton.Z)), time);
        if ((buttons & 4) != 0 && rightButton.Change(true, time))
            Emit(null, "右键", mousePosition.Transform(new Point3D(rightButton.X, MouseY + .08, rightButton.Z)), time);
        if ((buttons & 2) != 0) leftButton.Change(false, time);
        if ((buttons & 8) != 0) rightButton.Change(false, time);
    }

    public void Scroll(int delta,double time)
    {
        if(delta==0) return;
        wheelDirection = Math.Sign(delta);
        Emit(null,delta>0 ? "滚轮 ↑" : "滚轮 ↓",
            mousePosition.Transform(new Point3D(0,MouseY+.12,0)),time);
        wheelAngle += delta*.48;
        lastPointer = wheelTime = lastInput = time;
    }

    // Never send demonstration events to the OS.
    internal void DemoFrame(int frame,double time)
    {
        switch(frame)
        {
            case 3: Key("K","K",true,time); break;
            case 6: Key("K","K",false,time); break;
            case 11: Key("W","W",true,time); break;
            case 14: Key("W","W",false,time); break;
            case 20: Key("A","A",true,time); break;
            case 25: Key("A","A",false,time); Key("L","L",true,time); break;
            case 29: Key("L","L",false,time); break;
            case 47: Buttons(4,time); break;
            case 50: Buttons(8,time); break;
            case 54: Scroll(120,time); break;
            case 56: Buttons(1,time); break;
            case 59: Buttons(2,time); break;
            case 81: Key("L Ctrl","L Ctrl",true,time); break;
            case 82: Key("C","C",true,time); break;
            case 86: Key("C","C",false,time); Key("L Ctrl","L Ctrl",false,time); break;
        }
        if(frame>=30 && frame<=40) Move(-9,7,time);
        if(frame>=42 && frame<=49) Move(17,-14,time);
    }

    public void Release(double time)
    {
        previousKey=null;
        lastInput=time;
        foreach (Control key in active.Values) key.Change(false, time);
        leftButton.Change(false, time);
        rightButton.Change(false, time);
    }

    public void Animate(double time, PetModel model, Mood mood,double demoIdle=-1)
    {
        List<string> expired = null;
        foreach (KeyValuePair<string, Control> pair in active)
        {
            if (pair.Value.Animate(time)) continue;
            if (expired == null) expired = new List<string>();
            expired.Add(pair.Key);
        }
        if (expired != null)
            foreach (string id in expired)
            {
                Control key = active[id];
                if (key.ExtraSlot >= 0) Shape.Children.Remove(key.Shape);
                if (lastKey == key) lastKey = null;
                if (previousKey == key) previousKey = null;
                if (modifier==key) modifier=null;
                active.Remove(id);
            }

        leftButton.Animate(time);
        rightButton.Animate(time);
        double dt = lastFrame < 0 ? .033 : Math.Max(0, Math.Min(.1, time - lastFrame));
        lastFrame = time;
        if (time - lastMove > .17)
        {
            targetX *= Math.Exp(-dt * 7);
            targetZ *= Math.Exp(-dt * 7);
        }
        double follow = 1 - Math.Exp(-dt * 25);
        offsetX += (targetX - offsetX) * follow;
        offsetZ += (targetZ - offsetZ) * follow;
        mousePosition.OffsetX = MouseHomeX + offsetX;
        mousePosition.OffsetZ = MouseHomeZ + offsetZ;
        wheel.Angle += (wheelAngle-wheel.Angle)*follow;
        Track(time);

        double age = Math.Max(0, time - lastKeystroke);
        double nod = age / .115 * Math.Exp(1 - age / .115);
        double rollClick=Clamp((.27-time+mouseDownLeft)/.27,0,1)-Clamp((.27-time+mouseDownRight)/.27,0,1);
        double bob = model.Animate(time, mood, new Point(offsetX, offsetZ), nod,rollClick);
        if (model.Worker!=null)
        {
            Control main=lastKey;
            int mainFinger=finger;
            double mainAge=age,assistAge=0;
            Point3D? assist=null;
            // Use both hands for a fast run across the keyboard. Mouse input takes priority.
            if(main!=null && previousKey!=null && modifier==null && lastKeystroke-previousStroke<.30 &&
               time-lastPointer>.23 && !leftButton.Held && !rightButton.Held && age<.28 &&
               Math.Abs(main.X-previousKey.X)>.31)
            {
                Control other=previousKey;
                assistAge=time-previousStroke;
                if(main.X<other.X)
                {
                    main=previousKey; other=lastKey;
                    mainFinger=1-finger; mainAge=assistAge; assistAge=age;
                }
                assist=new Point3D(other.X+(mainFinger==0?.067:-.067),-.522+other.Lift,other.Z-.192);
            }
            var key=main==null ? new Point3D(.54,-.49,.61) :
                new Point3D(main.X+(mainFinger==0?.067:-.067),-.522+main.Lift,main.Z-.192);
            var pointer=new Point3D(mousePosition.OffsetX,-.546,mousePosition.OffsetZ-.046);
            Point3D? mod = modifier==null ? (Point3D?)null :
                new Point3D(modifier.X-.067,-.522+modifier.Lift,modifier.Z-.192);
            double roll=Math.Max(0,1-(time-wheelTime)/.22)*wheelDirection;
            if(model.Skin!=null && model.Skin.Motion!=null)
                model.Skin.Motion.HandsBusy=active.Count>0 || leftButton.Held || rightButton.Held ||
                    time-Math.Max(wheelTime,Math.Max(mouseDownLeft,mouseDownRight))<.36;
            if(model.Skin!=null && model.Skin.Player!=null)
            {
                var control=contactKey;
                double elapsed=time-lastContact;
                double still=HasInput?0:demoIdle>=0?demoIdle:time-lastInput;
                double yaw,pitch;
                model.Skin.Motion.Update(time,still,elapsed,key,pointer,Math.Abs(rollClick),roll,0,0,mood,ref bob,out yaw,out pitch);
                double hit=control==null?0:Clamp((elapsed-.02)/.065,0,1)*
                    (control.Held?1:Clamp((.26-elapsed)/.105,0,1));
                var target=control==null || (elapsed>.65 && !control.Held)
                    ?new Point3D(.54,KeyboardY,1.03):new Point3D(control.X,KeyboardY+control.Lift,control.Z);
                var aim=Shape.Transform.Transform(target);
                var mouseAim=Shape.Transform.Transform(new Point3D(mousePosition.OffsetX,MouseY,mousePosition.OffsetZ));
                // Keep the index finger against the rising keycap.
                hit*=1-Clamp((aim.Y-.105)/.039,0,1);
                model.Skin.Player.Update(time,model.Skin.Motion,aim,mouseAim,hit,
                    leftButton.Held ? 1 : Clamp((.18-time+mouseDownLeft)/.09,0,1),
                    rightButton.Held ? 1 : Clamp((.18-time+mouseDownRight)/.09,0,1),roll,
                    still);
                return;
            }
            model.Worker.Update(time,follow,key,pointer,mainAge,mainFinger,mod,
                leftButton.Held ? 1 : Clamp((.18-time+mouseDownLeft)/.09,0,1),
                rightButton.Held ? 1 : Clamp((.18-time+mouseDownRight)/.09,0,1),roll,
                HasInput ? 0 : demoIdle>=0 ? demoIdle : time-lastInput,
                mood,assist,assistAge,1-mainFinger);
        }
        if (keyboardArm == null) return;
        Point3D keyTarget = lastKey == null ? new Point3D(.54,-.68,.79 + KeyboardFront) :
            new Point3D(lastKey.X,-.68 + Math.Max(0,lastKey.Lift)*.18,lastKey.Z - .11);
        keyboardArm.Animate(keyTarget, bob, follow);
        mouseArm.Animate(new Point3D(mousePosition.OffsetX,-.60,mousePosition.OffsetZ - .15), bob, follow);
    }

    private void Track(double time)
    {
        if (time - lastMove < .11 && time - lastTrack >= .042)
        {
            trailPoints[trailIndex] = new Point3D(mousePosition.OffsetX - .12, Surface + .056, mousePosition.OffsetZ - .22);
            trailTimes[trailIndex] = time;
            trailIndex = (trailIndex + 1) % trail.Length;
            lastTrack = time;
        }
        for (int i = 0; i < trail.Length; i++)
        {
            double size = time<trailTimes[i] ? 0 : .035 * Math.Max(0, 1 - (time - trailTimes[i]) / .53);
            if (size == 0) { trail[i].Material = null; continue; }
            trail[i].Material = LightRight;
            Matrix3D pose = Matrix3D.Identity;
            pose.Scale(new Vector3D(size,size*.38,size));
            pose.Translate((Vector3D)trailPoints[i]);
            ((MatrixTransform3D)trail[i].Transform).Matrix = pose;
        }
    }

    private void AddRow(double z, string row)
    {
        string[] items = row.Split(' ');
        double[] widths = new double[items.Length];
        double total = 0;
        for (int i = 0; i < items.Length; i++)
        {
            string[] token = items[i].Split(':');
            items[i] = token[0].Replace('_', ' ');
            widths[i] = token.Length > 1 ? double.Parse(token[1], CultureInfo.InvariantCulture) : 1;
            total += widths[i];
        }
        double x = 1.47;
        for (int i = 0; i < items.Length; i++)
        {
            double width = widths[i] * 1.86 / total;
            string id = items[i];
            Control key = new Control(Shape, x-width/2, KeyboardY, z + KeyboardFront, width-.022, .130,
                id.Length > 1 && !id.StartsWith("F", StringComparison.Ordinal) ? Modifier : Keys, LightKey);
            key.AddLegend(DesktopInput.Legend(id), width - .02);
            layout.Add(id, key);
            x -= width;
        }
    }

    private static double Clamp(double value, double min, double max) { return Math.Max(min, Math.Min(max, value)); }

    private sealed class Control
    {
        public readonly Model3DGroup Shape = new Model3DGroup();
        public readonly double X, Z;
        public int ExtraSlot = -1;
        public bool Held { get; private set; }
        public double Lift { get { return lift.OffsetY; } }
        private readonly TranslateTransform3D lift = new TranslateTransform3D();
        private readonly GeometryModel3D cap;
        private readonly Material idle, light;
        private double downAt = -10, upAt = -10;
        private bool moving;
        private readonly bool button;
        private readonly GeometryModel3D halo;

        public Control(Model3DGroup owner, double x, double y, double z, double width, double depth,
            Material idle, Material light, bool button = false)
        {
            X = x;
            Z = z;
            this.idle = idle;
            this.light = light;
            this.button=button;
            halo=Box(0,-.021,0,width+.015,.012,depth+.012,null);
            Shape.Children.Add(halo);
            cap = button ? PetModel.Ellipsoid(0,0,0,width*.54,.049,depth*.58,idle)
                         : Box(0,0,0,width,.066,depth,idle);
            Shape.Children.Add(cap);
            Transform3DGroup pose = new Transform3DGroup();
            pose.Children.Add(lift);
            pose.Children.Add(new TranslateTransform3D(x,y,z));
            Shape.Transform = pose;
            owner.Children.Add(Shape);
        }

        public void AddLegend(string text, double width)
        {
            double span = Math.Min(width, .061 * text.Length + .020);
            GeometryModel3D tile = Label(text, span, .098);
            Transform3DGroup transform = new Transform3DGroup();
            transform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0,0,1),180)));
            transform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1,0,0),-90)));
            transform.Children.Add(new TranslateTransform3D(0,.035,0));
            tile.Transform = transform;
            Shape.Children.Add(tile);
        }

        public bool Change(bool down, double time)
        {
            if (Held == down) return false;
            Held = down;
            if (down)
            {
                downAt = time;
                moving = true;
            }
            else upAt = time;
            return true;
        }

        public bool Animate(double time)
        {
            if (!moving) return false;
            double age = time - downAt;
            double rising = Clamp((age-.044)/.107,0,1);
            double falling = Held ? 0 : Clamp((time - Math.Max(upAt,downAt+.227))/.20,0,1);
            if (falling >= 1)
            {
                lift.OffsetY = 0;
                cap.Material = idle;
                halo.Material = null;
                moving = false;
                return false;
            }
            lift.OffsetY = age < .044 ? -.025 * Math.Sin(age/.044*Math.PI) :
                .137 * (1-Math.Pow(1-rising,3)) * (1-falling*falling) +
                rising * (1-falling) * .009 * Math.Sin(age*15);
            if (button) lift.OffsetY = -.026*(1-falling);
            halo.Material = Rail;
            cap.Material = light;
            return true;
        }

        private static GeometryModel3D Label(string text, double width, double height)
        {
            MeshGeometry3D mesh = new MeshGeometry3D();
            PetModel.Quad(mesh,new Point3D(-width/2,-height/2,0),new Point3D(width/2,-height/2,0),
                new Point3D(width/2,height/2,0),new Point3D(-width/2,height/2,0));
            mesh.TextureCoordinates = new PointCollection { new Point(0,1),new Point(1,1),new Point(1,0),new Point(0,0) };
            mesh.Freeze();
            return new GeometryModel3D(mesh, MakeLabelMaterial(text));
        }

        private static Material MakeLabelMaterial(string text)
        {
            double glyphWidth;
            DrawingVisual face = new DrawingVisual();
            using (DrawingContext drawing = face.RenderOpen())
            {
                Brush dark = PetCanvas.Paint(229,245,255);
                FormattedText glyph = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                    20, dark, 1);
                double width = glyphWidth = Math.Max(26,glyph.Width+12);
                Rect bounds = new Rect(0,0,width,30);
                drawing.DrawRectangle(Brushes.Transparent,null,bounds);
                drawing.DrawText(glyph,new Point((width-glyph.Width)/2,1));
            }
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(glyphWidth),30,96,96,PixelFormats.Pbgra32);
            image.Render(face);
            image.Freeze();
            var label = new MaterialGroup();
            label.Children.Add(new DiffuseMaterial(new ImageBrush(image)));
            label.Children.Add(new EmissiveMaterial(new ImageBrush(image)));
            label.Freeze();
            return label;
        }
    }

    private sealed class Arm
    {
        public readonly Model3DGroup Shape = new Model3DGroup();
        private readonly MeshGeometry3D tube = new MeshGeometry3D();
        private readonly TranslateTransform3D hand = new TranslateTransform3D();
        private readonly double shoulder;
        private Point3D wrist;
        private const int Rings = 10, Sides = 10;

        public Arm(Material fur, Material paw, double shoulder)
        {
            this.shoulder = shoulder;
            wrist = new Point3D(shoulder,-.64,.78);
            for (int i = 0; i < Rings; i++)
                for (int j = 0; j < Sides; j++)
                {
                    if (i == Rings-1) continue;
                    int a = i*Sides+j, b = i*Sides+(j+1)%Sides;
                    foreach (int index in new[] { a, b, b+Sides, a, b+Sides, a+Sides })
                        tube.TriangleIndices.Add(index);
                }
            Shape.Children.Add(new GeometryModel3D(tube, fur) { BackMaterial = fur });
            Model3DGroup toes = new Model3DGroup { Transform = hand };
            toes.Children.Add(PetModel.Ellipsoid(0,0,.026,.135,.092,.167,paw));
            for (int i = -1; i <= 1; i++)
                toes.Children.Add(PetModel.Ellipsoid(i*.065,-.021,.105,.051,.057,.080,paw));
            Shape.Children.Add(toes);
        }

        public void Animate(Point3D target, double bob, double follow)
        {
            wrist += (target - wrist) * follow;
            Point3D start = new Point3D(shoulder*.89,-.405+bob,.14);
            Point3D bend = new Point3D(shoulder*1.19,-.76+bob,.50);
            Vector3D axis = wrist - start;
            Vector3D u = Vector3D.CrossProduct(axis,new Vector3D(0,1,0));
            u.Normalize();
            Vector3D v = Vector3D.CrossProduct(u,axis);
            v.Normalize();
            Point3DCollection points = new Point3DCollection(Rings*Sides);
            for (int i = 0; i < Rings; i++)
            {
                double t = (double)i/(Rings-1), a = 1-t;
                Point3D center = (Point3D)(a*a*(Vector3D)start + 2*t*a*(Vector3D)bend + t*t*(Vector3D)wrist);
                double radius = .176 - .081*t;
                for (int j = 0; j < Sides; j++)
                {
                    double angle = 2*Math.PI*j/Sides;
                    points.Add(center + radius*(Math.Cos(angle)*u + Math.Sin(angle)*v));
                }
            }
            tube.Positions = points;
            hand.OffsetX = wrist.X;
            hand.OffsetY = wrist.Y;
            hand.OffsetZ = wrist.Z;
        }
    }

    private static Material Glow(byte r, byte g, byte b)
    {
        var group = new MaterialGroup();
        group.Children.Add(PetModel.ColorMaterial(r,g,b));
        group.Children.Add(new EmissiveMaterial(PetCanvas.Paint((byte)(r/4),(byte)(g/4),(byte)(b/4))));
        group.Freeze();
        return group;
    }

    private static GeometryModel3D Box(double x, double y, double z, double width, double height, double depth, Material material)
    {
        var mesh=new MeshGeometry3D();
        double r=Math.Min(.084,Math.Min(width,depth)*.23);
        Point3D[] bottom=new Point3D[20], shoulder=new Point3D[20], top=new Point3D[20];
        for(int i=0;i<20;i++)
        {
            int q=i/5;
            double a=(q+(i%5)/4.0)*Math.PI/2;
            double cx=(q==0||q==3?1:-1)*(width/2-r), cz=(q<2?1:-1)*(depth/2-r);
            double px=cx+r*Math.Cos(a), pz=cz+r*Math.Sin(a);
            bottom[i]=new Point3D(px,-height/2,pz);
            shoulder[i]=new Point3D(px,height*.23,pz);
            double bevel=Math.Min(height*.25,r*.52);
            top[i]=new Point3D(px*(1-2*bevel/width),height/2,pz*(1-2*bevel/depth));
        }
        for(int i=0;i<20;i++)
        {
            int j=(i+1)%20;
            PetModel.Quad(mesh,bottom[j],bottom[i],shoulder[i],shoulder[j]);
            PetModel.Quad(mesh,shoulder[j],shoulder[i],top[i],top[j]);
            PetModel.Quad(mesh,top[j],top[i],new Point3D(0,height/2,0),new Point3D(0,height/2,0));
            PetModel.Quad(mesh,bottom[i],bottom[j],new Point3D(0,-height/2,0),new Point3D(0,-height/2,0));
        }
        mesh.Freeze();
        return new GeometryModel3D(mesh,material) { Transform=new TranslateTransform3D(x,y,z) };
    }
}
