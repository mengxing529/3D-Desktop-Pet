using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

internal sealed partial class PetModel
{
    public readonly Model3DGroup Shape = new Model3DGroup();
    private double baseOffset;
    private AxisAngleRotation3D reliefTilt;
    private readonly TranslateTransform3D torso = new TranslateTransform3D();
    public Material Fur { get; private set; }
    public Material Paw { get; private set; }
    private ScaleTransform3D leftEye, rightEye, mouth;
    private AxisAngleRotation3D tail;
    private static readonly MeshGeometry3D Ball = Sphere(14,24);
    private static readonly MeshGeometry3D SmoothBall = Sphere(36,60);

    internal WorkRig Worker { get; private set; }
    internal PetModel(WorkRig rig,ArmSkin binding)
    {
        Skin=binding;
        Worker=rig;
        Shape.Children.Add(rig.Shape);
    }

    public ArmSkin Skin { get; private set; }
    private AxisAngleRotation3D photoYaw,photoPitch,photoRoll;
    public PetModel(Model3D mesh,bool photo=false)
    {
        Shape.Children.Add(mesh);
        if(photo)
        {
            var center=new Point3D(0,.54,.05);
            var transform=new Transform3DGroup();
            photoYaw=new AxisAngleRotation3D(new Vector3D(0,1,0),0);
            photoPitch=new AxisAngleRotation3D(new Vector3D(1,0,0),0);
            photoRoll=new AxisAngleRotation3D(new Vector3D(0,0,1),0);
            transform.Children.Add(new RotateTransform3D(photoYaw,center));
            transform.Children.Add(new RotateTransform3D(photoPitch,center));
            transform.Children.Add(new RotateTransform3D(photoRoll,center));
            transform.Children.Add(torso);
            Shape.Transform=transform;
        }
    }

    public PetModel(BitmapSource picture, bool photoDog)
    {
        Shape.Transform = torso;
        if (picture != null)
        {
            if (photoDog) AddDogPhoto(picture);
            else AddRelief(picture);
            return;
        }
        Material rust = ColorMaterial(188, 88, 58), orange = ColorMaterial(251, 162, 100),
            cream = ColorMaterial(255, 236, 203), dark = ColorMaterial(53, 43, 42), pink = ColorMaterial(241, 131, 121);
        Fur = orange;
        Paw = cream;
        Model3DGroup back = new Model3DGroup();
        tail = new AxisAngleRotation3D(new Vector3D(0, 0, 1), 0);
        back.Transform = new RotateTransform3D(tail, new Point3D(0.35, -0.65, -0.22));
        back.Children.Add(Ellipsoid(.66,-.51,-.38,.19,.40,.21,rust, -42));
        back.Children.Add(Ellipsoid(.83,-.30,-.39,.14,.19,.17,cream, -42));
        Shape.Children.Add(back);
        Shape.Children.Add(Ellipsoid(0,-.51,-.02,.48,.53,.34,orange));
        Shape.Children.Add(Ellipsoid(0,-.61,.28,.31,.27,.11,cream));
        for (int side = -1; side <= 1; side += 2)
        {
            Shape.Children.Add(Ellipsoid(side*.40,.66,-.04,.19,.42,.18,rust, -side*26));
            Shape.Children.Add(Ellipsoid(side*.43,.73,.107,.104,.23,.058,pink, -side*26));
        }
        Shape.Children.Add(Ellipsoid(0,.23,0,.64,.54,.46,orange));
        Shape.Children.Add(Ellipsoid(-.23,.03,.355,.33,.21,.15,cream, 11));
        Shape.Children.Add(Ellipsoid(.23,.03,.355,.33,.21,.15,cream, -11));
        Shape.Children.Add(Ellipsoid(0,-.048,.508,.105,.061,.062,dark));
        Shape.Children.Add(Ellipsoid(-.325,.09,.422,.077,.036,.035,pink));
        Shape.Children.Add(Ellipsoid(.325,.09,.422,.077,.036,.035,pink));
        leftEye = new ScaleTransform3D(.058,.086,.039);
        rightEye = new ScaleTransform3D(.058,.086,.039);
        mouth = new ScaleTransform3D(.087,.025,.029);
        Shape.Children.Add(Part(-.247,.275,.439,leftEye,dark,0));
        Shape.Children.Add(Part(.247,.275,.439,rightEye,dark,0));
        Shape.Children.Add(Part(0,-.137,.467,mouth,dark,0));
    }

    public double Animate(double seconds, Mood mood, Point pointer, double nod, double click=0)
    {
        double bob = Math.Sin(seconds * (mood == Mood.Sleepy ? 1.9 : 3.3)) * .023;
        if (mood == Mood.Happy) bob += Math.Abs(Math.Sin(seconds * 4)) * .040;
        torso.OffsetY = baseOffset + bob;
        if(photoYaw!=null)
        {
            photoYaw.Angle=pointer.X*44;
            photoPitch.Angle=pointer.Y*28+nod*6;
            photoRoll.Angle=click*4;
            torso.OffsetY=.013*Math.Sin(seconds*2.8)-.045*nod-.02*Math.Abs(click);
            return torso.OffsetY;
        }
        if (dogFace != null)
        {
            AnimateDog(seconds, mood, pointer, nod);
            return bob;
        }
        if (tail == null)
        {
            if (reliefTilt != null)
                reliefTilt.Angle = pointer.X * 16 + (mood == Mood.Shy ? -7 : mood == Mood.Sleepy ? 8 :
                    mood == Mood.Sad ? 5 : mood == Mood.Angry ? Math.Sin(seconds * 20) * 3 : 0);
            return bob;
        }
        tail.Angle = Math.Sin(seconds * 3.4) * (mood == Mood.Happy ? 24 : 13);
        bool blink = (seconds + 2.5) % 4.4 < .14;
        leftEye.ScaleY = rightEye.ScaleY = blink || mood == Mood.Sleepy ? .014 : mood == Mood.Happy ? .048 : .086;
        mouth.ScaleY = mood == Mood.Happy ? .058 : mood == Mood.Sad ? .039 : .019;
        return bob;
    }

    internal static GeometryModel3D Ellipsoid(double x, double y, double z, double sx, double sy, double sz,
        Material material, double angle = 0)
    {
        return Part(x, y, z, new ScaleTransform3D(sx, sy, sz), material, angle);
    }

    private static GeometryModel3D Part(double x, double y, double z, Transform3D size, Material material, double angle)
    {
        Transform3DGroup transforms = new Transform3DGroup();
        transforms.Children.Add(size);
        if (angle != 0)
            transforms.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), angle)));
        transforms.Children.Add(new TranslateTransform3D(x, y, z));
        var scale=size as ScaleTransform3D;
        return new GeometryModel3D(scale!=null && scale.ScaleX>.48 ? SmoothBall : Ball, material) { Transform = transforms };
    }

    internal static Material ColorMaterial(byte r, byte g, byte b)
    {
        Material material = new DiffuseMaterial(PetCanvas.Paint(r, g, b));
        material.Freeze();
        return material;
    }

    private static MeshGeometry3D Sphere(int lat, int lon)
    {
        MeshGeometry3D mesh = new MeshGeometry3D();
        for (int row = 0; row <= lat; row++)
            for (int col = 0; col <= lon; col++)
            {
                double a = Math.PI * row / lat, b = 2 * Math.PI * col / lon;
                Vector3D normal = new Vector3D(Math.Sin(a)*Math.Cos(b), Math.Cos(a), Math.Sin(a)*Math.Sin(b));
                mesh.Positions.Add(new Point3D(normal.X, normal.Y, normal.Z));
                mesh.Normals.Add(normal);
                if (row == lat || col == lon) continue;
                int index = row * (lon + 1) + col;
                AddTriangles(mesh, index, index + 1, index + lon + 2, index + lon + 1);
            }
        mesh.Freeze();
        return mesh;
    }

    private void AddRelief(BitmapSource picture)
    {
        const int cells = 40;
        var small = new FormatConvertedBitmap(new TransformedBitmap(picture,
            new ScaleTransform((double)cells / picture.PixelWidth, (double)cells / picture.PixelHeight)),
            PixelFormats.Bgra32, null, 0);
        int cols = small.PixelWidth, rows = small.PixelHeight;
        byte[] pixels = new byte[cols * rows * 4];
        small.CopyPixels(pixels, cols * 4, 0);
        bool[,] visible = new bool[cols, rows];
        long red = 0, green = 0, blue = 0;
        int count = 0;
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                int i = (y * cols + x) * 4;
                if (pixels[i + 3] < 38) continue;
                visible[x, y] = true;
                blue += pixels[i];
                green += pixels[i + 1];
                red += pixels[i + 2];
                count++;
            }
        if (count == 0) return;
        // Distance from the silhouette gives the front and back a rounded volume.
        double[,] depth = new double[cols + 1, rows + 1];
        for (int y = 0; y <= rows; y++)
            for (int x = 0; x <= cols; x++)
            {
                int distance = Math.Min(Math.Min(x, cols - x), Math.Min(y, rows - y));
                for (int dy = -5; dy <= 4; dy++)
                    for (int dx = -5; dx <= 4; dx++)
                        if (!Filled(visible, x + dx, y + dy))
                            distance = Math.Min(distance, Math.Max(Math.Abs(dx * 2 + 1), Math.Abs(dy * 2 + 1)) / 2);
                depth[x, y] = .055 + .115 * Math.Sqrt(Math.Min(5, distance) / 5.0);
            }
        double aspect = (double)picture.PixelWidth / picture.PixelHeight;
        double width = Math.Min(2.37, aspect * 2.27), height = width / aspect;
        baseOffset = -.88 + height / 2;
        EnableReliefTilt();
        MeshGeometry3D face = new MeshGeometry3D(), shell = new MeshGeometry3D();
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                if (!visible[x, y]) continue;
                double l = (double)x / cols, r = (x + 1.0) / cols, t = (double)y / rows, b = (y + 1.0) / rows;
                Point3D a = new Point3D((l-.5)*width, (.5-t)*height, depth[x,y]);
                Point3D c = new Point3D((r-.5)*width, (.5-b)*height, depth[x+1,y+1]);
                Point3D topRight = new Point3D(c.X, a.Y, depth[x+1,y]);
                Point3D bottomLeft = new Point3D(a.X, c.Y, depth[x,y+1]);
                Quad(face, a, bottomLeft, c, topRight);
                face.TextureCoordinates.Add(new Point(l,t));
                face.TextureCoordinates.Add(new Point(l,b));
                face.TextureCoordinates.Add(new Point(r,b));
                face.TextureCoordinates.Add(new Point(r,t));
                Point3D backA = Back(a), backB = Back(bottomLeft), backC = Back(c), backD = Back(topRight);
                Quad(shell, backA, backD, backC, backB);
                if (!Filled(visible, x - 1, y)) Quad(shell, a, backA, backB, bottomLeft);
                if (!Filled(visible, x + 1, y)) Quad(shell, topRight, c, backC, backD);
                if (!Filled(visible, x, y - 1)) Quad(shell, a, topRight, backD, backA);
                if (!Filled(visible, x, y + 1)) Quad(shell, bottomLeft, backB, backC, c);
            }
        Material texture = new EmissiveMaterial(new ImageBrush(picture) { Stretch = Stretch.Fill });
        texture.Freeze();
        Shape.Children.Add(new GeometryModel3D(face, texture));
        Shape.Children.Add(new GeometryModel3D(shell, ColorMaterial((byte)(red/count), (byte)(green/count), (byte)(blue/count))));
    }

    private void EnableReliefTilt()
    {
        reliefTilt = new AxisAngleRotation3D(new Vector3D(0,0,1),0);
        Transform3DGroup pose = new Transform3DGroup();
        pose.Children.Add(new RotateTransform3D(reliefTilt));
        pose.Children.Add(torso);
        Shape.Transform = pose;
    }

    private static bool Filled(bool[,] cells, int x, int y)
    {
        return x >= 0 && y >= 0 && x < cells.GetLength(0) && y < cells.GetLength(1) && cells[x,y];
    }

    private static Point3D Back(Point3D p) { return new Point3D(p.X, p.Y, -p.Z); }

    internal static void Quad(MeshGeometry3D mesh, Point3D a, Point3D b, Point3D c, Point3D d)
    {
        int start = mesh.Positions.Count;
        mesh.Positions.Add(a);
        mesh.Positions.Add(b);
        mesh.Positions.Add(c);
        mesh.Positions.Add(d);
        AddTriangles(mesh, start, start+1, start+2, start+3);
    }

    private static void AddTriangles(MeshGeometry3D mesh, int a, int b, int c, int d)
    {
        mesh.TriangleIndices.Add(a);
        mesh.TriangleIndices.Add(b);
        mesh.TriangleIndices.Add(c);
        mesh.TriangleIndices.Add(a);
        mesh.TriangleIndices.Add(c);
        mesh.TriangleIndices.Add(d);
    }
}
