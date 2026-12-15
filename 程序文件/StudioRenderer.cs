using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using SharpDX;
using SharpDX.D3DCompiler;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using SharpDX.Mathematics.Interop;
using Buffer=SharpDX.Direct3D11.Buffer;
using Device=SharpDX.Direct3D11.Device;
using MapFlags=SharpDX.Direct3D11.MapFlags;

// Render the skinned actor and all input devices in the same depth buffer.
// Only the resolved BGRA frame crosses into the transparent desktop compositor.
internal sealed class StudioRenderer : IDisposable
{
    const string Shader=@"
cbuffer Frame : register(b0) { row_major float4x4 world; float4 color; float4 settings; };
cbuffer Skeleton : register(b1) { row_major float4x4 joint[27]; };
Texture2D atlas; SamplerState texSampler;
struct V { float4 xyzw : SV_Position; float3 pos : TEXCOORD0; float2 uv : TEXCOORD1; float2 profile : TEXCOORD2; float3 normal : TEXCOORD3; };
V vs(float3 p : POSITION,float2 uv : TEXCOORD,float2 profile : TEXCOORD1,float3 normal : NORMAL,
     uint4 bones : BLENDINDICES,float4 weights : BLENDWEIGHT) {
    if(settings.y==5) {
        float4x4 skin=joint[bones.x]*weights.x+joint[bones.y]*weights.y+
                      joint[bones.z]*weights.z+joint[bones.w]*weights.w;
        p=mul(float4(p,1),skin).xyz;
        normal=mul(float4(normal,0),skin).xyz;
    }
    V o; float3 q=mul(float4(p,1),world).xyz;
    o.xyzw=float4(q.x/2.125,q.y*settings.x/2.125,0.5-q.z/12,1);
    if(settings.y==4) o.xyzw.xyz+=float3(color.xy,.012);
    o.pos=q; o.uv=uv; o.profile=profile;
    o.normal=mul(float4(normal,0),world).xyz; return o;
}
float4 ps(V i) : SV_Target {
    if(settings.y==4) return float4(.135,.084,.14,1);
    if(settings.y==3) {
        float a=saturate(1-length(2*i.uv-1))*.40;
        return float4(float3(.018,.032,.066)*a,a);
    }
    float4 base=color;
    if(settings.y>0) {
        base=atlas.SampleBias(texSampler,i.uv,-.55);
        if(settings.w>0) base=lerp(base,atlas.SampleBias(texSampler,i.profile,-.55),settings.w);
        clip(base.a-.15);
        if(settings.y==2) return base;
    }
    float3 n=normalize(cross(ddy(i.pos),ddx(i.pos))+float3(0,0,0.0000001));
    if(dot(i.normal,i.normal)>.0001) n=normalize(i.normal);
    n*=n.z<0?-1:1;
    float diffuse=saturate(dot(n,normalize(float3(-.4,.74,.58))));
    float edge=pow(1-saturate(n.z),3)*smoothstep(-.35,.85,n.x+n.y*.5);
    float3 shaded=base.rgb*(.82+.23*diffuse)+edge*float3(.095,.142,.18);
    if(settings.w>=0) {
        float fill=saturate(dot(n,normalize(float3(.74,.08,-.45))));
        shaded=base.rgb*(.74+.34*diffuse+.06*fill)+edge*float3(.11,.15,.19);
    }
    if(settings.y==0) shaded=base.rgb*(.65+.50*diffuse)+.09*pow(diffuse,8);
    return float4(lerp(shaded,base.rgb,settings.z),base.a);
}";
    private readonly List<IDisposable> owned=new List<IDisposable>();
    private readonly List<IDisposable> targets=new List<IDisposable>();
    private readonly Device gpu;
    private readonly DeviceContext context;
    private readonly Buffer constants;
    private Buffer palette, influences;
    private readonly float[] values=new float[24];
    private readonly Dictionary<MeshGeometry3D,Part> parts=new Dictionary<MeshGeometry3D,Part>();
    private readonly Dictionary<BitmapSource,ShaderResourceView> textures=new Dictionary<BitmapSource,ShaderResourceView>();
    private RenderTargetView target;
    private DepthStencilView depth;
    private Texture2D ms,frame,cpu;
    private WriteableBitmap output;
    private const Format Pixel=Format.B8G8R8A8_UNorm;
    private int samples;

    private T Keep<T>(T resource) where T:IDisposable { owned.Add(resource);return resource; }
    private T SizeBound<T>(T resource) where T:IDisposable { targets.Add(resource);return resource; }
    private static void Free(List<IDisposable> list)
    {
        for(int i=list.Count-1;i>=0;i--) list[i].Dispose();
        list.Clear();
    }

    internal StudioRenderer()
    {
        try
        {
            gpu=Keep(new Device(DriverType.Hardware,DeviceCreationFlags.BgraSupport));
            context=Keep(gpu.ImmediateContext);
            using(var vs=ShaderBytecode.Compile(Shader,"vs","vs_5_0"))
            using(var ps=ShaderBytecode.Compile(Shader,"ps","ps_5_0"))
            {
                context.VertexShader.Set(Keep(new VertexShader(gpu,vs)));
                context.PixelShader.Set(Keep(new PixelShader(gpu,ps)));
                context.InputAssembler.InputLayout=Keep(new InputLayout(gpu,vs,new[]{
                    new InputElement("POSITION",0,Format.R32G32B32_Float,0,0),
                    new InputElement("TEXCOORD",0,Format.R32G32_Float,12,0),
                    new InputElement("TEXCOORD",1,Format.R32G32_Float,20,0),
                    new InputElement("NORMAL",0,Format.R32G32B32_Float,28,0),
                    new InputElement("BLENDINDICES",0,Format.R8G8B8A8_UInt,0,1),
                    new InputElement("BLENDWEIGHT",0,Format.R32G32B32A32_Float,4,1)}));
            }
            context.InputAssembler.PrimitiveTopology=PrimitiveTopology.TriangleList;
            constants=Keep(new Buffer(gpu,96,ResourceUsage.Default,BindFlags.ConstantBuffer,CpuAccessFlags.None,ResourceOptionFlags.None,0));
            context.VertexShader.SetConstantBuffer(0,constants);
            context.PixelShader.SetConstantBuffer(0,constants);
            var raster=RasterizerStateDescription.Default();
            raster.CullMode=CullMode.None;
            raster.IsMultisampleEnabled=true;
            context.Rasterizer.State=Keep(new RasterizerState(gpu,raster));
            var sampler=SamplerStateDescription.Default();
            sampler.Filter=Filter.MinMagMipLinear;
            sampler.AddressU=sampler.AddressV=TextureAddressMode.Clamp;
            context.PixelShader.SetSampler(0,Keep(new SamplerState(gpu,sampler)));
            var blend=BlendStateDescription.Default();
            blend.RenderTarget[0].IsBlendEnabled=true;
            blend.RenderTarget[0].SourceBlend=blend.RenderTarget[0].SourceAlphaBlend=BlendOption.One;
            blend.RenderTarget[0].DestinationBlend=blend.RenderTarget[0].DestinationAlphaBlend=BlendOption.InverseSourceAlpha;
            context.OutputMerger.SetBlendState(Keep(new BlendState(gpu,blend)));
        }
        catch { Dispose(); throw; }
    }
    private void Resize(int w,int h,int count)
    {
        context.OutputMerger.ResetTargets();
        Free(targets);
        samples=count;
        var desc=new Texture2DDescription { Width=w,Height=h,ArraySize=1,MipLevels=1,Format=Pixel,
            SampleDescription=new SampleDescription(count,0),BindFlags=BindFlags.RenderTarget };
        ms=SizeBound(new Texture2D(gpu,desc));
        target=SizeBound(new RenderTargetView(gpu,ms));
        desc.Format=Format.D32_Float;
        desc.BindFlags=BindFlags.DepthStencil;
        depth=SizeBound(new DepthStencilView(gpu,SizeBound(new Texture2D(gpu,desc))));
        desc.Format=Pixel;
        desc.SampleDescription=new SampleDescription(1,0);
        desc.BindFlags=BindFlags.None;
        frame=SizeBound(new Texture2D(gpu,desc));
        desc.Usage=ResourceUsage.Staging;
        desc.CpuAccessFlags=CpuAccessFlags.Read;
        cpu=SizeBound(new Texture2D(gpu,desc));
        context.OutputMerger.SetTargets(depth,target);
        context.Rasterizer.SetViewport(0,0,w,h);
        output=new WriteableBitmap(w,h,96,96,PixelFormats.Pbgra32,null);
    }

    private sealed class Part
    {
        internal Buffer Vertices,Indices;
        internal float[] Data;
        internal Point3DCollection Last;
        internal PointCollection UV;
        internal int Count;
        internal int[] Triangles, Weld;
        // UV boundaries have duplicate vertices. Share their lighting normals only.
        internal void Smooth()
        {
            var d=Data;
            for(int i=7;i<d.Length;i+=10) d[i]=d[i+1]=d[i+2]=0;
            for(int i=0;i<Triangles.Length;i+=3)
            {
                int a=Triangles[i]*10,b=Triangles[i+1]*10,c=Triangles[i+2]*10;
                float x=d[b]-d[a],y=d[b+1]-d[a+1],z=d[b+2]-d[a+2];
                float u=d[c]-d[a],v=d[c+1]-d[a+1],w=d[c+2]-d[a+2];
                for(int k=i;k<i+3;k++)
                {
                    int j=Weld[Triangles[k]]*10+7;
                    d[j]+=y*w-z*v; d[j+1]+=z*u-x*w; d[j+2]+=x*v-y*u;
                }
            }
            for(int i=0;i<Weld.Length;i++)
            {
                int j=Weld[i]*10+7,k=i*10+7;
                float x=d[j],y=d[j+1],z=d[j+2];
                double len=Math.Sqrt(x*x+y*y+z*z);
                if(len>1e-10){d[k]=(float)(x/len);d[k+1]=(float)(y/len);d[k+2]=(float)(z/len);}
            }
        }
        internal VertexBufferBinding Binding;
    }

    private ShaderResourceView Texture(BitmapSource image)
    {
        ShaderResourceView cached;
        if(textures.TryGetValue(image,out cached)) return cached;
        // Retain key legends; discard obsolete facial atlases after mood changes.
        if(image.PixelWidth>512)
            foreach(var pair in textures.Where(k=>k.Key.PixelWidth>512).ToList())
                if(textures.Keys.Count(k=>k.PixelWidth>512)>=3)
                {
                    pair.Value.Dispose();
                    textures.Remove(pair.Key);
                }
        int w=image.PixelWidth,h=image.PixelHeight;
        var tex=new Texture2DDescription { Width=w,Height=h,MipLevels=0,ArraySize=1,Format=Pixel,
            BindFlags=BindFlags.ShaderResource|BindFlags.RenderTarget,OptionFlags=ResourceOptionFlags.GenerateMipMaps,
            SampleDescription=new SampleDescription(1,0) };
        var bgra=image.Format==PixelFormats.Pbgra32 ? image : new FormatConvertedBitmap(image,PixelFormats.Pbgra32,null,0);
        using(var data=new DataStream(w*h*4,true,true))
        {
            bgra.CopyPixels(Int32Rect.Empty,data.DataPointer,w*h*4,w*4);
            using(var resource=new Texture2D(gpu,tex))
            {
                context.UpdateSubresource(new DataBox(data.DataPointer,w*4,0),resource,0);
                cached=new ShaderResourceView(gpu,resource);
                context.GenerateMips(cached);
            }
        }
        textures[image]=cached;
        return cached;
    }

    private void Draw(Model3D model,Matrix3D parent)
    {
        Matrix3D m=model.Transform.Value;
        m.Append(parent);
        var group=model as Model3DGroup;
        if(group!=null)
        {
            foreach(var child in group.Children) Draw(child,m);
            return;
        }
        var geo=model as GeometryModel3D;
        if(geo==null || geo.Material==null) return;
        var mesh=(MeshGeometry3D)geo.Geometry;
        var materials=geo.Material as MaterialGroup;
        var mat=(materials==null ? geo.Material : materials.Children[0]) as DiffuseMaterial;
        if(mat==null) return;
        var img=mat.Brush as ImageBrush;
        // Single-photo skins keep the full-color atlas on the emissive layer.
        if(img==null && materials!=null)
        {
            var glow=materials.Children.OfType<EmissiveMaterial>().FirstOrDefault();
            if(glow!=null) img=glow.Brush as ImageBrush;
        }
        var solid=mat.Brush as SolidColorBrush;
        var color=solid==null ? Colors.White : solid.Color;
        int kind=mat.Brush is RadialGradientBrush ? 3 : 0;
        if(img!=null)
        {
            var bitmap=(BitmapSource)img.ImageSource;
            kind=bitmap.PixelHeight<=32 ? 2 : 1;
            context.PixelShader.SetShaderResource(0,Texture(bitmap));
        }
        Part part;
        bool actor=skin.ProfileUV!=null && (mesh==skin.Original || geo==skin.Shape);
        var player=geo==skin.Shape?skin.Player:null;
        if(player!=null)
        {
            kind=5;
            if(palette==null)
            {
                palette=Keep(new Buffer(gpu,player.Palette.Length*4,ResourceUsage.Default,BindFlags.ConstantBuffer,CpuAccessFlags.None,ResourceOptionFlags.None,0));
                context.VertexShader.SetConstantBuffer(1,palette);
                var source=player.Source;
                var packed=new byte[source.Ids.Length*5];
                for(int i=0;i<source.Ids.Length;i+=4)
                {
                    System.Buffer.BlockCopy(source.Ids,i,packed,i*5,4);
                    System.Buffer.BlockCopy(source.Weights,i*4,packed,i*5+4,16);
                }
                influences=Keep(Buffer.Create(gpu,BindFlags.VertexBuffer,packed));
            }
            context.UpdateSubresource(player.Palette,palette);
            context.InputAssembler.SetVertexBuffers(1,new VertexBufferBinding(influences,20,0));
        }
        var positions=mesh.Positions;
        if(player!=null) positions=skin.Original.Positions;
        if(!parts.TryGetValue(mesh,out part))
        {
            if(positions.Count==0 || mesh.TriangleIndices.Count==0) return;
            part=new Part { Count=mesh.TriangleIndices.Count,Data=new float[positions.Count*10] };
            int[] triangles=mesh.TriangleIndices.ToArray();
            if(actor)
            {
                part.Triangles=triangles;
                part.Weld=new int[positions.Count];
                var first=new Dictionary<Point3D,int>();
                var rest=skin.Original.Positions;
                for(int j=0;j<rest.Count;j++)
                {
                    int id;
                    if(!first.TryGetValue(rest[j],out id)) first[rest[j]]=id=j;
                    part.Weld[j]=id;
                }
            }
            part.Indices=Keep(Buffer.Create(gpu,BindFlags.IndexBuffer,triangles));
            part.Vertices=Keep(new Buffer(gpu,part.Data.Length*4,ResourceUsage.Default,BindFlags.VertexBuffer,CpuAccessFlags.None,ResourceOptionFlags.None,0));
            part.Binding=new VertexBufferBinding(part.Vertices,40,0);
            parts[mesh]=part;
        }
        if(part.Last!=positions || part.UV!=mesh.TextureCoordinates)
        {
            var data=part.Data;
            var uv=mesh.TextureCoordinates;
            bool remap=part.UV!=uv && uv.Count==positions.Count;
            for(int j=0,k=0;j<positions.Count;j++,k+=10)
            {
                var p=positions[j];
                data[k]=(float)p.X;data[k+1]=(float)p.Y;data[k+2]=(float)p.Z;
                if(player!=null) Array.Copy(player.Source.Normals,j*3,data,k+7,3);
                if(remap && actor){data[k+5]=(float)skin.ProfileUV[j].X;data[k+6]=(float)skin.ProfileUV[j].Y;}
                if(remap){data[k+3]=(float)uv[j].X;data[k+4]=(float)uv[j].Y;}
            }
            if(actor) part.Smooth();
            context.UpdateSubresource(data,part.Vertices);
            part.Last=positions;part.UV=uv;
        }
        var v=values;
        v[0]=(float)m.M11;v[1]=(float)m.M12;v[2]=(float)m.M13;
        v[4]=(float)m.M21;v[5]=(float)m.M22;v[6]=(float)m.M23;
        v[8]=(float)m.M31;v[9]=(float)m.M32;v[10]=(float)m.M33;
        v[12]=(float)m.OffsetX;v[13]=(float)m.OffsetY;v[14]=(float)m.OffsetZ;v[15]=1;
        v[16]=color.R/255f;v[17]=color.G/255f;v[18]=color.B/255f;v[19]=1;
        v[20]=(float)output.PixelWidth/output.PixelHeight;v[21]=kind;v[22]=materials!=null && kind==0 ? 1 : 0;
        v[23]=actor?profileBlend:-1;
        context.UpdateSubresource(v,constants);
        context.InputAssembler.SetVertexBuffers(0,part.Binding);
        context.InputAssembler.SetIndexBuffer(part.Indices,Format.R32_UInt,0);
        context.DrawIndexed(part.Count,0,0);
        if(actor && skin.Sculpted)
        {
            // Offset the silhouette behind the visible surface. The depth test
            // hides the stroke across joined surfaces and keeps occlusion lines.
            v[21]=4;
            float width=Math.Max(.0028f,1.5f/output.PixelWidth);
            for(int direction=0;direction<4;direction++)
            {
                v[16]=direction==0?width:direction==1?-width:0;
                v[17]=(direction==2?width:direction==3?-width:0)*v[20];
                context.UpdateSubresource(v,constants);
                context.DrawIndexed(part.Count,0,0);
            }
        }
    }
    private ArmSkin skin;
    private float profileBlend;
    internal BitmapSource Render(Model3D stage,Transform3D orbit,int w,int h,int count,ArmSkin actor,double yaw)
    {
        skin=actor;
        profileBlend=(float)ArmSkin.SideWeight(yaw);
        if(output==null || output.PixelWidth!=w || output.PixelHeight!=h || samples!=count) Resize(w,h,count);
        context.ClearRenderTargetView(target,new RawColor4(0,0,0,0));
        context.ClearDepthStencilView(depth,DepthStencilClearFlags.Depth,1,0);
        Draw(stage,orbit.Value);
        if(samples>1)
        {
            context.ResolveSubresource(ms,0,frame,0,Pixel);
            context.CopyResource(frame,cpu);
        }
        else context.CopyResource(ms,cpu);
        var map=context.MapSubresource(cpu,0,MapMode.Read,MapFlags.None);
        try { output.WritePixels(new Int32Rect(0,0,w,h),map.DataPointer,map.RowPitch*h,map.RowPitch); }
        finally { context.UnmapSubresource(cpu,0); }
        return output;
    }
    public void Dispose()
    {
        if(context!=null) context.ClearState();
        foreach(var view in textures.Values) view.Dispose();
        textures.Clear();
        Free(targets); Free(owned);
    }
}
