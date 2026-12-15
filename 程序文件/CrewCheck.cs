using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;

internal sealed partial class DesktopPet
{
    private static void CheckAnimal(string path,string checks,bool sample)
    {
        var view=new PetCanvas();
        view.Measure(new Size(256,255));
        view.Arrange(new Rect(0,0,256,255));
        view.SetCharacter(null,false,LuffyMesh.Load(path),false,false,true);
        view.SetSolo(true);
        view.UpdateScene(0);
        var face=RenderUpper(view);
        if(face.Where((v,i)=>i%4==3 && v>220).Count()<3200)
            throw new Exception("单独检视时动物头部未完整显示");
        view.SetSolo(false);
        var anim=new GifBitmapEncoder();
        var sheet=new RenderTargetBitmap(1200,400,96,96,PixelFormats.Pbgra32);
        if(!view.Rigged || !view.Skin.Animal || !view.Skin.HasLegs || !view.Skin.HasSway) throw new Exception("缺少动物运行数据");
        var mesh=(MeshGeometry3D)view.Skin.Shape.Geometry;
        view.UpdateScene(0);
        var a=mesh.Positions.ToArray();
        for(int i=0;i<65;i++)
        {
            double t=.05*i;
            view.Desk.DemoFrame(i,t);
            view.UpdateScene(t);
            if(i==13)
            {
                if(!view.Accelerated || !view.Desk.PalmOnMouse(view.Worker.MouseWrist) || view.Worker.Tap<.9 ||
                   a.Where((p,j)=>p.X>0 && (p-mesh.Positions[j]).Length>.16).Count()<80)
                    throw new Exception("前爪没有落键或握住鼠标 "+view.GraphicsError);
                DrawTile(view,sheet,0,"敲键");
            }
            if(i==39 && (view.Desk.MouseOffset.X<.14 || !view.Desk.PalmOnMouse(view.Worker.MouseWrist)))
                throw new Exception("鼠标爪没有跟随");
            if(i==48 && view.Worker.RightPress<.9) throw new Exception("猫狗右键响应失败");
            if(sample) AddFrame(view,anim,"前爪互动");
        }
        view.Desk.Release(3.3);
        view.Bubbles.Clear();
        for(int i=0;i<37;i++)
        {
            view.UpdateScene(3.4+i*.05,.4);
            if(i==23) DrawTile(view,sheet,1,"招手");
            if(sample) AddFrame(view,anim,"招手");
        }
        view.Mode=1;
        for(int i=0;i<42;i++)
        {
            view.UpdateScene(6.5+i*.05);
            if(i==25)
            {
                DrawTile(view,sheet,2,"散步");
                if(view.Skin.Motion.Walk<.9 || mesh.Positions.Any(p=>double.IsNaN(p.X+p.Y+p.Z))) throw new Exception("动物行走变形异常");
            }
            if(sample) AddFrame(view,anim,"散步");
        }
        view.Mode=2;
        view.Desk.Release(10);
        view.UpdateScene(11);
        var mind=view.Skin.Motion;
        double baseline=mind.Energy;
        mind.Greet(32,1);
        view.UpdateScene(32.8);
        if(mind.Wave<.8 || mind.Feeling!=Mood.Happy) throw new Exception("伙伴打招呼失败");
        view.UpdateScene(165);
        if(!mind.Drowsy || !mind.Napping || !mind.Closed || mind.Energy<=baseline) throw new Exception("自动休息失败");
        view.Desk.Key("D","D",true,165.1);
        view.UpdateScene(165.14);
        if(mind.Napping || mind.Feeling!=Mood.Happy || !view.Bubbles.HasLabel("D")) throw new Exception("唤醒未恢复键鼠");
        view.Desk.Release(165.2);
        mind.Encourage(166);
        view.Expression=Mood.Angry;
        view.UpdateScene(166.1,.75);
        if(mind.Feeling!=Mood.Angry || mind.Affinity<=0 || mind.Curiosity<=0) throw new Exception("手动表情优先级或陪伴状态失败");
        view.StopRenderer();
        var output=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"预览");
        PetImage.Save(Path.Combine(output,"狗狗前爪互动.png"),sheet);
        PetImage.Save(Path.Combine(checks,"动物三视图.png"),ThreeAngles(path));
        if(sample) WriteAnimation(anim,Path.Combine(output,"狗狗前爪演示.gif"));
        File.WriteAllText(Path.Combine(checks,"动物验证.txt"),"动物骨骼、敲键、握鼠、移动、右键、散步、网格有限性、伙伴招呼、互动状态、打盹唤醒和手动表情优先通过。");
    }

    private static int CheckCrew(string root,bool sample)
    {
        var report=Path.Combine(root,"程序文件","验证","六人验证.txt");
        string output=Directory.CreateDirectory(Path.Combine(root,"预览")).FullName;
        try
        {
            var names=new[]{"五档路飞","索隆","山治","娜美","乔巴","罗宾"};
            var sheet=new RenderTargetBitmap(1200,800,96,96,PixelFormats.Pbgra32);
            var inspection=new RenderTargetBitmap(1200,800,96,96,PixelFormats.Pbgra32);
            var animation=new GifBitmapEncoder();
            var walking=new RenderTargetBitmap(1200,800,96,96,PixelFormats.Pbgra32);
            var idleSheet=new RenderTargetBitmap(1200,800,96,96,PixelFormats.Pbgra32);
            var faces=new RenderTargetBitmap(1200,1200,96,96,PixelFormats.Pbgra32);
            var greetings=new RenderTargetBitmap(1200,800,96,96,PixelFormats.Pbgra32);
            var blinks=new RenderTargetBitmap(1200,800,96,96,PixelFormats.Pbgra32);
            double reach=1;
            int contacts=0;
            var view=new PetCanvas();
            view.Measure(new Size(256,255));
            view.Arrange(new Rect(0,0,256,255));
            for(int i=0;i<names.Length;i++)
            {
                // Keep the shared input timeline monotonic across actors.
                double start=i*48+4;
                string images=Path.Combine(root,"角色库","图片","海贼王全身图");
                string models=Path.Combine(root,"角色库","模型");
                string keyHash=SkinKey(Directory.GetFiles(images,names[i]+".*").Single(),false);
                string cached=CachedSkin(models,keyHash,false);
                if(cached==null || !IsCrew(cached) || !DisplayName(cached).StartsWith(names[i]) ||
                    CachedSkin(models,keyHash,true)==cached)
                    throw new Exception(names[i]+" 原图换肤匹配失败");
                var source=LuffyMesh.Load(Path.Combine(models,cached));
                view.SetCharacter(null,false,source,false,false,true);
                if(!view.Rigged || !view.Skin.DeskAvatar || !view.Skin.HasFingers)
                    throw new Exception(names[i]+" 缺少绑定");
                VerifyFingerMotion(view.Skin);
                var geo=(MeshGeometry3D)view.Skin.Shape.Geometry;
                var pointer=new Point3D(-1,-.54,.84);
                var key=new Point3D(.38,-.52,.7);
                view.Skin.Update(2,pointer,key,0,0,0,0,0,0,0,0);
                var before=geo.Positions.ToArray();
                pointer.X+=.32;
                view.Skin.Update(2.1,pointer,key,0,0,0,0,0,0,0,0);
                if(before.Where((p,j)=>geo.Positions[j].X-p.X>.30).Count()<60)
                    throw new Exception(names[i]+" 鼠标手未移动");
                before=geo.Positions.ToArray();
                key.X+=.46;
                view.Skin.Update(2.2,pointer,key,0,0,1,0,0,0,0,0);
                if(before.Where((p,j)=>geo.Positions[j].X-p.X>.43).Count()<60)
                    throw new Exception(names[i]+" 键盘手未移动");
                {
                    if(!view.Skin.FullBody) throw new Exception(names[i]+" 全身骨骼未加载");
                    // Test an entire keyboard-sized volume, including the four
                    // extreme pointer offsets, beyond the nominal home pose.
                    foreach(double mx in new[]{-1.235,-.805})
                    foreach(double mz in new[]{.664,1.124})
                    foreach(double kx in new[]{-.5,.52,1.51})
                    foreach(double kz in new[]{.49,1.31})
                    foreach(int finger in new[]{0,1})
                    {
                        var m=new Point3D(mx,-.546,mz);
                        var k=new Point3D(kx,-.522,kz);
                        view.Skin.Update(3+contacts*.05,m,k,0,0,1-finger,finger,0,0,0,0);
                        reach=Math.Max(reach,view.Skin.MaxReachRatio);
                        if(!geo.Positions.Any(p=>Math.Abs(p.X-(kx+(finger==0?-.067:.067)))<.04 &&
                            Math.Abs(p.Z-(kz+.192))<.05 && Math.Abs(p.Y+.705)<.035))
                            throw new Exception(names[i]+" 远端按键未接触 "+finger);
                        contacts++;
                    }
                    if(reach>1.05) throw new Exception(names[i]+" 极限握鼠与按键组合导致手臂拉伸 "+reach);
                    var angles=new RenderTargetBitmap(1200,400,96,96,PixelFormats.Pbgra32);
                    view.SetSolo(true);
                    for(int n=0;n<3;n++)
                    {
                        if(n>0) view.RotateView(90/.85,0);
                        view.UpdateScene(start-1.6+n*.1);
                        DrawTile(view,angles,n,new[]{"正面","侧面","背面"}[n]);
                    }
                    PetImage.Save(Path.Combine(i==0 ? output : Path.GetDirectoryName(report), (i==0?"路飞":names[i])+"三视检验.png"),angles);
                    view.SetSolo(false);
                }
                view.Desk.Release(start);
                for(int f=0;f<(sample?60:16);f++)
                {
                    double t=start+.05*f;
                    view.Desk.DemoFrame(f,t);
                    if(f>=19 && f<49) view.RotateView((f<34?1:-1)*4,0);
                    view.UpdateScene(t);
                    if(view.Skin.FullBody && view.Skin.MaxReachRatio>1.05)
                        throw new Exception(names[i]+" 手臂拉伸超限 "+view.Skin.MaxReachRatio);
                    if(f==13)
                    {
                        if(!view.Accelerated) throw new Exception("D3D11 未启动 "+view.GraphicsError);
                        if(!geo.Positions.Any(p=>view.Desk.FingerOnKey("W",p)))
                            throw new Exception(names[i]+" W 键未接触指尖");
                        if(!view.Desk.PalmOnMouse(view.Worker.MouseWrist))
                            throw new Exception(names[i]+" 未握住鼠标");
                        DrawTile(view,sheet,i,names[i]);
                    }
                    if(sample) AddFrame(view,animation,names[i]);
                }
                var motion=view.Skin.Motion;
                if(motion==null) throw new Exception(names[i]+" 缺少眼睑或动作配置");
                if(view.Skin.FootShadow==null || (i!=2 && i!=4 && !view.Skin.HasSway))
                    throw new Exception(names[i]+" 缺少足底阴影或摆动权重");
                view.Desk.Release(start+3);
                bool sawBlink=false;
                var normal=((GeometryModel3D)source).Material;
                for(int f=0;f<=30;f++)
                {
                    double t=start+3+.05*f;
                    view.UpdateScene(t,.56);
                    if(f==22)
                    {
                        if(motion.Wave<.9 || motion.Clip.Current!=Capture.Take.Wave || view.Worker.Wrist.Y<.52 || !view.Desk.PalmOnMouse(view.Worker.MouseWrist))
                            throw new Exception(names[i]+" 悬停挥手失败");
                        DrawTile(view,greetings,i,names[i]);
                    }
                    if(sample) AddFrame(view,animation,names[i]);
                }
                view.Desk.Key("W","W",true,start+4.55);
                bool landed=false;
                for(int f=0;f<=12;f++)
                {
                    if(f==6) view.Desk.Key("W","W",false,start+4.70);
                    view.UpdateScene(start+4.55+.025*f,.56);
                    if(f==0 && (motion.Wave!=0 || !view.Bubbles.HasLabel("W")))
                        throw new Exception(names[i]+" 没有及时响应挥手中的按键");
                    landed|=geo.Positions.Any(p=>view.Desk.FingerOnKey("W",p));
                    if(sample && f%2==0) AddFrame(view,animation,names[i]);
                }
                if(!landed)
                    throw new Exception(names[i]+" 按键未打断挥手 "+motion.Wave+" "+view.Worker.Wrist+" "+view.Worker.Tap);
                if(sample)
                {
                    for(int f=4;f<16;f++)
                    {
                        view.UpdateScene(start+4.70+f*.05);
                        AddFrame(view,animation,names[i]);
                    }
                }
                for(int f=0;f<65;f++)
                {
                    view.UpdateScene(start+5.5+f*.1);
                    if(view.Skin.Shape.Material!=normal)
                    {
                        if(!sawBlink) DrawTile(view,blinks,i,names[i]);
                        sawBlink=true;
                    }
                    else if(sawBlink) break;
                }
                if(!sawBlink || view.Skin.Shape.Material!=normal)
                    throw new Exception(names[i]+" 眨眼未闭合或未睁眼");
                if(!view.CanExpress) throw new Exception(names[i]+" 表情入口不可用");
                view.Desk.Release(start+13);
                view.Bubbles.Clear();
                for(int n=0;n<=7;n++) view.UpdateScene(start+13.1+.05*n,(n%2==0?.64:-.64));
                if(motion.Pat<.1) throw new Exception(names[i]+" 摸头没有响应");
                view.Desk.Release(start+14);
                for(int f=0;f<=32;f++)
                {
                    view.UpdateScene(start+20.5+f*.05);
                    if(sample) AddFrame(view,animation,names[i]);
                }
                if(motion.Signature<.9 || view.Skin.MaxReachRatio>1.05)
                    throw new Exception(names[i]+" 专属动作未执行或手臂过度伸展");
                DrawTile(view,idleSheet,i,names[i]);
                if(sample)
                {
                    for(int f=33;f<=70;f++)
                    {
                        view.UpdateScene(start+20.5+f*.05);
                        AddFrame(view,animation,names[i]);
                    }
                    // Start a new gesture and test interruption independently of the sample.
                    view.Desk.Release(start+25);
                    view.UpdateScene(start+33);
                }
                double stop=start+(sample?33.1:22.2);
                view.Desk.Move(26,5,stop);
                view.UpdateScene(stop);
                view.UpdateScene(stop+.12);
                if(motion.Signature!=0 || !view.Desk.PalmOnMouse(view.Worker.MouseWrist))
                    throw new Exception(names[i]+" 鼠标没有打断专属动作");
                var rendered=new System.Collections.Generic.HashSet<string>();
                for(int j=0;j<6;j++)
                {
                    view.Expression=(Mood)j;
                    view.UpdateScene(stop+.8+j*.16);
                    var frame=new RenderTargetBitmap(768,765,288,288,PixelFormats.Pbgra32);
                    frame.Render(view);
                    var tile=new DrawingVisual();
                    using(var dc=tile.RenderOpen())
                    {
                        dc.PushTransform(new TranslateTransform(j*200,i*200));
                        dc.DrawRectangle(PetCanvas.Paint(26,43,67),null,new Rect(0,0,200,200));
                        double span=motion.Small?520:i==0?270:182;
                        double cy=motion.Small?296:i==0?142:115;
                        dc.DrawImage(new CroppedBitmap(frame,new Int32Rect((int)(384-span/2),(int)(cy-span/2),(int)span,(int)span)),new Rect(15,0,170,170));
                        dc.DrawText(new FormattedText(names[i]+" · "+PetCanvas.MoodNames[j],System.Globalization.CultureInfo.CurrentCulture,
                            FlowDirection.LeftToRight,new Typeface("Microsoft YaHei UI"),14,Brushes.White,1),new Point(21,170));
                        dc.Pop();
                    }
                    faces.Render(tile);
                    if(j==0)
                    {
                        var folder=Directory.CreateDirectory(Path.Combine(root,"程序文件","头像"));
                        var face=new CroppedBitmap(faces,new Int32Rect(16,i*200,168,168));
                        PetImage.Save(Path.Combine(folder.FullName,names[i]+".png"),
                            new TransformedBitmap(face,new ScaleTransform(.5,.5)));
                    }
                    var mat=(MaterialGroup)view.Skin.Shape.Material;
                    var texture=(BitmapSource)((ImageBrush)((DiffuseMaterial)mat.Children[0]).Brush).ImageSource;
                    var pixels=new byte[350*480*4];
                    texture.CopyPixels(new Int32Rect(190,0,350,480),pixels,350*4,0);
                    using(var sha=System.Security.Cryptography.SHA256.Create())
                        if(!rendered.Add(Convert.ToBase64String(sha.ComputeHash(pixels))))
                            throw new Exception(names[i]+" 表情重复 "+view.Expression);
                }
                view.Expression=Mood.Neutral;
                view.Desk.Release(stop+2);
                view.Mode=1;
                view.UpdateScene(stop+5);
                for(int j=1;j<=22;j++)
                {
                    view.UpdateScene(stop+5+j*.05);
                    if(sample) AddFrame(view,animation,names[i]+" · 散步");
                }
                if(motion.Walk<.9 || motion.Clip.Current!=Capture.Take.Walk ||
                   Math.Abs(motion.Excursion-.19)>.03 || !view.Accelerated)
                    throw new Exception(names[i]+" 散步未启动 "+view.GraphicsError);
                DrawTile(view,walking,i,names[i]);
                double away=motion.Excursion;
                if(i%2==0) view.Desk.Key("D","D",true,stop+6.2);
                else view.Desk.Buttons(1,stop+6.2);
                view.UpdateScene(stop+6.25);
                if(motion.Walk!=0 || !motion.Returning || Math.Abs(motion.Excursion-away)>.001 ||
                    !view.Bubbles.HasLabel(i%2==0?"D":"左键"))
                    throw new Exception(names[i]+" 散步中断丢失首键或跳回");
                if(sample) AddFrame(view,animation,names[i]);
                view.Desk.Release(stop+6.3);
                for(int j=1;j<=3;j++)
                {
                    view.UpdateScene(stop+6.25+j*.05);
                    if(sample) AddFrame(view,animation,names[i]);
                }
                if(motion.Excursion<=0 || motion.Excursion>=away) throw new Exception("没有平滑返回");
                for(int j=1;j<=8;j++)
                {
                    view.UpdateScene(stop+6.4+j*.05);
                    if(sample) AddFrame(view,animation,names[i]);
                }
                if(motion.Returning || motion.Excursion!=0) throw new Exception("返回未完成");
                view.Mode=3;
                view.UpdateScene(stop+7);
                if(!motion.Napping || !motion.Closed) throw new Exception("睡眠模式失败");
                view.Mode=0;
                for(int j=0;j<4;j++)
                {
                    view.Quality=j;
                    view.UpdateScene(stop+8+j*.1);
                    if(!view.Accelerated) throw new Exception(view.GraphicsError);
                }
                view.Quality=1;
                if(sample && i==0)
                {
                    var solo=new GifBitmapEncoder();
                    foreach(var frame in animation.Frames) solo.Frames.Add(frame);
                    WriteAnimation(solo,Path.Combine(output,"路飞键鼠演示.gif"));
                }
                view.SetSolo(true);
                view.RotateView(145,0);
                view.UpdateScene(stop+9);
                DrawTile(view,inspection,i,names[i]);
                view.SetSolo(false);
            }
            PetImage.Save(Path.Combine(Path.GetDirectoryName(report),"六人眨眼.png"),blinks);
            PetImage.Save(Path.Combine(output,"六人挥手.png"),greetings);
            PetImage.Save(Path.Combine(output,"专属动作.png"),idleSheet);
            PetImage.Save(Path.Combine(output,"六人散步.png"),walking);
            PetImage.Save(Path.Combine(output,"六人表情.png"),faces);
            PetImage.Save(Path.Combine(output,"六人互动预览.png"),sheet);
            PetImage.Save(Path.Combine(output,"六人旋转检查.png"),inspection);
            if(sample) WriteAnimation(animation,Path.Combine(output,"六人键鼠演示.gif"));
            File.WriteAllText(report,"六人共通过 "+contacts+" 组键鼠组合，最大手臂延长 "+(reach-1).ToString("P2")+"。"+Environment.NewLine+"六个角色均通过原图匹配、模型切换、双臂独立位移、W 键指尖接触、握鼠、鼠标左右指、滚轮、旋转渲染、眨眼、悬停挥手、按键打断、摸头、专属动作、握鼠恢复、36 个表情、散步、键鼠打断时首键反馈与平滑归位、睡眠和四档 D3D11 渲染检查。");
            return 0;
        }
        catch(Exception ex) { File.WriteAllText(report,ex.ToString());return 1; }
    }

    private static void AddFrame(PetCanvas view,GifBitmapEncoder animation,string name)
    {
        var frame=new RenderTargetBitmap(400,400,96,96,PixelFormats.Pbgra32);
        DrawTile(view,frame,0,name);
        animation.Frames.Add(BitmapFrame.Create(frame));
    }

    private static void DrawTile(PetCanvas view,RenderTargetBitmap output,int index,string name)
    {
        var frame=new RenderTargetBitmap(512,510,192,192,PixelFormats.Pbgra32);
        frame.Render(view);
        var tile=new DrawingVisual();
        using(var dc=tile.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(index%3*400,index/3*400));
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(54,81,116),Color.FromRgb(15,29,50),75),
                null,new Rect(0,0,400,400));
            dc.DrawImage(frame,new Rect(0,1,400,398));
            dc.DrawText(new FormattedText(name,System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,new Typeface("Microsoft YaHei UI"),17,Brushes.White,1),new Point(19,16));
            dc.Pop();
        }
        output.Render(tile);
    }
}
