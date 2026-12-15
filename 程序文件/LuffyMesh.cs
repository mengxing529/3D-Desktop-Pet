using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Runtime.CompilerServices;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

internal static class LuffyMesh
{
    internal static readonly string FileName = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
        "角色库", "模型", "五档路飞.glb");

    private static readonly ConditionalWeakTable<Model3D,ArmSkin.Data> Bindings =
        new ConditionalWeakTable<Model3D,ArmSkin.Data>();
    internal static bool AnimalModel(Model3D src)
    {
        ArmSkin.Data data;
        return Bindings.TryGetValue(src,out data) && data.Animal!=null;
    }
    internal static ArmSkin Bind(Model3D src)
    {
        ArmSkin.Data data;
        return Bindings.TryGetValue(src,out data) ? new ArmSkin((GeometryModel3D)src,data) : null;
    }

    // External GLB and VRM files are normalized by ModelImport first.
    internal static Model3D Load(string path)
    {
        using (var input = new BinaryReader(File.OpenRead(path)))
        {
            if (input.ReadUInt32() != 0x46546c67 || input.ReadUInt32() != 2 ||
                input.ReadUInt32() != input.BaseStream.Length)
                throw new InvalidDataException("路飞模型的 GLB 文件不完整。");
            int jsonLength = input.ReadInt32();
            if (jsonLength<=0 || jsonLength>2000000) throw new InvalidDataException("GLB 描述过大。");
            if (input.ReadUInt32() != 0x4e4f534a) throw new InvalidDataException("缺少 GLB 描述。");
            var json = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(
                Encoding.UTF8.GetString(input.ReadBytes(jsonLength)));
            int binaryLength = input.ReadInt32();
            if (input.ReadUInt32() != 0x004e4942 || binaryLength != input.BaseStream.Length - input.BaseStream.Position)
                throw new InvalidDataException("缺少 GLB 网格数据。");
            long data = input.BaseStream.Position;
            var meshes = (System.Collections.ArrayList)json["meshes"];
            var primitives = (System.Collections.ArrayList)((Dictionary<string,object>)meshes[0])["primitives"];
            var primitive = (Dictionary<string,object>)primitives[0];
            var attributes = (Dictionary<string,object>)primitive["attributes"];
            var geometry = new MeshGeometry3D();
            int vertices = SeekAccessor(input, json, data, (int)attributes["POSITION"], 5126, "VEC3");
            for (int i = 0; i < vertices; i++)
                geometry.Positions.Add(new Point3D(input.ReadSingle(), input.ReadSingle(), input.ReadSingle()));
            int coordinates = SeekAccessor(input, json, data, (int)attributes["TEXCOORD_0"], 5126, "VEC2");
            if (coordinates != vertices) throw new InvalidDataException("GLB 纹理坐标与顶点数不符。");
            for (int i = 0; i < coordinates; i++)
                geometry.TextureCoordinates.Add(new Point(input.ReadSingle(), input.ReadSingle()));
            int indices = SeekAccessor(input, json, data, (int)primitive["indices"], 5125, "SCALAR");
            for (int i = 0; i < indices; i++)
            {
                uint index = input.ReadUInt32();
                if (index >= vertices) throw new InvalidDataException("GLB 三角形索引超出范围。");
                geometry.TriangleIndices.Add((int)index);
            }
            var images = (System.Collections.ArrayList)json["images"];
            int textureBytes = SeekView(input, json, data, (int)((Dictionary<string,object>)images[0])["bufferView"]);
            BitmapSource texture;
            using (var bytes = new MemoryStream(input.ReadBytes(textureBytes), false))
                texture = BitmapDecoder.Create(bytes, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            texture.Freeze();
            geometry.Freeze();

            var rig=json.ContainsKey("extras") ? json["extras"] as Dictionary<string,object> : null;
            bool avatar=rig!=null && rig.ContainsKey("deskAvatar") && Object.Equals(rig["deskAvatar"],true);
            var material = Surface(texture,avatar);
            Rect3D bounds = geometry.Bounds;
            if (bounds.IsEmpty || bounds.SizeY < 1e-7) throw new InvalidDataException("模型高度无效。");
            double fit = Math.Min((avatar?3.78:2.42) / bounds.SizeY,(avatar?3.76:3.1) / Math.Max(bounds.SizeZ,bounds.SizeX));
            var pose = new Transform3DGroup();
            pose.Children.Add(new TranslateTransform3D(-bounds.X-bounds.SizeX/2, -bounds.Y,
                -bounds.Z-bounds.SizeZ/2));
            pose.Children.Add(new ScaleTransform3D(fit,fit,fit));
            pose.Children.Add(new TranslateTransform3D(0,avatar ? -.19-bounds.SizeY*fit*.5 : -.67,.05));
            var model = new GeometryModel3D(geometry,material) { Transform = pose };
            if(avatar && rig.ContainsKey("namiMotionV1"))
            {
                if(vertices>800000) throw new InvalidDataException("动捕网格过大");
                var ids=ReadChannel(input,json,data,attributes,"JOINTS_0",5121,"VEC4",vertices,4);
                var weights=new float[vertices*4];
                var normals=new float[vertices*3];
                Buffer.BlockCopy(ReadChannel(input,json,data,attributes,"WEIGHTS_0",5126,"VEC4",vertices,16),0,weights,0,vertices*16);
                Buffer.BlockCopy(ReadChannel(input,json,data,attributes,"NORMAL",5126,"VEC3",vertices,12),0,normals,0,vertices*12);
                foreach(float value in normals) if(!(Math.Abs(value)<=1.001)) throw new InvalidDataException("法线无效");
                int length=SeekView(input,json,data,(int)rig["namiMotionV1"]);
                Bindings.Add(model,new ArmSkin.Data { Player=new NamiPlayer.Data(input,length,ids,weights,normals) });
            }
            else if(rig!=null && rig.ContainsKey("armWeights"))
            {
                var anchors=(System.Collections.ArrayList)rig["armAnchors"];
                int n=SeekView(input,json,data,(int)rig["armWeights"]);
                if (n!=vertices*6 || anchors.Count!=18) throw new InvalidDataException("手臂权重无效。");
                var bind=new ArmSkin.Data { DeskAvatar=avatar, Weights=input.ReadBytes(n), Joints=new Point3D[6] };
                for(int j=0;j<6;j++)
                    bind.Joints[j]=new Point3D(Convert.ToDouble(anchors[3*j]),Convert.ToDouble(anchors[3*j+1]),
                        Convert.ToDouble(anchors[3*j+2]));
                if(rig.ContainsKey("animal") && avatar && rig.ContainsKey("legAnchors"))
                {
                    string species=rig["animal"] as string;
                    if(species=="dog" || species=="cat")
                    {
                        bind.Animal=species;
                        model.BackMaterial=material;
                    }
                }
                bind.Layered=rig.ContainsKey("layered") && Object.Equals(rig["layered"],true);
                if(rig.ContainsKey("profileUV"))
                {
                    int bytes=SeekView(input,json,data,(int)rig["profileUV"]);
                    if(bytes%8!=0 || bytes>vertices*8) throw new InvalidDataException("侧面纹理坐标无效。");
                    var profile=geometry.TextureCoordinates.Clone();
                    for(int j=0;j<bytes/8;j++)
                    {
                        double u=input.ReadSingle(),v=input.ReadSingle();
                        if(!(u>=0 && u<=1 && v>=0 && v<=1)) throw new InvalidDataException("侧面纹理越界。");
                        profile[j]=new Point(u,v);
                    }
                    profile.Freeze();
                    bind.Profile=profile;
                }
                if(rig.ContainsKey("faceDeltas"))
                {
                    int bytes=SeekView(input,json,data,(int)rig["faceDeltas"]);
                    if(bytes!=vertices*16) throw new InvalidDataException("面部控制数据无效。");
                    bind.Face=new float[vertices*4];
                    Buffer.BlockCopy(input.ReadBytes(bytes),0,bind.Face,0,bytes);
                    foreach(float delta in bind.Face)
                        if(float.IsNaN(delta) || Math.Abs(delta)>.12) throw new InvalidDataException("面部位移越界。");
                }
                if(rig.ContainsKey("fingerWeights"))
                {
                    if(SeekView(input,json,data,(int)rig["fingerWeights"])!=vertices*2)
                        throw new InvalidDataException("手指权重无效。");
                    bind.Fingers=input.ReadBytes(vertices*2);
                }
                if(rig.ContainsKey("swayWeights"))
                {
                    int start=(int)rig["swayStart"];
                    int bytes=SeekView(input,json,data,(int)rig["swayWeights"]);
                    if(start<0 || start>vertices || bytes>vertices-start)
                        throw new InvalidDataException("饰品权重越界。");
                    bind.SwayStart=start;
                    bind.Sway=input.ReadBytes(bytes);
                }
                if(rig.ContainsKey("attachmentBounds"))
                {
                    var boundsList=rig["attachmentBounds"] as System.Collections.ArrayList;
                    if(boundsList==null || boundsList.Count!=5) throw new InvalidDataException("饰品范围无效。");
                    bind.Parts=new int[5];
                    int last=0;
                    for(int j=0;j<5;j++)
                    {
                        int end=(int)boundsList[j];
                        if(end<=last || end>vertices) throw new InvalidDataException("饰品顶点越界。");
                        bind.Parts[j]=last=end;
                    }
                    if(last!=bind.SwayStart || bind.Sway==null || last+bind.Sway.Length!=vertices || !rig.ContainsKey("legAnchors"))
                        throw new InvalidDataException("飘带绑定无效。");
                }
                if(rig.ContainsKey("legAnchors"))
                {
                    var legs=(System.Collections.ArrayList)rig["legAnchors"];
                    if(legs.Count!=18) throw new InvalidDataException("腿部关节无效。");
                    bind.Legs=new Point3D[6];
                    for(int j=0;j<6;j++)
                        bind.Legs[j]=new Point3D(Convert.ToDouble(legs[3*j]),Convert.ToDouble(legs[3*j+1]),
                            Convert.ToDouble(legs[3*j+2]));
                }
                if(rig.ContainsKey("bodyIndices"))
                {
                    int count=(int)rig["bodyIndices"];
                    if(!avatar || bind.Legs==null || bind.Animal!=null || count<=0 || count>indices || count%3!=0)
                        throw new InvalidDataException("人形网格范围无效。");
                    bind.BodyIndices=count;
                }
                if(avatar && bind.BodyIndices==0 && bind.Legs!=null && texture.PixelWidth==1774 && texture.PixelHeight==887)
                {
                    bind.Character=Path.GetFileName(path).Split(' ')[0];
                    var expressions=new CrewFace(texture,material,bind.Character);
                    if(expressions.Calibrated) bind.Expressions=expressions;
                }
                Bindings.Add(model,bind);
            }
            model.Freeze();
            return model;
        }
    }

    internal static Material Surface(BitmapSource texture,bool avatar)
    {
        var material = new MaterialGroup();
        // GLB coordinates cover the whole atlas, including its unused margins.
        var brush=new ImageBrush(texture) {
            ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0,0,1,1)
        };
        var shade=Color.FromRgb(87,87,87);
        material.Children.Add(avatar ? new DiffuseMaterial(brush) { Color=shade, AmbientColor=shade } :
            new DiffuseMaterial(PetCanvas.Paint(0,0,0)));
        material.Children.Add(new EmissiveMaterial(brush) {
            Color=avatar ? Color.FromRgb(163,163,163) : Colors.White
        });
        material.Freeze();
        return material;
    }

    private static byte[] ReadChannel(BinaryReader input,Dictionary<string,object> json,long data,
        Dictionary<string,object> attributes,string name,int component,string type,int count,int stride)
    {
        var accessors=(System.Collections.ArrayList)json["accessors"];
        var entry=(Dictionary<string,object>)accessors[(int)attributes[name]];
        if((int)entry["componentType"]!=component || (string)entry["type"]!=type || (int)entry["count"]!=count ||
           SeekView(input,json,data,(int)entry["bufferView"])!=count*stride)
            throw new InvalidDataException("动作网格通道无效 "+name);
        return input.ReadBytes(count*stride);
    }

    private static int SeekAccessor(BinaryReader input, Dictionary<string,object> json, long data,
        int index, int component, string type)
    {
        var items = (System.Collections.ArrayList)json["accessors"];
        var entry = (Dictionary<string,object>)items[index];
        if ((int)entry["componentType"] != component || (string)entry["type"] != type)
            throw new InvalidDataException("GLB 网格格式与本版本不兼容。");
        int bytes=SeekView(input, json, data, (int)entry["bufferView"]);
        int count=(int)entry["count"];
        if (count<1 || count>3000000 || bytes!=count*4*(type=="VEC3"?3:type=="VEC2"?2:1))
            throw new InvalidDataException("GLB 数据大小无效。");
        return (int)entry["count"];
    }

    private static int SeekView(BinaryReader input, Dictionary<string,object> json, long data, int index)
    {
        var items = (System.Collections.ArrayList)json["bufferViews"];
        var entry = (Dictionary<string,object>)items[index];
        int start = (int)entry["byteOffset"];
        int length = (int)entry["byteLength"];
        if (start < 0 || length < 0 || data + start + length > input.BaseStream.Length)
            throw new InvalidDataException("GLB 数据范围不完整。");
        input.BaseStream.Position = data + start;
        return length;
    }
}
