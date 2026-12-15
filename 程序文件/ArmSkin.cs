using System;
using System.Windows.Media;
using System.Windows.Media.Media3D;

// Six weighted poses (upper arm, forearm and hand on each side).
internal sealed class ArmSkin
{
    internal sealed class Data
    {
        internal NamiPlayer.Data Player;
        internal Point3D[] Joints;
        internal byte[] Weights, Fingers;
        internal Point3D[] Legs;
        internal float[] Face;
        internal bool Layered, DeskAvatar;
        internal PointCollection Profile;
        internal string Character, Animal;
        internal CrewFace Expressions;
        internal byte[] Sway;
        internal int SwayStart, BodyIndices;
        internal int[] Parts;
    }

    internal readonly GeometryModel3D Shape, FootShadow;
    internal readonly CrewMotion Motion;
    internal readonly NamiPlayer Player;
    internal bool Animal { get { return Motion!=null && Motion.Animal; } }
    private readonly CrewFace expressions;
    private readonly float[] lips;
    private readonly byte[] sway;
    private readonly int swayStart;
    private readonly int[] parts;
    internal readonly bool FittedHuman;
    private bool RecordedStride { get { return parts!=null || FittedHuman; } }
    private readonly double strideLength;
    private double thighAdvance;
    internal bool Sculpted { get { return parts!=null; } }
    internal bool HasSway { get { return sway!=null; } }
    private readonly MeshGeometry3D surface;
    internal readonly PointCollection ProfileUV;
    internal readonly MeshGeometry3D Original;
    internal static double SideWeight(double degrees)
    {
        double x=Unit((.59-Math.Abs(Math.Cos(degrees*Math.PI/180)))/.39);
        return x*x*(3-2*x);
    }
    private readonly Point3D[] rest, positions, joints=new Point3D[6];
    private readonly Matrix3D[] transforms=new Matrix3D[6];
    private readonly byte[] weights, fingers;
    private readonly bool[] independent=new bool[2];
    private readonly Point3D[] legs;
    private readonly float[] face;
    internal readonly bool Layered, DeskAvatar;
    internal readonly double CenterY, ViewScale;
    private readonly double shoulderY;
    internal readonly Transform3D WorkArea=Transform3D.Identity;
    internal bool FullBody { get { return DeskAvatar && HasLegs; } }
    internal double MaxReachRatio { get; private set; }
    internal bool HasFace { get { return face!=null || expressions!=null; } }
    private readonly Vector3D[] stride=new Vector3D[2];
    private readonly Matrix3D[] lower=new Matrix3D[4];
    private readonly Point3D hip;
    private Matrix3D chest,head,pelvis;
    private readonly Vector3D[] poles=new Vector3D[2], directions=new Vector3D[2];
    private Vector3D reachOffset;
    private readonly Vector3D[] clavicle=new Vector3D[2];
    private readonly Matrix3D[] shoe=new Matrix3D[2];
    private readonly double floorY;
    private readonly double legScale;
    internal double WalkWidth
    {
        get { return Player!=null?2.02:!articulated || !DeskAvatar?.71:
            4.8*strideLength*ViewScale*Math.Sin(CrewMotion.WalkYaw*Math.PI/180)/4.25; }
    }
    internal Point3D WalkPalm(int side)
    {
        int j=3*side+2;
        return transforms[j].Transform(joints[j]);
    }
    internal Point3D Sole(int side)
    {
        var a=legs[side*3+2];
        return shoe[side].Transform(new Point3D(a.X,floorY,a.Z));
    }
    private readonly double[] heel=new double[2], toe=new double[2];
    private double dt;
    private readonly bool articulated;
    private double lastTick=-1;
    internal bool HasLegs { get { return Player!=null || legs!=null; } }
    internal bool HasFingers { get { return Player!=null || fingers!=null; } }
    internal bool ArmInfluences(int vertex)
    {
        for(int j=0;j<6;j++) if(weights[vertex*6+j]!=0) return true;
        return false;
    }

    internal ArmSkin(GeometryModel3D original,Data bind)
    {
        var mesh=(MeshGeometry3D)original.Geometry;
        Original=mesh;
        if(bind.Player!=null)
        {
            Motion=new CrewMotion("娜美");
            DeskAvatar=true;
            ViewScale=3.84;
            var desk=Matrix3D.Identity;
            desk.Scale(new Vector3D(.12,.127,.08));
            desk.Translate(new Vector3D(.012,.1985,.103));
            WorkArea=new MatrixTransform3D(desk);
            WorkArea.Freeze();
            surface=new MeshGeometry3D { Positions=mesh.Positions,TriangleIndices=mesh.TriangleIndices,
                                        TextureCoordinates=mesh.TextureCoordinates };
            Shape=new GeometryModel3D(surface,original.Material) { BackMaterial=original.Material };
            Player=new NamiPlayer(bind.Player,surface);
            return;
        }
        FittedHuman=bind.BodyIndices>0;
        ProfileUV=FittedHuman?mesh.TextureCoordinates:bind.Profile;
        if(bind.Expressions!=null)
        {
            Motion=new CrewMotion(bind.Character);
            expressions=bind.Expressions;
            lips=new float[mesh.Positions.Count];
            for(int j=0;j<lips.Length;j++) lips[j]=expressions.LipWeight(mesh.TextureCoordinates[j]);
        }
        else if(bind.Legs!=null && (!bind.DeskAvatar || bind.Animal!=null || FittedHuman))
            Motion=new CrewMotion(bind.Animal??"人形");
        articulated=Motion!=null && !Animal;
        parts=articulated?bind.Parts:null;
        sway=bind.Sway;
        swayStart=bind.SwayStart;
        weights=bind.Weights;
        double scale=Math.Min(3.1/mesh.Bounds.SizeY,3.65/Math.Max(mesh.Bounds.SizeX,mesh.Bounds.SizeZ));
        DeskAvatar=bind.DeskAvatar;
        if(DeskAvatar) scale=bind.Legs!=null ? 1 : 4.55/Math.Max(4.55,mesh.Bounds.SizeY);
        var origin=bind.Joints[0]+.5*(bind.Joints[3]-bind.Joints[0]);
        var pose=Matrix3D.Identity;
        pose.Translate(-(Vector3D)origin);
        pose.Scale(new Vector3D(scale,scale,scale));
        shoulderY=DeskAvatar ? Math.Min(.56,1.52-(mesh.Bounds.Y+mesh.Bounds.SizeY-origin.Y)*scale) : .13;
        if(DeskAvatar && bind.Legs!=null) shoulderY=.285;
        pose.Translate(new Vector3D(0,shoulderY,0));
        CenterY=pose.Transform(new Point3D(0,mesh.Bounds.Y+.5*mesh.Bounds.SizeY,0)).Y;
        ViewScale=Math.Min(1,3.68/(mesh.Bounds.SizeY*scale));
        rest=new Point3D[mesh.Positions.Count];
        for (int i=0;i<rest.Length;i++) rest[i]=pose.Transform(mesh.Positions[i]);
        for (int k=0;k<6;k++) joints[k]=pose.Transform(bind.Joints[k]);
        if(Motion!=null)
        {
            Motion.Shoulder=(joints[3].X-joints[0].X)*.5;
            Motion.ArmLength=(joints[1]-joints[0]).Length+(joints[2]-joints[1]).Length;
        }
        Layered=bind.Layered;
        if(Animal)
        {
            WorkArea=new ScaleTransform3D(.83,.83,.83,0,-.48,0);
            WorkArea.Freeze();
        }
        if(Layered && !DeskAvatar)
        {
            double reach=Math.Min((joints[1]-joints[0]).Length+(joints[2]-joints[1]).Length,
                                  (joints[4]-joints[3]).Length+(joints[5]-joints[4]).Length);
            double ratio=Math.Max(.66,Math.Min(1,reach/1.54));
            WorkArea=new ScaleTransform3D(ratio,ratio,ratio,0,shoulderY,0);
            WorkArea.Freeze();
        }
        if(bind.Face!=null) face=Array.ConvertAll(bind.Face,d=>(float)(d*scale));
        fingers=bind.Fingers;
        if(fingers!=null)
            for(int side=0;side<2;side++)
            {
                bool first=false,second=false;
                for(int i=0;i<rest.Length;i++)
                    if(weights[i*6+side*3+2]>0)
                    {
                        first|=fingers[i*2]>0;
                        second|=fingers[i*2+1]>0;
                    }
                independent[side]=first && second;
            }
        if(bind.Legs!=null)
        {
            legs=Array.ConvertAll(bind.Legs,point=>pose.Transform(point));
            hip=legs[0]+.5*(legs[3]-legs[0]);
            double length=hip.Y-.5*(legs[2].Y+legs[5].Y);
            legScale=Math.Max(.35,Math.Min(1.15,length/1.7));
            // CMU foot translation is in leg lengths. Keep the original scale for other rigs.
            strideLength=RecordedStride?.87*length:legScale;
        }
        else hip=new Point3D(0,shoulderY-.78,0);
        if(Motion!=null)
        {
            floorY=pose.Transform(new Point3D(0,mesh.Bounds.Y,0)).Y;
            var floor=floorY-.008;
            foreach(var p in rest)
            {
                int i=p.X<hip.X?0:1;
                if(p.Y<legs[3*i+2].Y)
                {
                    heel[i]=Math.Min(heel[i],p.Z);
                    toe[i]=Math.Max(toe[i],p.Z);
                }
            }
            var shadow=new MeshGeometry3D();
            foreach(int foot in new[]{2,5})
            {
                double x=legs[foot].X;
                PetModel.Quad(shadow,new Point3D(x-.51,floor,.61),new Point3D(x+.51,floor,.61),
                    new Point3D(x+.51,floor,-.49),new Point3D(x-.51,floor,-.49));
                foreach(var uv in new[]{new System.Windows.Point(0,1),new System.Windows.Point(1,1),
                    new System.Windows.Point(1,0),new System.Windows.Point(0,0)}) shadow.TextureCoordinates.Add(uv);
            }
            var shadowBrush=new RadialGradientBrush(Color.FromArgb(99,5,10,23),Color.FromArgb(0,5,10,23));
            FootShadow=new GeometryModel3D(shadow,new DiffuseMaterial(shadowBrush));
            if(!RecordedStride) FootShadow.Freeze();
        }
        positions=(Point3D[])rest.Clone();
        surface=new MeshGeometry3D { Positions=new Point3DCollection(rest),
            TriangleIndices=mesh.TriangleIndices,TextureCoordinates=mesh.TextureCoordinates };
        // In inspection mode the original mesh includes any hand-held prop.
        if(FittedHuman && bind.BodyIndices<mesh.TriangleIndices.Count)
        {
            var body=new Int32Collection(bind.BodyIndices);
            for(int j=0;j<bind.BodyIndices;j++) body.Add(mesh.TriangleIndices[j]);
            body.Freeze();
            surface.TriangleIndices=body;
        }
        Shape=new GeometryModel3D(surface,original.Material) { BackMaterial=original.Material };
        lastTick=double.NegativeInfinity;
    }

    private static Matrix3D Map(Point3D pivot,Vector3D from,Point3D to,Vector3D direction,bool extend)
    {
        var m=Matrix3D.Identity;
        m.Translate(-(Vector3D)pivot);
        if (from.Length>.001 && direction.Length>.001)
        {
            Vector3D axis=Vector3D.CrossProduct(from,direction);
            if (axis.Length<.0001) axis=Vector3D.CrossProduct(from,new Vector3D(0,1,0));
            if (axis.Length<.0001) axis=new Vector3D(1,0,0);
            m.Rotate(new Quaternion(axis,Vector3D.AngleBetween(from,direction)));
            if(extend)
            {
                double f=direction.Length/from.Length-1;
                direction.Normalize();
                double x=direction.X,y=direction.Y,z=direction.Z;
                m.Append(new Matrix3D(1+f*x*x,f*x*y,f*x*z,0,f*x*y,1+f*y*y,f*y*z,0,
                    f*x*z,f*y*z,1+f*z*z,0,0,0,0,1));
            }
        }
        m.Translate((Vector3D)to);
        return m;
    }

    private Point3D Shoulder(int i)
    {
        return chest.Transform(joints[i])+clavicle[i/3];
    }

    private void Solve(int i,Point3D wrist,double press,double raise)
    {
        Point3D shoulder=Shoulder(i);
        double reach=(joints[i+1]-joints[i]).Length+(joints[i+2]-joints[i+1]).Length;
        double length=Math.Max(.46,reach*.5);
        if(DeskAvatar && !FullBody)
        {
            // Preserve a bend as the hand travels to the far row of the keyboard.
            double half=(wrist-shoulder).Length*.5;
            length=Math.Max(length,Math.Sqrt(half*half+.29*.29));
        }
        var elbow=WorkRig.Elbow(shoulder,wrist,i==0?-1:1,length);
        if(FullBody)
        {
            // Preserve the measured upper/lower length ratio even with a bent elbow.
            Vector3D axis=wrist-shoulder;
            double d=axis.Length;
            if(d>.001)
            {
                axis.Normalize();
                double factor=Math.Max(1,d/reach);
                double upper=(joints[i+1]-joints[i]).Length*factor;
                double fore=(joints[i+2]-joints[i+1]).Length*factor;
                double along=(upper*upper-fore*fore+d*d)/(2*d);
                var pole=elbow-(shoulder+axis*(d*.5));
                if(articulated)
                {
                    // Keep elbows close at the desk, with room to open under a raised hand.
                    double open=Unit((wrist.Y+.45)/1.15);
                    var bent=new Vector3D((i==0?-1:1)*(.38+.56*open),-1,-.52);
                    bent-=axis*Vector3D.DotProduct(bent,axis);
                    if(bent.Length>.015) pole=bent;
                }
                if(Motion!=null && Motion.Signature>0)
                {
                    var side=new Vector3D(i==0?-.96:.96,-.84,.25);
                    side-=axis*Vector3D.DotProduct(side,axis);
                    pole+=Motion.Signature*(side-pole);
                    if(pole.Length<.00001) pole=elbow-(shoulder+axis*(d*.5));
                }
                if(Motion!=null && (Motion.Walk>0 || Motion.Napping))
                {
                    // The elbows trail behind relaxed wrists instead of flaring sideways.
                    var back=new Vector3D(i==0?-.22:.22,-.12,-1);
                    back-=axis*Vector3D.DotProduct(back,axis);
                    if(back.Length>.001) pole+=(back-pole)*(Motion.Napping?1:Motion.Walk);
                }
                if(articulated)
                {
                    var clip=Motion.Clip;
                    if(clip.Current!=Capture.Take.Wait && (clip.Current!=Capture.Take.Wave || i==3))
                    {
                        Vector3D upperDir=clip.Upper(i/3);
                        var bend=upperDir-axis*Vector3D.DotProduct(upperDir,axis);
                        if(bend.Length>.018 && pole.Length>.001)
                        {
                            bend.Normalize();
                            pole.Normalize();
                            pole+=(bend-pole)*(.82*clip.Weight);
                        }
                    }
                    // Damp only the free bend direction. The IK endpoints stay exact.
                    var last=poles[i/3];
                    last-=axis*Vector3D.DotProduct(last,axis);
                    if(pole.Length<.0001) pole=last;
                    if(pole.Length<.0001) pole=Vector3D.CrossProduct(axis,
                        Math.Abs(axis.Y)<.9?new Vector3D(0,1,0):new Vector3D(1,0,0));
                    pole.Normalize();
                    if(last.Length>.01 && dt<.16)
                    {
                        last.Normalize();
                        var blended=pole+(last-pole)*Math.Exp(-dt*16);
                        if(blended.Length>.001) pole=blended;
                    }
                }
                pole.Normalize();
                poles[i/3]=pole;
                elbow=shoulder+axis*along+pole*Math.Sqrt(Math.Max(0,upper*upper-along*along));
                MaxReachRatio=Math.Max(MaxReachRatio,factor);
            }
        }
        if(RecordedStride && Motion.WalkPose>0)
        {
            // Swing from the shoulder using both recorded segments at their own lengths.
            var upper=Motion.Clip.Upper(i/3);
            var lowerArm=Motion.Clip.Wrist(i/3)-upper;
            upper.Normalize();
            lowerArm.Normalize();
            var up=upper*(joints[i+1]-joints[i]).Length;
            var fore=lowerArm*(joints[i+2]-joints[i+1]).Length;
            // Rotate both segments together to clear the loose trousers. Preserve
            // their lengths and the recorded elbow angle.
            double sign=i==0?-1:1;
            double width=sign*(shoulder.X+up.X+fore.X-pelvis.Transform(hip).X);
            double deficit=Math.Max(0,(FittedHuman?Motion.Shoulder+.245:i==0?.75:.80)-width);
            if(deficit>0)
            {
                double radius=Math.Max(.1,-up.Y-fore.Y);
                var swingOut=Matrix3D.Identity;
                swingOut.Rotate(new Quaternion(new Vector3D(0,0,1),sign*Math.Atan2(deficit,radius)*180/Math.PI));
                up=swingOut.Transform(up);
                fore=swingOut.Transform(fore);
            }
            var joint=shoulder+up;
            var hand=joint+fore;
            elbow+=Motion.WalkPose*(joint-elbow);
            wrist+=Motion.WalkPose*(hand-wrist);
        }
        transforms[i]=Map(joints[i],joints[i+1]-joints[i],shoulder,elbow-shoulder,true);
        var restArm=joints[i+2]-joints[i+1];
        transforms[i+1]=Map(joints[i+1],restArm,elbow,wrist-elbow,true);
        double angle=raise-Math.Atan(.28+(DeskAvatar?.07:.20)*press);
        double swing=Motion!=null && i==3 ? .52*Motion.WaveSwing : 0;
        var forward=new Vector3D(swing,Math.Sin(angle),Math.Cos(angle));
        if(Motion!=null && Motion.Signature>0)
        {
            if(Motion.Name=="索隆") forward.X=(i==0?2:-2)*Motion.Signature;
            if(Motion.Name=="五档路飞") forward.X=(i==0?1:-2)*Motion.Signature;
        }
        if(articulated)
        {
            if(RecordedStride && Motion.WalkPose>0)
            {
                var relaxed=wrist-elbow;
                relaxed.Normalize();
                relaxed.Y-=.4;
                forward+=Motion.WalkPose*(relaxed-forward);
            }
            var previous=directions[i/3];
            forward.Normalize();
            if(previous.LengthSquared>.5 && dt<.16)
            {
                // Limit wrist rotation when a wave or stretch is interrupted.
                double angleDelta=Vector3D.AngleBetween(previous,forward);
                if(angleDelta>dt*610)
                {
                    var axis=Vector3D.CrossProduct(previous,forward);
                    if(axis.Length>.0001)
                    {
                        var turn=Matrix3D.Identity;
                        turn.Rotate(new Quaternion(axis,dt*610));
                        forward=turn.Transform(previous);
                    }
                }
            }
            directions[i/3]=forward;
        }
        transforms[i+2]=Map(joints[i+2],restArm,wrist,forward,false);
        if(Motion!=null)
        {
            // Remove the forearm's twist so both fingertips line up with the key caps.
            var across=transforms[i+2].Transform(new Vector3D(-restArm.Y,restArm.X,0));
            var level=new Vector3D(1,0,0)-forward*(forward.X/forward.LengthSquared);
            double twist=Vector3D.AngleBetween(across,level);
            if(Vector3D.DotProduct(Vector3D.CrossProduct(across,level),forward)<0) twist=-twist;
            if(RecordedStride) twist+=(i==0?-73:73)*Motion.WalkPose;
            transforms[i+2].RotateAt(new Quaternion(forward,twist),wrist);
        }
    }

    private static double Unit(double x) { return Math.Min(1,Math.Max(0,x)); }

    private void PoseBody(double t,double yaw,double nod,double bob,Point3D mouse,Point3D key)
    {
        // Estimated human neck and pelvis pivots are less precise than the fitted avatars.
        double gain=DeskAvatar || Motion==null?1:.38;
        yaw=Math.Max(-19,Math.Min(19,yaw))*gain;
        nod*=gain;
        bob*=gain;
        chest=Matrix3D.Identity;
        chest.RotateAt(new Quaternion(new Vector3D(0,1,0),yaw*.20),hip);
        if(Motion!=null)
        {
            chest.RotateAt(new Quaternion(new Vector3D(1,0,0),Motion.Lean*gain),hip);
            chest.RotateAt(new Quaternion(new Vector3D(0,1,0),Motion.Twist*gain),hip);
            chest.RotateAt(new Quaternion(new Vector3D(0,0,1),Motion.Bank*gain),hip);
            double weight=Animal?0:1.42*Motion.Clip.Offset+.102*Motion.Support;
            chest.Translate(new Vector3D((Motion.Shift+weight)*gain,0,0));
        }
        chest.Translate(new Vector3D(0,bob*.60,0));
        if(articulated)
        {
            for(int i=0;i<2;i++)
            {
                Point3D hand=i==0?mouse:key;
                var reach=hand-chest.Transform(joints[3*i]);
                double up=Unit((reach.Y+.55)/1.1);
                double forward=Unit((reach.Z-.18)/.98);
                var slide=new Vector3D(.073*reach.X,-.043+.135*up+.026*forward,.126*forward-.04);
                clavicle[i]+=(slide*gain-clavicle[i])*(1-Math.Exp(-dt*14));
            }
        }
        if(FullBody)
        {
            // Follow long reaches with the pelvis and shoulders, keeping both hands in range.
            Point3D neutral=chest.Transform(hip);
            if(articulated && dt<.16) chest.Translate(reachOffset*Math.Exp(-dt*12));
            MaxReachRatio=1;
            for(int pass=0;pass<3;pass++)
                for(int i=0;i<=3;i+=3)
                {
                    var aim=(i==0?mouse:key)-Shoulder(i);
                    double limit=(joints[i+1]-joints[i]).Length+(joints[i+2]-joints[i+1]).Length;
                    if(aim.Length>limit*.975)
                        chest.Translate(aim*((1-limit*.975/aim.Length)*(RecordedStride?1-Motion.Walk:1)));
                }
            reachOffset=chest.Transform(hip)-neutral;
        }
        pelvis=chest;
        if(articulated)
        {
            var delta=chest.Transform(hip)-hip;
            pelvis=Matrix3D.Identity;
            double hipYaw=Motion.Clip.HipTurn;
            if(RecordedStride) hipYaw+=10*Motion.Facing;
            pelvis.RotateAt(new Quaternion(new Vector3D(0,1,0),(-Motion.Twist*.28+hipYaw*.57)*gain),hip);
            pelvis.RotateAt(new Quaternion(new Vector3D(0,0,1),(-Motion.Bank*.42+Motion.Clip.HipTilt*.54)*gain),hip);
            double shift=(.125*Motion.Support+Motion.Clip.Offset*.54)*gain;
            double depth=.038*Motion.Stride*legScale;
            if(RecordedStride) depth*=1.65;
            pelvis.Translate(new Vector3D(delta.X*.64+shift,delta.Y*.75-depth,delta.Z*.32));
        }
        var neck=new Point3D(0,shoulderY+.16,0);
        head=Matrix3D.Identity;
        head.RotateAt(new Quaternion(new Vector3D(0,1,0),yaw*.68),neck);
        head.RotateAt(new Quaternion(new Vector3D(1,0,0),(DeskAvatar ? nod*.52-18 : nod*.66)),neck);
        if(Motion!=null)
            head.RotateAt(new Quaternion(new Vector3D(0,0,1),Motion.Roll*gain),neck);
        head.Append(chest);
        if(legs==null) return;
        for(int i=0;i<2;i++)
        {
            Point3D h=legs[i*3],k=legs[i*3+1],a=legs[i*3+2];
            Point3D root=pelvis.Transform(h);
            double bend=.039-.37*bob+.018*Math.Sin(t*2.7+i*Math.PI);
            double step=Motion==null ? 0 : Motion.Step+i*Math.PI;
            double amp=Motion==null ? 0 : Motion.Walk*(Motion.Small?.58:1);
            shoe[i]=Matrix3D.Identity;
            if(articulated)
            {
                double z,lift,pitch,kneeBend;
                Motion.Clip.Foot(i,out z,out lift,out pitch,out kneeBend);
                amp=Motion.Stride*legScale;
                // The toe/heel pivot already lifts the ankle. Only add residual clearance.
                double roll=amp*System.Math.Max(-19,Math.Min(32,pitch*.66));
                double narrow=-(a.X-hip.X)*(FittedHuman?.52*Motion.WalkPose:parts==null?.51*Motion.WalkPose:.24+.47*Motion.WalkPose);
                shoe[i].RotateAt(new Quaternion(new Vector3D(1,0,0),roll),
                    new Point3D(a.X,floorY,roll>0?toe[i]:heel[i]));
                double rise=shoe[i].Transform(a).Y-a.Y;
                double clearance=Math.Max(0,Motion.Stride*strideLength*lift*1.20-rise);
                double travel=Motion.Stride*strideLength*z*Motion.RouteScale;
                if(RecordedStride) travel-=shoe[i].Transform(a).Z-a.Z;
                shoe[i].Translate(new Vector3D(narrow,clearance,travel));
                stride[i]=shoe[i].Transform(a)-a;
                double free=Unit((i==0?1:-1)*Motion.Support);
                bend+=gain*(.12*free+amp*kneeBend*.95-stride[i].Y*.7);
            }
            else stride[i]=new Vector3D(0,amp*.21*Math.Max(0,Math.Cos(step)),amp*.39*Math.Sin(step));
            var knee=k+new Vector3D((root.X-h.X+stride[i].X)*.5,bob*.28+stride[i].Y*.44,bend+.56*stride[i].Z+stride[i].Y);
            if(articulated && Motion.Stride>0)
            {
                // Solve the knee from the planted ankle. Preserve the measured thigh
                // and shin lengths while bending toward the forward pole.
                Vector3D axis=a+stride[i]-root;
                double d=axis.Length, thigh=(k-h).Length, shin=(a-k).Length;
                if(d>.001)
                {
                    axis/=d;
                    double along=(thigh*thigh-shin*shin+d*d)/(2*d);
                    var pole=new Vector3D(i==0?-.11:.11,0,1);
                    pole-=axis*Vector3D.DotProduct(pole,axis);
                    if(pole.Length>.001)
                    {
                        pole.Normalize();
                        var solved=root+axis*along+pole*Math.Sqrt(Math.Max(0,thigh*thigh-along*along));
                        knee+=Motion.Stride*.83*(solved-knee);
                    }
                }
            }
            if(parts!=null && i==1)
                thighAdvance=Math.Max(0,knee.Z-pelvis.Transform(k).Z);
            lower[i*2]=Map(h,k-h,root,knee-root,true);
            lower[i*2+1]=Map(k,a-k,knee,a+stride[i]-knee,true);
        }
        if(RecordedStride)
        {
            var mesh=(MeshGeometry3D)FootShadow.Geometry;
            var feet=new Point3DCollection(8);
            for(int i=0;i<2;i++)
            {
                var foot=Sole(i);
                for(int corner=0;corner<4;corner++)
                    feet.Add(new Point3D(foot.X+(corner==0 || corner==3?-.42:.42),
                        floorY-.008,foot.Z+(corner<2?.64:-.48)));
            }
            mesh.Positions=feet;
        }
    }

    private Point3D BodyPoint(Point3D p)
    {
        Point3D q=chest.Transform(p);
        if(articulated && p.Y>shoulderY-.46 && p.Y<shoulderY+.23)
        {
            int arm=p.X<0?0:1;
            double radius=Math.Max(.12,Math.Abs(joints[arm*3].X));
            double w=Unit((Math.Abs(p.X)/radius-.25)/.70)*Unit(1-Math.Abs(p.Y-shoulderY)/.44);
            q+=clavicle[arm]*w;
        }
        if(p.Y>shoulderY+.09) return q+Unit((p.Y-shoulderY-.09)/.18)*(head.Transform(p)-q);
        if(legs==null) return p+Unit((p.Y-hip.Y)/.55)*(q-p);
        if(articulated && p.Y<shoulderY)
        {
            double u=Unit((p.Y-hip.Y)/Math.Max(.01,shoulderY-hip.Y));
            q+= (1-u*u*(3-2*u))*(pelvis.Transform(p)-q);
        }
        if(p.Y>=hip.Y) return q;
        int side=p.X<hip.X?0:1;
        if(articulated && Motion.Name=="索隆" && Math.Abs(p.X-hip.X)<.19 && p.Y>legs[2].Y+.12)
        {
            double u=.5+(p.X-hip.X)/.38;
            var left=LegPoint(p,q,0);
            return left+u*u*(3-2*u)*(LegPoint(p,q,1)-left);
        }
        return LegPoint(p,q,side);
    }

    private Point3D LegPoint(Point3D p,Point3D q,int side)
    {
        double knee=legs[side*3+1].Y,ankle=legs[side*3+2].Y;
        var foot=articulated?shoe[side].Transform(p):p+stride[side];
        if(p.Y<=ankle) return foot;
        Point3D thigh=lower[2*side].Transform(p),shin=lower[2*side+1].Transform(p);
        Point3D leg=thigh+Unit(.5+(knee-p.Y)/.19)*(shin-thigh);
        leg=foot+Unit((p.Y-ankle)/.13)*(leg-foot);
        return q+Unit((hip.Y-p.Y)/.24)*(leg-q);
    }

    internal bool SecondHandTyping;
    private Point3D Flex(int i,Point3D hand,Point3D wrist,int side,double first,double second,double wheel,double weight)
    {
        double index,middle;
        if(independent[side<0?0:1])
        {
            index=fingers[2*i]/(255*weight);
            middle=fingers[2*i+1]/(255*weight);
        }
        else
        {
            // A single photo has no finger bones. Blend across the two sides of the palm.
            double portion=Unit(.5-side*(hand.X-wrist.X)/.095);
            index=portion;
            middle=1-portion;
        }
        if(side>0 && Motion!=null && Motion.Wave>0 && !Motion.Small)
        {
            double spread=Unit((hand.Y-wrist.Y-.09)/.13)*Motion.Wave;
            hand.X+=(hand.X-wrist.X-.52*Motion.WaveSwing*(hand.Y-wrist.Y))*.65*spread;
            hand.Y+=.055*spread;
        }
        double tip=Unit((hand.Z-wrist.Z-.014)/.115);
        double curl=Unit(index*first+middle*second)*tip;
        hand.Y-=(side<0 && !SecondHandTyping?.047:Motion!=null?.115:.080)*curl;
        hand.Z-=.021*curl;
        if(wheel!=0)
        {
            hand.Z+=.063*wheel*tip*Unit(index);
            hand.X-=.050*Math.Abs(wheel)*tip*Unit(index);
        }
        return hand;
    }

    internal void Update(double t,Point3D mouse,Point3D key,double left,double right,double first,double second,
                         double wheel,double yaw,double nod,double bob,Mood mood=Mood.Neutral,
                         double closed=0,double yawn=0,double stretch=0)
    {
        if(t-lastTick<.012 && t>=lastTick) return;
        dt=t>=lastTick?t-lastTick:1;
        lastTick=t;
        if(WorkArea!=Transform3D.Identity && stretch<1)
        {
            double scale=(1-stretch)*(1-yawn);
            if(Animal) scale*=Motion.Napping?0:1-Motion.Walk;
            mouse+=scale*(WorkArea.Transform(mouse)-mouse);
            key+=scale*(WorkArea.Transform(key)-key);
        }
        PoseBody(t,yaw,nod,bob,mouse,key);
        Solve(0,mouse,Math.Max(left,right),1.52*stretch+(Motion==null?0:Motion.MouseLift));
        double wave=0;
        if(Motion!=null)
        {
            wave=Motion.Wave;
            if(face!=null && Motion.Closed) closed=1;
        }
        if(expressions!=null)
        {
            var material=expressions.Get(mood,Motion.Closed);
            if(Shape.Material!=material) Shape.Material=Shape.BackMaterial=material;
        }
        Solve(3,key,Math.Max(first,second),1.52*stretch+1.88*yawn+1.81*wave+(Motion==null?0:Motion.KeyLift));
        double smile=mood==Mood.Happy?1:mood==Mood.Shy?.48:mood==Mood.Sad?-.93:mood==Mood.Angry?-.5:0;
        double brow=mood==Mood.Angry?-1:mood==Mood.Sad?1:mood==Mood.Shy?.48:0;
        double jaw=Math.Max(yawn,mood==Mood.Happy?.34:mood==Mood.Sleepy?.24:0);
        for(int i=0;i<rest.Length;i++)
        {
            Point3D p=rest[i];
            if(lips!=null && Motion.Talking) p.Y-=Motion.MouthOpen*lips[i];
            if(face!=null)
            {
                int j=i*4;
                p.Y+=face[j]*closed+face[j+1]*smile+face[j+2]*jaw+face[j+3]*brow;
                p.Z+=face[j+2]*jaw*.26;
            }
            if(parts!=null)
            {
                if(i<parts[1])
                {
                    if(i>=parts[0])
                    {
                        double free=Unit((Math.Abs(p.X)-.24)*3+Math.Max(0,-p.Z-.25));
                        p.X+=free*Motion.Hair;
                        p.Z+=free*.36*Motion.Flutter;
                    }
                    positions[i]=head.Transform(p);
                    continue;
                }
                if(i>=parts[2] && i<parts[3])
                {
                    positions[i]=chest.Transform(p);
                    continue;
                }
                if(i>=parts[3] && i<parts[4])
                {
                    double free=Unit((hip.Y+.48-p.Y)/1.02);
                    double lag=Math.Max(-.04,Motion.Tail)*free*free;
                    // Let the front panel ride up on the advancing thigh.
                    double push=Math.Min(.34,thighAdvance*.65)*free;
                    p.X+=free*.092+lag*.32;
                    p.Z+=lag+.10*free+push;
                    p.Y+=lag*lag*.6+push*push*.53;
                    positions[i]=pelvis.Transform(p);
                    continue;
                }
            }
            Point3D body=BodyPoint(p);
            int a=i-swayStart;
            if(sway!=null && a>=0 && a<sway.Length)
            {
                double amount=sway[a]/255.0;
                if(Animal)
                {
                    body=p+.32*(chest.Transform(p)-p);
                    double wag=Motion.Wag*amount;
                    body.X-=.12*wag*wag;
                    body.Z+=wag*.48;
                    body.Y+=.10*wag;
                }
                else
                {
                    if(parts!=null) body=chest.Transform(p);
                    body.X+=amount*Motion.Drift;
                    body.Z+=amount*(Motion.Flutter+.045*p.X*Motion.Drift);
                }
            }
            int offset=6*i;
            if((weights[offset]|weights[offset+1]|weights[offset+2]|weights[offset+3]|weights[offset+4]|weights[offset+5])==0)
            {
                positions[i]=body;
                continue;
            }
            Point3D q=body;
            for(int k=0;k<6;k++)
            {
                int value=weights[6*i+k];
                if(value==0) continue;
                double weight=value/255.0;
                Point3D moved=transforms[k].Transform(p);
                if(RecordedStride && Motion.WalkPose>0 && (k==2 || k==5))
                {
                    var finger=p-joints[k];
                    double curl=Motion.WalkPose*Unit((finger.Length-.128)*7);
                    moved.X+=(k==2?1:-1)*.068*curl;
                    moved.Y+=.049*curl;
                }
                if(k==2) moved=Flex(i,moved,mouse,-1,left,right,wheel,weight);
                if(k==5) moved=Flex(i,moved,key,1,first,second,0,weight);
                q+=(moved-body)*weight;
            }
            positions[i]=q;
        }
        surface.Positions=new Point3DCollection(positions);
    }
}
