using System;
using System.IO;
using System.Windows.Media.Media3D;

// CMU takes, stripped of their T pose and camera-space translation by 动捕/bake.py.
internal sealed class Capture
{
    internal enum Take { Walk, Wait, Wave, Stretch }
    private const int Width=33;
    private static readonly float[][] clips=Load();
    private readonly double[] pose=new double[Width];
    internal Take Current { get; private set; }
    internal double Frame { get; private set; }
    internal double Weight { get; private set; }

    private static float[][] Load()
    {
        var data=new float[4][];
        using(var reader=new BinaryReader(typeof(Capture).Assembly.GetManifestResourceStream("motion.bin")))
        {
            for(int i=0;i<data.Length;i++)
            {
                int count=reader.ReadInt32()*Width;
                var samples=new float[count];
                for(int j=0;j<count;j++) samples[j]=reader.ReadSingle();
                data[i]=samples;
            }
        }
        return data;
    }

    internal void Sample(Take take,double progress,double weight)
    {
        Current=take;
        Weight=weight;
        var data=clips[(int)take];
        Frame=Math.Min(1,Math.Max(0,progress))*(data.Length/Width-1);
        int a=(int)Frame*Width,b=Math.Min(a+Width,data.Length-Width);
        double blend=Frame-(int)Frame;
        for(int i=0;i<Width;i++)
            pose[i]=data[a+i]+blend*(data[b+i]-data[a+i]);
    }

    internal double Distance { get { return pose[0]; } }
    internal double Facing { get { return pose[1]; } }
    internal double Offset { get { return pose[2]*Weight; } }
    internal double Height { get { return pose[3]*Weight; } }
    internal double HipTurn { get { return pose[4]*Weight; } }
    internal double HipTilt { get { return pose[5]*Weight; } }
    internal double Twist { get { return pose[6]*Weight; } }
    internal double Tilt { get { return pose[7]*Weight; } }
    internal double Lean { get { return pose[8]*Weight; } }
    internal double Look { get { return pose[9]*Weight; } }
    internal double Nod { get { return pose[10]*Weight; } }
    internal double WaveSwing { get { return -pose[17]; } }

    // The actor waves with the right hand. Mirror that arm for the keyboard side.
    internal Vector3D Wrist(int side)
    {
        int j=Current==Take.Wave?11:11+side*11;
        return new Vector3D(Current==Take.Wave?-pose[j]:pose[j],pose[j+1],pose[j+2]);
    }
    internal Vector3D Upper(int side)
    {
        int j=Current==Take.Wave?14:14+side*11;
        return new Vector3D(Current==Take.Wave?-pose[j]:pose[j],pose[j+1],pose[j+2]);
    }
    internal void Foot(int side,out double z,out double lift,out double pitch,out double bend)
    {
        int j=18+side*11;
        z=pose[j];
        lift=pose[j+1];
        pitch=pose[j+2];
        bend=pose[j+3]-.5*z;
    }
}
