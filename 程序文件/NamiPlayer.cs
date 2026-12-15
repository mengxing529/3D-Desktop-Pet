using System;
using System.IO;
using System.Windows.Media.Media3D;

// Desktop pose tables baked by NamiMotion.py. Shared by the control panel
// and desktop, with independent motion state for each view.
internal sealed class NamiPlayer
{
    internal const int Count=27;
    const int Size=3+4*Count, Walk=181, Wave=Walk+33, Keys=Wave+75, Mouse=Keys+150;
    static readonly int[] Parent={-1,0,1,1,3,4,5,5,5,5,5,0,11,12,1,1,15,16,17,17,17,17,17,0,23,24,1};
    internal sealed class Data
    {
        internal readonly Point3D[] Rest=new Point3D[Count];
        internal readonly float[] Normals,Weights;
        internal readonly byte[] Ids;
        internal readonly Quaternion[] Rotation=new Quaternion[(Mouse+90)*Count];
        internal readonly Point3D[] Root=new Point3D[Mouse+90];
        static Point3D ReadPoint(BinaryReader r)
        {
            var p=new Point3D(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            if(!(((Vector3D)p).Length<1)) throw new InvalidDataException("关节坐标无效");
            return p;
        }
        internal Data(BinaryReader input,int length,byte[] ids,float[] weights,float[] normals)
        {
            if(length!=4*(3*Count+Size*Root.Length)) throw new InvalidDataException("动作表大小不符");
            Ids=ids;Weights=weights;Normals=normals;
            for(int i=0;i<ids.Length;i+=4)
            {
                double total=0;
                for(int k=i;k<i+4;k++)
                {
                    if(ids[k]>=Count || !(weights[k]>=0 && weights[k]<=1)) throw new InvalidDataException("骨骼权重无效");
                    total+=weights[k];
                }
                if(Math.Abs(total-1)>.001) throw new InvalidDataException("骨骼权重总量无效");
            }
            for(int i=0;i<Count;i++) Rest[i]=ReadPoint(input);
            for(int frame=0;frame<Root.Length;frame++)
            {
                Root[frame]=ReadPoint(input);
                for(int i=0;i<Count;i++)
                {
                    var q=new Quaternion(input.ReadSingle(),input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                    if(!(Math.Abs(q.X*q.X+q.Y*q.Y+q.Z*q.Z+q.W*q.W-1)<.001)) throw new InvalidDataException("骨骼旋转无效");
                    q.Normalize();
                    Rotation[frame*Count+i]=q;
                }
            }
        }
    }
    internal readonly Data Source;
    internal readonly Matrix3D[] Bones=new Matrix3D[Count];
    internal readonly float[] Palette=new float[Count*16];
    internal bool Cpu;
    readonly MeshGeometry3D mesh;
    readonly Point3D[] rest,points;
    readonly Quaternion[] current=new Quaternion[Count];
    Point3D root;
    double last=-1,walkTime,gesture=-100,idleMix,previousDistance;
    bool greeting;
    internal bool Resting(double now,double quiet)
    {
        return quiet>5.3 || (now-gesture<2.2 && quiet>.1);
    }
    internal NamiPlayer(Data data,MeshGeometry3D surface)
    {
        Source=data;mesh=surface;
        rest=new Point3D[surface.Positions.Count];surface.Positions.CopyTo(rest,0);
        points=new Point3D[rest.Length];
    }
    static double Unit(double v) {return Math.Min(1,Math.Max(0,v));}
    static Quaternion Mix(Quaternion a,Quaternion b,double t)
    {
        return t<=0?a:t>=1?b:Quaternion.Slerp(a,b,t,true);
    }
    Quaternion At(int frame,int bone) {return Source.Rotation[frame*Count+bone];}
    Quaternion Grid(int start,int width,double x,double z,int bone)
    {
        double u=Math.Min(width-1.00001,Math.Max(0,x/16));
        double v=Math.Min(3.99999,Math.Max(0,(z-158)/16));
        int frame=start+(int)v*width+(int)u;
        u-=(int)u;v-=(int)v;
        return Mix(Mix(At(frame,bone),At(frame+1,bone),u),
                   Mix(At(frame+width,bone),At(frame+width+1,bone),u),v);
    }
    internal void Greet(double t) {gesture=t;}
    internal void Update(double t,CrewMotion motion,Point3D key,Point3D mouse,double press,
                         double left,double right,double wheel,double quiet)
    {
        double dt=last<0?0:Math.Min(.12,Math.Max(0,t-last));
        bool initial=last<0;
        last=t;
        double walk=motion.WalkPose;
        // Advance the stride with actual route distance, including the
        // shorter route on a narrow screen. Keep stepping through turns.
        if(walk>0 && !motion.Returning)
        {
            double distance=Math.Abs(motion.Excursion-previousDistance)*motion.RouteScale;
            walkTime+=Math.Min(dt*39,Math.Max(dt*12,distance*105));
        }
        else walkTime=0;
        previousDistance=motion.Excursion;
        if(!greeting && motion.Wave>0 && t-gesture>2.5) Greet(t);
        greeting=motion.Wave>0;
        double wave=(t-gesture)*30;
        if((motion.HandsBusy || quiet<.1 && !motion.HoverX.HasValue) && !motion.Napping && wave>5)
            { gesture=-100;wave=1000; }
        double waving=motion.Napping?0:Unit(wave/8)*Unit((70-wave)/16);
        double rest=motion.Napping?1:Unit((quiet-5)/1.35);
        idleMix=initial?rest:idleMix+(rest-idleMix)*(1-Math.Exp(-dt*(rest<idleMix?23:6)));
        double wait=t*30%180, step=walkTime%32;
        int a=(int)wait,b=Walk+(int)step,g=Wave+(int)Math.Min(73,Math.Max(0,wave));
        var home=Source.Rest[0];
        var standing=Source.Root[a]+(wait-a)*(Source.Root[a+1]-Source.Root[a]);
        var moving=Source.Root[b]+(step-(int)step)*(Source.Root[b+1]-Source.Root[b]);
        var goal=home+idleMix*(standing-home);
        goal+=walk*(moving-goal);
        double follow=initial?1:1-Math.Exp(-dt*35);
        root=initial?goal:root+follow*(goal-root);
        for(int i=0;i<Count;i++)
        {
            Quaternion q;
            if(i>=3 && i<=10)
            {
                double u=mouse.X*1000+152,v=mouse.Z*1000;
                q=Grid(Mouse,6,u,v,i);
                if(i==7 || i==8)
                {
                    double click=i==7?Math.Max(left,Math.Abs(wheel)):right;
                    q=Mix(q,Grid(Mouse+(i==7?30:60),6,u,v,i),click);
                }
            }
            else
            {
                double u=key.X*1000+40,v=key.Z*1000;
                q=Mix(Grid(Keys,15,u,v,i),Grid(Keys+75,15,u,v,i),press);
            }
            q=Mix(q,Mix(At(a,i),At(a+1,i),wait-a),idleMix);
            if(waving>0) q=Mix(q,Mix(At(g,i),At(g+1,i),wave-(int)wave),waving);
            if(i==2)
            {
                double look=motion.HoverX.HasValue?motion.HoverX.Value*16:(mouse.X+.11)*155;
                q*=new Quaternion(new Vector3D(0,1,0),look+Math.Sin(t*1.8)*1.2);
                q*=new Quaternion(new Vector3D(1,0,0),motion.Napping?26:1.2*Math.Sin(t*2.5)+10*motion.Pat);
            }
            double amount=motion.Returning && i>=3 && i<=22 && (i<=10 || i>=15)?walk*walk*walk:walk;
            q=Mix(q,Mix(At(b,i),At(b+1,i),step-(int)step),amount);
            current[i]=initial?q:Mix(current[i],q,follow);
            var m=Matrix3D.Identity;
            m.RotateAt(current[i],Source.Rest[i]);
            if(i==0)m.Translate(root-home);
            else m.Append(Bones[Parent[i]]);
            Bones[i]=m;
            int k=i*16;
            Palette[k]=(float)m.M11;Palette[k+1]=(float)m.M12;Palette[k+2]=(float)m.M13;
            Palette[k+4]=(float)m.M21;Palette[k+5]=(float)m.M22;Palette[k+6]=(float)m.M23;
            Palette[k+8]=(float)m.M31;Palette[k+9]=(float)m.M32;Palette[k+10]=(float)m.M33;
            Palette[k+12]=(float)m.OffsetX;Palette[k+13]=(float)m.OffsetY;Palette[k+14]=(float)m.OffsetZ;Palette[k+15]=1;
        }
        if(Cpu) ApplyCpu();
    }
    internal void ApplyCpu()
    {
        for(int i=0;i<rest.Length;i++)
        {
            var p=new Point3D();
            for(int j=i*4;j<i*4+4;j++)
            {
                if(Source.Weights[j]==0) break;
                p+=Source.Weights[j]*(Vector3D)Bones[Source.Ids[j]].Transform(rest[i]);
            }
            points[i]=p;
        }
        mesh.Positions=new Point3DCollection(points);
    }
}
