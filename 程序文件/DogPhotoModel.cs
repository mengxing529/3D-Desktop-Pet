using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

internal sealed partial class PetModel
{
    private MeshGeometry3D dogFace;
    private Point3D[] dogRestPose;

    private void AddDogPhoto(BitmapSource original)
    {
        // Trace the dog's outline in photo coordinates. The face samples the original image directly.
        Point[] outline = SmoothOutline(new PointCollection {
            new Point(.005,.53), new Point(.012,.36), new Point(.07,.24), new Point(.16,.17),
            new Point(.205,.092), new Point(.216,.019), new Point(.267,.035), new Point(.304,.068),
            new Point(.44,.023), new Point(.58,.017), new Point(.69,.04), new Point(.76,.107),
            new Point(.836,.142), new Point(.923,.24), new Point(.978,.34), new Point(.995,.48),
            new Point(.994,.73), new Point(.94,.942), new Point(.855,.992), new Point(.24,.997),
            new Point(.10,.96), new Point(.041,.878), new Point(.008,.74)
        });
        const double height = 2.40;
        double width = height * original.PixelWidth / original.PixelHeight;
        baseOffset = height / 2 - .94;

        const int rings = 12;
        dogFace = new MeshGeometry3D();
        for (int ring = 0; ring <= rings; ring++)
        {
            double radius = (double)ring / rings;
            foreach (Point point in outline)
            {
                double u = .50 + (point.X - .50) * radius;
                double v = .52 + (point.Y - .52) * radius;
                dogFace.Positions.Add(PhotoPoint(u, v, radius, width, height));
                dogFace.TextureCoordinates.Add(new Point(u,v));
            }
        }
        for (int ring = 0; ring < rings; ring++)
            for (int i = 0; i < outline.Length; i++)
            {
                int a = ring * outline.Length + i;
                int b = ring * outline.Length + (i+1) % outline.Length;
                int c = b + outline.Length;
                int d = a + outline.Length;
                AddTriangles(dogFace,a,b,c,d);
            }
        var front = new MaterialGroup();
        front.Children.Add(new DiffuseMaterial(PetCanvas.Paint(0,0,0)));
        front.Children.Add(new EmissiveMaterial(new ImageBrush(original) { Stretch = Stretch.Fill }));
        front.Freeze();
        Shape.Children.Add(new GeometryModel3D(dogFace, front));
        dogRestPose = new Point3D[dogFace.Positions.Count];
        dogFace.Positions.CopyTo(dogRestPose, 0);
    }

    private static Point3D PhotoPoint(double u, double v, double radius, double width, double height)
    {
        double x = (u - .5) * width;
        double y = (.5 - v) * height;
        double bulge = 1 - radius * radius;
        double nose = Math.Exp(-30*(u-.55)*(u-.55)-40*(v-.40)*(v-.40));
        return new Point3D(x, y, .025 + (.055 + .26 * nose) * bulge);
    }

    private void AnimateDog(double time, Mood mood, Point pointer, double nod)
    {
        double sway = .026 * Math.Sin(time * 5.8) + pointer.X * .15;
        double breath = .042 * Math.Sin(time * (mood == Mood.Sleepy ? 1.8 : 3.3));
        double attitude = mood == Mood.Happy ? -.024 : mood == Mood.Sleepy ? .16 :
            mood == Mood.Angry ? .083 : mood == Mood.Shy ? .052 : mood == Mood.Sad ? .107 : 0;
        torso.OffsetY = baseOffset + breath * .17;
        var positions = new Point3DCollection(dogRestPose.Length);
        for (int i = 0; i < dogRestPose.Length; i++)
        {
            Point3D rest = dogRestPose[i];
            Point uv = dogFace.TextureCoordinates[i];
            double head = Math.Max(0, Math.Min(1, (1-uv.Y) * 2.1));
            double cheek = Math.Exp(-15*(uv.X-.52)*(uv.X-.52) - 6*(uv.Y-.38)*(uv.Y-.38));
            double tongue = Math.Exp(-95*(uv.X-.53)*(uv.X-.53)-42*(uv.Y-.79)*(uv.Y-.79));
            double down = (.158*nod + attitude + pointer.Y*.25) * head * (.65 + .4*cheek);
            double look = pointer.X * head * (.43 + .37*cheek);
            positions.Add(new Point3D(rest.X + look + tongue*sway + rest.X*breath*(1-head),
                rest.Y - down + tongue*breath*.26,
                rest.Z + (rest.Y*.16+.045) * head * nod - pointer.X*rest.X*head*.42));
        }
        dogFace.Positions = positions;
    }

    private static Point[] SmoothOutline(PointCollection source)
    {
        for (int round = 0; round < 2; round++)
        {
            var smooth = new PointCollection();
            for (int i = 0; i < source.Count; i++)
            {
                Point a = source[i], b = source[(i+1) % source.Count];
                smooth.Add(a + (b-a)*.25);
                smooth.Add(a + (b-a)*.75);
            }
            source = smooth;
        }
        var points = new Point[source.Count];
        source.CopyTo(points,0);
        return points;
    }
}

