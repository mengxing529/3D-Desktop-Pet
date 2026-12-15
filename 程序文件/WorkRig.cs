using System;
using System.Windows.Media;
using System.Windows.Media.Media3D;

// One set of contact targets drives the built-in skins and weighted imported meshes.
internal sealed partial class WorkRig
{
    public readonly Model3DGroup Shape = new Model3DGroup();
    private readonly Model3DGroup head = new Model3DGroup(), body = new Model3DGroup();
    private readonly TranslateTransform3D breath = new TranslateTransform3D();
    private readonly AxisAngleRotation3D look = new AxisAngleRotation3D(new Vector3D(0,1,0),0);
    private readonly AxisAngleRotation3D tilt = new AxisAngleRotation3D(new Vector3D(1,0,0),0);
    private readonly ScaleTransform3D eyes = new ScaleTransform3D(1,1,1,0,.72,0);
    private readonly Hand mouse, keys;
    private static readonly Material White=PetModel.ColorMaterial(212,232,250),
        Rim=PetModel.ColorMaterial(133,177,219), Ink=PetModel.ColorMaterial(20,34,58),
        Blue=PetModel.ColorMaterial(43,103,182), Black=PetModel.ColorMaterial(7,16,36),
        Orange=PetModel.ColorMaterial(255,151,59), Ice=Light();
    private static Material Light()
    {
        var m=new MaterialGroup();
        m.Children.Add(PetModel.ColorMaterial(3,42,72));
        m.Children.Add(new EmissiveMaterial(PetCanvas.Paint(61,229,255)));
        m.Freeze();
        return m;
    }
    private static void Part(Model3DGroup g,Material m,double x,double y,double z,double w,double h,double d,double roll=0)
    {
        g.Children.Add(PetModel.Ellipsoid(x,y,z,w,h,d,m,roll));
    }
    private ArmSkin imported;
    internal bool Human { get; private set; }
    internal bool Scholar { get; private set; }
    internal WorkRig()
    {
        mouse=new Hand(-1);
        keys=new Hand(1);
    }

    internal void Wear(bool human,bool scholar,ArmSkin skin)
    {
        Shape.Children.Clear();
        body.Children.Clear();
        head.Children.Clear();
        Human=human || scholar;
        Scholar=scholar;
        imported=skin;
        eyes.CenterY=.72;
        mouth=null;
        brows=null;
        cheeks=null;
        if (skin!=null)
        {
            Shape.Children.Add(skin.Shape);
            return;
        }
        mouse.Dress(Shape,Human,scholar);
        keys.Dress(Shape,Human,scholar);
        Shape.Children.Add(body);
        body.Transform=breath;
        body.Children.Add(head);
        var pose=new Transform3DGroup();
        pose.Children.Add(new RotateTransform3D(look,new Point3D(0,.68,0)));
        pose.Children.Add(new RotateTransform3D(tilt,new Point3D(0,.52,0)));
        head.Transform=pose;
        if(scholar) { DressScholar(); return; }
        if(human) { DressHuman(); return; }
        Part(body,Ink,0,-.25,-.13,.383,.45,.32);
        Part(body,White,0,-.11,-.095,.472,.447,.359);
        Part(body,Blue,0,-.32,.14,.29,.154,.113);
        Part(body,Ink,0,-.09,.248,.225,.145,.044);
        Part(body,Ice,0,-.09,.288,.112,.024,.014);
        Part(body,Ink,0,.236,-.04,.27,.155,.205);
        Part(head,White,0,.714,-.06,.777,.662,.61);
        Part(head,Rim,0,.712,.182,.745,.562,.513);
        Part(head,Ink,0,.71,.235,.716,.519,.513);
        Part(head,Black,0,.72,.288,.68,.475,.492);
        Part(head,Rim,-.364,.984,.63,.099,.018,.026,32);
        Part(head,Ice,0,.572,.764,.071,.015,.012);
        Part(head,Ink,.42,1.301,-.132,.027,.235,.027,-21);
        Part(head,Orange,.502,1.519,-.132,.094,.094,.094);
        Part(head,White,.475,1.55,-.053,.018,.021,.012);
        var leds=new Model3DGroup {Transform=eyes};
        head.Children.Add(leds);
        for(int side=-1;side<=1;side+=2)
        {
            Part(leds,Ice,side*.238,.72,.755,.065,.115,.042);
            Part(head,Ink,side*.73,.702,-.024,.159,.302,.302);
            Part(head,Blue,side*.787,.702,-.024,.143,.263,.261);
            Part(head,Ice,side*.882,.702,-.024,.056,.168,.168);
            Part(head,White,side*.906,.702,-.024,.059,.13,.13);
            Part(body,Ink,side*.45,-.066,-.033,.178,.186,.185);
            Part(body,Blue,side*.243,-.575,.028,.185,.198,.282);
            Part(body,Ink,side*.253,-.77,.13,.125,.227,.131);
            Part(body,White,side*.252,-.913,.23,.178,.147,.243);
            Part(body,Blue,side*.252,-.974,.246,.178,.095,.247);
            Part(body,Ice,side*.252,-.934,.472,.069,.017,.015);
        }
        for (int i=0;i<3;i++) Part(body,Ink,0,-.21+i*.09,-.434,.152,.022,.026);

    }

    internal Point3D Wrist { get { return keys.Wrist; } }
    internal Point3D MouseWrist { get { return mouse.Wrist; } }
    internal double Tap { get { return keys.Press; } }
    internal double Stretch { get; private set; }
    internal double Yawn { get; private set; }

    private static double Gesture(double t,double start,double duration)
    {
        if(t<=start || t>=start+duration) return 0;
        double u=Math.Min(1,Math.Min(t-start,start+duration-t)/(.36*duration));
        return u*u*(3-2*u);
    }
    internal double LeftPress { get { return mouse.First; } }
    internal double RightPress { get { return mouse.Second; } }
    internal Point3D Tip(int j) { return keys.Tip(j); }

    public void Update(double t,double follow,Point3D key,Point3D pointer,double age,int finger,
                       Point3D? modifier,double left,double right,double scroll,double idle,Mood mood,Point3D? assist,double assistAge,int assistFinger)
    {
        var behavior=imported==null ? null : imported.Motion;
        double cycle=Math.Max(0,idle)%(behavior==null?56:97);
        if(behavior!=null && (behavior.Walk>0 || behavior.Napping)) cycle=0;
        Stretch=Gesture(cycle,18,3.75);
        Yawn=Gesture(cycle,33,3.2);
        double rest=Math.Max(0,Math.Min(1,(idle-14)/2))*(1-Stretch)*(1-Yawn);
        double motion = age<.36 ? Math.Sin(age/.36*Math.PI) : 0;
        double aim = Math.Min(1,Math.Max(0,(.56-age)/.21));
        double bob=.025*Math.Sin(t*2.7)-rest*.048+.081*Stretch+.025*Yawn;
        if((Human || imported!=null) && mood==Mood.Happy) bob+=.025*Math.Abs(Math.Sin(t*4));
        breath.OffsetY=bob;
        look.Angle=(pointer.X+1.02)*31+(key.X-.38)*aim*15+rest*6*Math.Sin(t);
        tilt.Angle=(Human?-16:1)+Math.Sin(t*2)*1.6+motion*7+rest*14+Math.Abs(scroll)*4;
        eyes.ScaleY=Math.Max(.06,Math.Min(1,Math.Abs(t%4.3-2.9)*10))*(1-.64*rest);
        tilt.Angle-=Stretch*14+Yawn*12;
        if(Human || imported!=null)
        {
            if(mood==Mood.Sleepy) { eyes.ScaleY*=.25; tilt.Angle+=10; }
            if(mood==Mood.Shy) { tilt.Angle+=7; look.Angle+=10; }
            if(mood==Mood.Sad) { eyes.ScaleY*=.74; tilt.Angle+=6; }
            if(mood==Mood.Angry) { eyes.ScaleY*=.70; tilt.Angle+=3; }
            eyes.ScaleY*=1-.91*Yawn;
            look.Angle+=rest*6*Math.Sin(t*.87);
        }
        if(behavior!=null)
        {
            double yaw,nod;
            Point3D gaze=key;
            double typingAge=age;
            if(assist.HasValue && !behavior.Animal)
            {
                // Look between the hands during a run instead of following each finger.
                gaze+=.5*(assist.Value-key);
                typingAge=Math.Min(age,assistAge);
            }
            behavior.Update(t,idle,typingAge,gaze,pointer,Math.Max(left,right),scroll,Stretch,Yawn,mood,ref bob,out yaw,out nod);
            look.Angle=yaw;
            tilt.Angle=nod;
            if(!behavior.Animal && age>.43 && !behavior.HandsBusy)
                key.Y+=.105*Math.Min(1,(age-.43)*6);
            behavior.PoseHands(t,ref key,ref pointer);
            if(behavior.Wave>0)
            {
                double x=behavior.Small?1.35:1.10;
                var greet=new Point3D(x+.134*behavior.WaveSwing,.78+.05*Math.Cos(t*7),.36);
                if(!behavior.Animal)
                {
                    double arc=4*behavior.Wave*(1-behavior.Wave);
                    key+=new Vector3D(.095*arc,0,.245*arc);
                    greet=behavior.RecordedHand(1);
                    greet.Y+=.104;
                    if(behavior.Small) greet.X+=.19;
                }
                key+=behavior.Wave*(greet-key);
            }
        }
        if(Human) Express(mood,Yawn);
        bool humanRig=behavior==null || !behavior.Animal;
        bool swap=modifier.HasValue && modifier.Value.X>key.X;
        bool acting=behavior!=null && humanRig;
        double mainTap=keys.Prepare(t,age,humanRig,acting && !swap,key);
        double otherTap=mouse.Prepare(t,swap?age:assist.HasValue && !modifier.HasValue?assistAge:10,
                                     humanRig,acting && (swap || assist.HasValue),swap?key:assist??pointer);
        double tap=swap?otherTap:mainTap;
        const double approach=.082;
        key.Y+=!humanRig && age<approach ? .115*Math.Sin(age/approach*Math.PI) : 0;
        follow=1-Math.Pow(1-follow,1.75);
        if(Stretch>0 || Yawn>0)
        {
            double reach=imported==null?1.0:.80;
            var high=new Point3D((1.08+.08*Math.Sin(t*3))*reach,1.19*reach,.20);
            var other=new Point3D(-high.X,high.Y-.061,high.Z);
            if(acting && Stretch>0 && behavior.Clip.Current==Capture.Take.Stretch)
            {
                high=behavior.RecordedHand(1);
                other=behavior.RecordedHand(0);
            }
            Point3D cover=Human ? new Point3D(.064,.506,.64) : new Point3D(.16,.32,.39);
            var target=key+Stretch*(high-key)+Yawn*(cover-key);
            keys.Move(target,bob,follow,0,0,0,false);
            mouse.Move(pointer+Stretch*(other-pointer),bob,follow,0,0,0,Stretch==0);
        }
        else if (swap)
        {
            keys.Move(modifier.Value+new Vector3D(.134,0,0),bob,follow,1,0,0,false);
            mouse.Move(key+new Vector3D(finger==0?-.134:.134,0,0),bob,follow,
                       finger==0?tap:0,finger==1?tap:0,0,false);
        }
        else
        {
            keys.Move(key,bob,follow,finger==0?tap:0,finger==1?tap:0,0,false);
            if(assist.HasValue && !modifier.HasValue)
            {
                Point3D second=assist.Value;
                double push=otherTap;
                if(!humanRig && assistAge<approach) second.Y+=.115*Math.Sin(assistAge/approach*Math.PI);
                mouse.Move(second,bob,follow,assistFinger==0?push:0,assistFinger==1?push:0,0,false);
            }
            else mouse.Move(modifier??pointer,bob,follow,modifier.HasValue?1:left,modifier.HasValue?0:right,
                            modifier.HasValue?0:scroll,!modifier.HasValue && (behavior==null || behavior.Signature==0 && behavior.Walk==0 && !behavior.Napping));
        }
        mouse.Pitch.Angle=-78*Stretch;
        keys.Pitch.Angle=-78*Stretch-96*Yawn;
        if (imported!=null)
        {
            imported.SecondHandTyping=humanRig && (assist.HasValue || modifier.HasValue);
            imported.Update(t,mouse.Wrist,keys.Wrist,mouse.First,mouse.Second,keys.First,keys.Second,
                modifier.HasValue?0:scroll,look.Angle,tilt.Angle,bob,mood,1-eyes.ScaleY,Yawn,Stretch);
        }
    }

    internal static Point3D Elbow(Point3D start, Point3D end,int side,double length)
    {
        Vector3D axis=end-start;
        double half=axis.Length*.5;
        if (half<.00001) return start+new Vector3D(side*length,0,0);
        axis.Normalize();
        Vector3D bend=new Vector3D(side*.68,-1,-.24);
        bend-=axis*Vector3D.DotProduct(bend,axis);
        if(bend.Length<.001) bend=new Vector3D(0,0,1);
        bend.Normalize();
        return start+axis*half+bend*Math.Sqrt(Math.Max(.006,length*length-half*half));
    }

    private sealed class Hand
    {
        private readonly int side;
        private readonly MatrixTransform3D upper=new MatrixTransform3D(), lower=new MatrixTransform3D();
        private readonly TranslateTransform3D elbow=new TranslateTransform3D(), palm=new TranslateTransform3D();
        private readonly TranslateTransform3D index=new TranslateTransform3D(), middle=new TranslateTransform3D();
        internal readonly AxisAngleRotation3D Pitch=new AxisAngleRotation3D(new Vector3D(1,0,0),0);
        public Point3D Wrist;
        public double Press;
        public double First,Second;
        private bool attached;
        private double now, previousTime=-1, stamp=-10, start, duration;
        private bool planned, changingKey, wasGripping;
        private Point3D origin, previousTarget;
        private double arc, rebound, strikeTime=.096;
        private Vector3D bend;
        public double Prepare(double time,double age,bool humanRig,bool typing,Point3D target)
        {
            now=time;
            planned=humanRig && time>=previousTime && time-previousTime<.18;
            changingKey=age<.15 && Math.Abs(time-age-stamp)>.001;
            stamp=time-age;
            if(changingKey || !planned)
            {
                // A hand at the keyboard can strike immediately. Allow the upper arm
                // to descend from a greeting before flexing the fingers.
                double away=Math.Max(Math.Abs(Wrist.Y-target.Y),Math.Abs(Wrist.Z-target.Z));
                strikeTime=planned && typing && away>.48 && (Wrist.Y>.0 || Wrist.Y<-.80 || Wrist.Z<.32)
                    ? Math.Min(.27,.14+.105*away) : .096;
            }
            double release=(age-strikeTime-.035)/.21;
            rebound=typing && release>0 && release<1 ?
                .113*Math.Pow(Math.Sin(Math.PI*release),2) : 0;
            double phase=(age-strikeTime+.096)/.23;
            return phase>0 && phase<1?Math.Pow(Math.Sin(Math.PI*phase),2):0;
        }

        private void Reach(Point3D target,bool gripping,double follow)
        {
            // Base the transfer on the input timestamp. Continuous pointer tracking
            // and scripted gestures keep their own timing, without restarting a reach.
            if(!planned) duration=0;
            else if(changingKey || gripping!=wasGripping || (!gripping && (target-previousTarget).Length>.30))
            {
                origin=Wrist;
                start=changingKey?Math.Max(stamp,previousTime):previousTime;
                duration=changingKey?strikeTime:gripping?.105:.145;
                bend=duration>.16 ? new Vector3D(side*.092,0,.17) : new Vector3D();
                arc=Math.Min(.145,.048+.076*(target-origin).Length);
                if(changingKey && duration<=.096) arc=Math.Max(.118,arc);
                if(gripping) arc*=.45;
            }
            if(duration>0)
            {
                double u=Math.Min(1,(now-start)/duration);
                double s=u*u*(3-2*u);
                double path=16*u*u*(1-u)*(1-u);
                Wrist=origin+s*(target-origin)+bend*path;
                Wrist.Y+=arc*path;
                if(u>=1) duration=0;
            }
            else if(gripping && attached) Wrist=target;
            else Wrist+=(target-Wrist)*follow;
            previousTime=now;
            previousTarget=target;
            wasGripping=gripping;
            attached=gripping && (Wrist-target).Length<.025;
        }
        public Hand(int side)
        {
            this.side=side;
            Wrist=new Point3D(side*.64,-.48,.68);
        }

        internal void Dress(Model3DGroup root,bool human,bool scholar)
        {
            var wristPose=new Transform3DGroup();
            wristPose.Children.Add(new RotateTransform3D(Pitch));
            wristPose.Children.Add(palm);
            if(human)
            {
                DressArms(root,side,upper,lower,elbow,wristPose,index,middle,scholar);
                return;
            }
            var arm=new Model3DGroup {Transform=upper};
            var sleeve=new Model3DGroup {Transform=lower};
            root.Children.Add(arm);
            root.Children.Add(sleeve);
            Part(arm,White,0,0,.49,.142,.142,.55);
            Part(arm,Blue,0,0,.70,.134,.134,.104);
            Part(sleeve,White,0,0,.49,.136,.136,.55);
            Part(sleeve,Blue,0,0,.77,.113,.113,.135);
            Part(sleeve,Ice,0,0,.82,.111,.111,.037);
            var hinge=new Model3DGroup {Transform=elbow};
            Part(hinge,Ink,0,0,0,.126,.126,.126);
            Part(hinge,Rim,side*.083,0,0,.059,.09,.09);
            root.Children.Add(hinge);
            var hand=new Model3DGroup {Transform=wristPose};
            root.Children.Add(hand);
            Part(hand,Ink,0,0,0,.121,.097,.141);
            Part(hand,White,0,.018,.037,.148,.091,.152);
            Part(hand,Rim,-side*.132,-.027,.074,.054,.056,.109,side*25);
            for (int j=0;j<2;j++)
            {
                var digit=new Model3DGroup {Transform=j==0?index:middle};
                double x=(j==0?-side:side)*.067;
                Part(digit,Ink,x,-.014,.132,.047,.049,.094);
                Part(digit,White,x,-.036,.192,.051,.056,.082);
                hand.Children.Add(digit);
            }
        }

        private static void Link(MatrixTransform3D bone,Point3D from,Point3D to)
        {
            Vector3D z=to-from, x=Vector3D.CrossProduct(new Vector3D(0,1,0),z);
            if(x.Length<.0001) x=new Vector3D(1,0,0);
            x.Normalize();
            var y=Vector3D.CrossProduct(z,x);
            y.Normalize();
            bone.Matrix=new Matrix3D(x.X,x.Y,x.Z,0,y.X,y.Y,y.Z,0,z.X,z.Y,z.Z,0,from.X,from.Y,from.Z,1);
        }

        internal Point3D Tip(int j)
        {
            return Wrist+new Vector3D((j==0?-side:side)*.067,-.092+(j==0?index.OffsetY:middle.OffsetY),.192);
        }

        public void Move(Point3D target,double bob,double follow,double a,double b,double wheel,bool gripping)
        {
            Press=Math.Max(a,b);
            First=a; Second=b;
            target+=new Vector3D(side*.21*rebound,rebound,-.33*rebound);
            Reach(target,gripping,follow);
            var start=new Point3D(side*.45,-.066+bob,-.033);
            var joint=Elbow(start,Wrist,side,.685);
            Link(upper,start,joint);
            Link(lower,joint,Wrist);
            elbow.OffsetX=joint.X; elbow.OffsetY=joint.Y; elbow.OffsetZ=joint.Z;
            palm.OffsetX=Wrist.X; palm.OffsetY=Wrist.Y; palm.OffsetZ=Wrist.Z;
            index.OffsetY=-(gripping?.04:.091)*a;
            middle.OffsetY=-(gripping?.04:.091)*b;
            index.OffsetX=-.065*Math.Abs(wheel);
            index.OffsetZ=wheel*.067;
        }
    }
}
