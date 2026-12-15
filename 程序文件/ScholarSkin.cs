using System;
using System.Windows.Media.Media3D;

internal sealed partial class WorkRig
{
    private static readonly Material Linen=PetModel.ColorMaterial(255,247,223), Trim=PetModel.ColorMaterial(188,182,162),
        Pine=PetModel.ColorMaterial(24,101,100), Deep=PetModel.ColorMaterial(17,65,76),
        Jade=PetModel.ColorMaterial(51,149,132), Leather=PetModel.ColorMaterial(98,49,36),
        Chestnut=PetModel.ColorMaterial(91,44,32), Coffee=PetModel.ColorMaterial(52,28,30),
        Copper=PetModel.ColorMaterial(136,65,37), Gold=PetModel.ColorMaterial(246,179,78),
        Iris=PetModel.ColorMaterial(61,125,108), Lip=PetModel.ColorMaterial(113,46,40);
    private Model3DGroup mouth;
    private AxisAngleRotation3D[] brows;
    private ScaleTransform3D cheeks;
    private double lipY,lipZ;
    private Mood shownMood;
    private readonly ScaleTransform3D openJaw=new ScaleTransform3D();

    // Smooth tapered cross sections for the face, tailored vest and boots.
    // Each row is height, half width, half depth and depth offset.
    private static void Loft(Model3DGroup group,Material color,params double[] rows)
    {
        const int n=36;
        var mesh=new MeshGeometry3D();
        for(int i=0;i<rows.Length;i+=4)
            for(int j=0;j<n;j++)
            {
                double a=j*2*Math.PI/n;
                mesh.Positions.Add(new Point3D(Math.Cos(a)*rows[i+1],rows[i],rows[i+3]-Math.Sin(a)*rows[i+2]));
            }
        JoinRings(group,color,mesh,n);
    }

    private static void JoinRings(Model3DGroup group,Material color,MeshGeometry3D mesh,int n)
    {
        for(int i=0;i<mesh.Positions.Count-n;i++)
        {
            int j=(i+1)%n==0?i+1-n:i+1;
            mesh.TriangleIndices.Add(i); mesh.TriangleIndices.Add(j); mesh.TriangleIndices.Add(i+n);
            mesh.TriangleIndices.Add(j); mesh.TriangleIndices.Add(j+n); mesh.TriangleIndices.Add(i+n);
        }
        mesh.Freeze();
        group.Children.Add(new GeometryModel3D(mesh,color) { BackMaterial=color });
    }

    private static Point3D P(double x,double y,double z) { return new Point3D(x,y,z); }

    private static void Curve(Model3DGroup group,Material color,double width,Point3D start,Point3D bend,Point3D end,bool taper=false)
    {
        const int n=10;
        var mesh=new MeshGeometry3D();
        var normal=new Vector3D(0,0,1);
        for(int i=0;i<=16;i++)
        {
            double t=i/16.0,s=1-t;
            var mid=start+(bend-start)*(2*s*t)+(end-start)*(t*t);
            var axis=(bend-start)*s+(end-bend)*t;
            axis.Normalize();
            var side=Vector3D.CrossProduct(normal,axis);
            if(side.Length<.001) side=Vector3D.CrossProduct(new Vector3D(0,1,0),axis);
            side.Normalize();
            normal=Vector3D.CrossProduct(axis,side);
            double r=width*(taper ? Math.Pow(Math.Max(.0001,Math.Sin(Math.PI*t)),.65)*(1.32-.66*t):1);
            for(int j=0;j<n;j++)
            {
                double a=j*2*Math.PI/n;
                mesh.Positions.Add(mid+side*(Math.Cos(a)*r)+normal*(Math.Sin(a)*r*(taper?.65:1)));
            }
        }
        JoinRings(group,color,mesh,n);
    }

    private void FaceControls(double y,double z,double eyeY,double eyeZ,double cheekY,double cheekZ,double spacing)
    {
        lipY=y; lipZ=z;
        shownMood=(Mood)(-1);
        openJaw.CenterY=y;
        openJaw.CenterZ=z;
        mouth=new Model3DGroup {Transform=openJaw};
        head.Children.Add(mouth);
        brows=new AxisAngleRotation3D[2];
        cheeks=new ScaleTransform3D(1,1,1,0,cheekY,cheekZ);
        var blush=new Model3DGroup {Transform=cheeks};
        head.Children.Add(blush);
        for(int i=0;i<2;i++)
        {
            int s=i*2-1;
            double x=spacing*s,by=eyeY+(Scholar?.145:.19);
            Part(blush,Blush,x*1.46,cheekY,cheekZ,.072,.024,.021,6*s);
            brows[i]=new AxisAngleRotation3D(new Vector3D(0,0,1),0);
            var brow=new Model3DGroup {Transform=new RotateTransform3D(brows[i],P(x,by,eyeZ))};
            Curve(brow,Scholar?Coffee:Hair,.019,P(x-.094,by,eyeZ-.017),P(x,by+.04,eyeZ+.01),P(x+.094,by,eyeZ-.017),true);
            head.Children.Add(brow);
        }
    }

    private void Express(Mood mood,double yawn)
    {
        if(yawn>.14) mood=Mood.Sleepy;
        openJaw.ScaleY=1+1.05*yawn;
        openJaw.ScaleX=1+.55*yawn;
        if(mood!=shownMood)
        {
            shownMood=mood;
            double angle=mood==Mood.Angry?24:mood==Mood.Sad?-22:mood==Mood.Shy?-12:4;
            brows[0].Angle=-angle; brows[1].Angle=angle;
            cheeks.ScaleY=mood==Mood.Shy?2.6:mood==Mood.Happy?1.65:1;
            cheeks.ScaleZ=mood==Mood.Shy?1.7:1;
            mouth.Children.Clear();
            if(mood==Mood.Happy)
            {
                Part(mouth,Lip,0,lipY,lipZ,.093,.061,.023);
                Part(mouth,Linen,0,lipY+.029,lipZ+.016,.078,.022,.015);
                Part(mouth,Blush,0,lipY-.031,lipZ+.019,.049,.021,.012);
            }
            else if(mood==Mood.Sleepy) Part(mouth,Lip,0,lipY,lipZ,.038,.05,.018);
            else
            {
                double d=mood==Mood.Angry || mood==Mood.Sad?-.032:mood==Mood.Shy?.012:.023;
                Curve(mouth,Lip,.014,P(-.074,lipY+d,lipZ),P(0,lipY-d,lipZ+.029),P(.074,lipY+d,lipZ));
            }
        }
    }

    private void DressScholar()
    {
        Part(body,Jean,0,-.57,-.13,.43,.205,.29);
        Part(body,Skin,0,.16,-.018,.153,.22,.149);
        Loft(body,Pine,-.577,.33,.245,-.056, -.538,.415,.276,-.05, -.27,.428,.291,-.044,
            -.078,.481,.31,-.031, .053,.455,.265,-.045, .139,.224,.167,-.036, .136,.008,.009,-.04);
        Loft(body,Deep,-.593,.367,.255,-.046,-.565,.417,.281,-.051,-.505,.421,.285,-.05);
        Part(body,Linen,0,.065,.184,.185,.158,.086);
        Part(body,Leather,0,.033,.277,.046,.105,.018);
        Part(body,Gold,0,.101,.278,.054,.043,.033);
        for(int i=0;i<3;i++) Part(body,Gold,0,-.206-i*.112,.254-i*.009,.023,.023,.016);
        for(int s=-1;s<=1;s+=2)
        {
            Part(body,Linen,.426*s,-.066,-.033,.182,.187,.19);
            Part(body,Linen,.128*s,.12,.201,.064,.145,.056,-s*40);
            Curve(body,Deep,.033,P(.217*s,.129,.101),P(.162*s,.049,.284),P(0,-.159,.276));
            Curve(body,Jade,.012,P(.218*s,.137,.13),P(.175*s,.034,.308),P(0,-.166,.302));
            Part(body,Jean,s*.238,-.645,.145,.198,.185,.40);
            Part(body,Jean,s*.254,-.884,.401,.165,.347,.155);
            Part(body,Ink,s*.254,-1.104,.415,.17,.078,.156);
            Part(body,Linen,s*.254,-1.18,.409,.135,.121,.14);
            var shoe=new Model3DGroup {Transform=new TranslateTransform3D(s*.262,-1.298,.495)};
            body.Children.Add(shoe);
            Loft(shoe,Leather,-.093,.172,.282,0, -.012,.172,.277,0, .071,.157,.225,-.032,
                .131,.115,.128,-.078, .143,.01,.015,-.078);
            Part(shoe,Ink,0,-.089,0,.188,.054,.297);
            for(int i=0;i<3;i++) Part(shoe,Gold,0,.098-i*.018,.054+i*.045,.087,.013,.014);
        }
        Part(body,Deep,.237,-.164,.222,.108,.033,.021);
        Part(body,Gold,.27,-.123,.229,.013,.066,.012,8);
        Part(body,Jade,.27,-.07,.231,.021,.029,.016);
        // Jaw, cheeks and temples follow the same profile in all viewing angles.
        Loft(head,Skin,.178,.01,.022,.198, .199,.134,.171,.175, .276,.268,.31,.122,
            .376,.36,.381,.077, .48,.421,.418,.055, .633,.455,.44,.021,
            .84,.456,.445,.002, 1.05,.391,.394,-.022, 1.157,.211,.28,-.072, 1.19,.02,.018,-.092);
        Part(head,Coffee,0,.788,-.143,.515,.518,.508);
        Part(head,Chestnut,0,.935,-.085,.528,.448,.535);
        Part(head,Shade,0,.461,.482,.041,.019,.019);
        Part(head,Skin,0,.486,.475,.052,.048,.048);
        FaceControls(.348,.461,.58,.441,.46,.384,.171);
        var gaze=new Model3DGroup {Transform=eyes};
        eyes.CenterY=.58;
        head.Children.Add(gaze);
        for(int s=-1;s<=1;s+=2)
        {
            Part(head,Skin,s*.456,.532,.008,.086,.123,.077);
            Part(head,Shade,s*.474,.525,.069,.046,.071,.018);
            Part(head,Coffee,s*.425,.771,-.015,.1,.234,.215,s*6);
            Part(gaze,Linen,s*.174,.579,.428,.091,.073,.037);
            Part(gaze,Coffee,s*.164,.578,.452,.062,.074,.029);
            Part(gaze,Iris,s*.164,.574,.467,.05,.061,.023);
            Part(gaze,Black,s*.164,.587,.484,.034,.045,.015);
            Part(gaze,Linen,s*.164-.014,.608,.503,.016,.018,.01);
            Curve(gaze,Coffee,.013,P(s*.083,.609,.462),P(s*.17,.678,.478),P(s*.273,.612,.422));
            for(int j=0;j<8;j++)
            {
                double a=j*Math.PI/4,b=(j+1)*Math.PI/4,c=(a+b)/2;
                Curve(head,Ink,.013,P(s*.185+.153*Math.Cos(a),.569+.136*Math.Sin(a),.522),
                    P(s*.185+.166*Math.Cos(c),.569+.148*Math.Sin(c),.522),
                    P(s*.185+.153*Math.Cos(b),.569+.136*Math.Sin(b),.522));
            }
            Part(head,Gold,s*.345,.593,.515,.028,.022,.018);
            Curve(head,Ink,.013,P(s*.337,.585,.522),P(s*.434,.61,.314),P(s*.48,.616,.016));
            for(int i=0;i<4;i++)
            {
                double dx=.045*i;
                Curve(head,i%2==0?Chestnut:Coffee,.108,
                    P(s*(.24+dx),1.25-.035*i,-.10),P(s*(.677-dx*.6),.86,-.34+.127*i),
                    P(s*(.383+.029*i),.351+.06*i,-.205+.139*i),true);
            }
        }
        Curve(head,Gold,.015,P(-.038,.592,.521),P(0,.635,.525),P(.038,.592,.521));
        Curve(head,Chestnut,.19,P(.24,1.19,.035),P(-.56,1.21,.411),P(-.45,.597,.201),true);
        Curve(head,Copper,.163,P(.26,1.298,.134),P(-.29,1.198,.584),P(-.404,.697,.322),true);
        Curve(head,Chestnut,.169,P(.31,1.25,.15),P(.122,1.066,.576),P(-.259,.748,.49),true);
        Curve(head,Coffee,.095,P(.215,1.109,.261),P(.13,.854,.517),P(-.074,.78,.479),true);
        Curve(head,Chestnut,.139,P(.177,1.241,.092),P(.52,1.034,.443),P(.416,.609,.296),true);
        Curve(head,Copper,.076,P(.192,1.233,.135),P(.365,1.025,.522),P(.379,.815,.371),true);
        Curve(head,Chestnut,.06,P(-.105,1.29,-.037),P(-.186,1.571,-.08),P(-.312,1.43,.052),true);
    }
}
