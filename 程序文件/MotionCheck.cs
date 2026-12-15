using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;

internal sealed partial class DesktopPet
{
    private static void CheckWalk(string root,string report,bool sample)
    {
        var view=new PetCanvas();
        view.Measure(new Size(256,255));
        view.Arrange(new Rect(0,0,256,255));
        var model=Directory.GetFiles(Path.Combine(root,"角色库","模型"),"五档路飞 · 双手互动 · *.skin.glb").First();
        view.SetCharacter(null,false,LuffyMesh.Load(model),false,false,true);
        var animation=new GifBitmapEncoder();
        try
        {
            view.SetSolo(true);
            double previous=0;
            for(int f=0;f<=120;f++)
            {
                if(f!=0) view.RotateView(3/.85,0);
                view.UpdateScene(f/30.0);
                double weight=ArmSkin.SideWeight(view.ViewYaw);
                if(!view.Accelerated || Math.Abs(weight-previous)>.20 || (f%60==30 && weight<.99))
                    throw new Exception("旋转时材质过渡异常 "+view.GraphicsError);
                previous=weight;
                if(sample) WalkFrame(view,animation,0);
            }
            view.SetSolo(false);
            view.Mode=1;
            view.Desk.Release(5);
            if(!view.Skin.Sculpted) throw new Exception("未加载路飞分层模型");
            var rest=view.Skin.Original.Positions;
            var moving=(MeshGeometry3D)view.Skin.Shape.Geometry;
            double floor=rest.Min(p=>p.Y);
            double center=rest.Average(p=>p.X);
            var soles=new int[2][];
            for(int i=0;i<2;i++)
            {
                soles[i]=Enumerable.Range(0,rest.Count)
                    .Where(j=>rest[j].Y<=floor+.001 && (rest[j].X<center)==(i==0)).ToArray();
                if(soles[i].Length<10) throw new Exception("鞋底顶点缺失");
            }
            double stepSpan=0,armSwing=0;
            var starts=new[]{22,30,38,46,54,91,99,108,115,124,132};
            int count=0;
            double worst=0;
            foreach(int side in new[]{1,-1})
            {
                view.Side=side;
                var lo=Enumerable.Repeat(double.PositiveInfinity,starts.Length).ToArray();
                var hi=Enumerable.Repeat(double.NegativeInfinity,starts.Length).ToArray();
                double start=side>0?8:20;
                view.Desk.Release(start-2.9);
                view.UpdateScene(start-2.9);
                for(int f=0;f<=232;f++)
                {
                    view.UpdateScene(start+f/30.0);
                    var skin=view.Skin;
                    var m=skin.Motion;
                    double offset=m.Excursion*skin.WalkWidth*side;
                    if(sample && side==1) WalkFrame(view,animation,offset);
                    if(m.Walk<.99) continue;
                    var points=moving.Positions;
                    stepSpan=Math.Max(stepSpan,Math.Abs(skin.Sole(0).Z-skin.Sole(1).Z));
                    double left=0,right=0;
                    foreach(int index in soles[0]) left+=view.OnScreen(points[index]).X;
                    foreach(int index in soles[1]) right+=view.OnScreen(points[index]).X;
                    var handA=skin.WalkPalm(0);
                    var handB=skin.WalkPalm(1);
                    if(handB.X-handA.X<1.42) throw new Exception("行走时双腕间距不足");
                    armSwing=Math.Max(armSwing,Math.Abs(handA.Z-handB.Z));
                    for(int j=0;j<starts.Length;j++)
                    {
                        if(m.Clip.Frame<starts[j] || m.Clip.Frame>starts[j]+4) continue;
                        int foot=j<5?j%2:1-j%2;
                        double x=(foot==0?left:right)/soles[foot].Length;
                        double pixel=350*(offset+x/4.25);
                        lo[j]=Math.Min(lo[j],pixel);
                        hi[j]=Math.Max(hi[j],pixel);
                    }
                }
                for(int j=0;j<starts.Length;j++)
                {
                    double drift=hi[j]-lo[j];
                    if(!(drift>=0 && drift<1.0)) throw new Exception("支撑脚滑动 "+starts[j]+" "+drift);
                    worst=Math.Max(worst,drift);
                    count++;
                }
            }
            if(stepSpan<1.1 || armSwing<.55) throw new Exception("迈步或摆臂幅度不足 "+stepSpan+" "+armSwing);
            File.AppendAllText(report,string.Format("\r\n路飞 360° 环视通过。双脚最大前后间距 {0:F2}，双腕最大前后间距 {1:F2}（模型单位）。",stepSpan,armSwing));
            File.AppendAllText(report,string.Format("\r\n350 宽窗口左右两方向共 {0} 段直行支撑期，鞋底顶点中心最大水平漂移 {1:F3} 像素。",count,worst));
            if(sample) WriteAnimation(animation,Path.Combine(root,"预览","路飞环视与步态.gif"),30);
        }
        finally { view.StopRenderer(); }
    }

    private static void WalkFrame(PetCanvas view,GifBitmapEncoder animation,double offset)
    {
        var image=new RenderTargetBitmap(512,510,192,192,PixelFormats.Pbgra32);
        image.Render(view);
        var frame=new RenderTargetBitmap(800,400,96,96,PixelFormats.Pbgra32);
        var scene=new DrawingVisual();
        using(var dc=scene.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(57,82,106),Color.FromRgb(17,29,49),88),
                             null,new Rect(0,0,800,400));
            var line=new Pen(PetCanvas.Paint(71,91,111),1);
            for(int x=14;x<800;x+=30) dc.DrawLine(line,new Point(x,380),new Point(x,385));
            dc.DrawLine(line,new Point(14,380),new Point(786,380));
            dc.DrawImage(image,new Rect(200+400*(offset-(view.Solo?0:view.Skin.WalkWidth*.5)),1,400,398));
        }
        frame.Render(scene);
        animation.Frames.Add(BitmapFrame.Create(frame));
    }

    private static int CheckMotion(string root,string checks,bool sample)
    {
        var report=Path.Combine(checks,"人物动作验证.txt");
        var view=new PetCanvas();
        try
        {
            view.Measure(new Size(256,255));
            view.Arrange(new Rect(0,0,256,255));
            var model=Directory.GetFiles(Path.Combine(root,"角色库","模型"),"索隆 · 双手互动 · *.skin.glb").First();
            view.SetCharacter(null,false,LuffyMesh.Load(model),false,false,true);
            var sequence=new GifBitmapEncoder();
            Point3D prev=new Point3D(),origin=prev,first=prev;
            double turn=0,run=0,peak=0,previousDistance=0,furthest=0,maxWrist=0;
            int landed=0,frames=0;
            double low=1,high=-1,lowest=1,highest=-1;
            string action=null,key=null;
            File.WriteAllText(report,"索隆 30 fps\r\n");
            for(int f=0;f<=410;f++)
            {
                double t=f/30.0;
                if(f==16 || f==75 || f==326)
                {
                    key=f==16?"A":"W";
                    action=f==16?"A":f==75?"招手转W":"散步转W";
                    landed=frames=0;
                    peak=0;
                    view.Desk.Key(key,key,true,t-1/30.0);
                    origin=prev;
                }
                if(f==21) view.Desk.Key("A","A",false,t);
                if(f==81 || f==332) view.Desk.Key("W","W",false,t);
                if(f>=95) view.Mode=1;
                if(f>=352 && f<388 && (f-352)%4<2)
                {
                    string nextKey=((f-352)/4)%2==0?"A":"L";
                    view.Desk.Key(nextKey,nextKey,(f-352)%4==0,t);
                }
                if(f==389) view.Desk.Move(45,16,t);
                if(f==397) view.Desk.Move(-76,-24,t);
                view.UpdateScene(t,f>=39 && f<75?(double?).6:null);
                var wrist=view.Worker.Wrist;
                if(f==74 && view.Skin.Motion.Wave<.6) throw new Exception("招手基准无效");
                if(action!=null)
                {
                    if(++frames==1)
                    {
                        first=wrist;
                        if(!view.Bubbles.HasLabel(key)) throw new Exception("缺少按键即时反馈");
                    }
                    peak=Math.Max(peak,(wrist-prev).Length);
                    if(((MeshGeometry3D)view.Skin.Shape.Geometry).Positions.Any(p=>view.Desk.FingerOnKey(key,p)))
                        landed=frames;
                    if(landed>0 || frames==(key=="A"?3:9))
                    {
                        double span=(wrist-origin).Length;
                        double ratio=(first-origin).Length/span;
                        File.AppendAllText(report,string.Format("{0} 首帧 {1:P1} 峰值 {2:P1} 首次接触 {3} 帧\r\n",action,ratio,peak/span,landed));
                        if(landed==0 || ratio>.45 || (action=="招手转W" && (landed<6 || peak/span>.33)))
                            throw new Exception("手腕突跳或落键失败");
                        action=null;
                    }
                }
                if(f>=363 && f<387)
                {
                    low=Math.Min(low,wrist.Y);
                    high=Math.Max(high,wrist.Y);
                    lowest=Math.Min(lowest,view.Worker.MouseWrist.Y);
                    highest=Math.Max(highest,view.Worker.MouseWrist.Y);
                }
                if(f>=355 && f<388 && (f-355)%4==0)
                {
                    string nextKey=((f-355)/4)%2==0?"A":"L";
                    var geo=(MeshGeometry3D)view.Skin.Shape.Geometry;
                    if(!geo.Positions.Any(p=>view.Desk.FingerOnKey(nextKey,p)))
                        throw new Exception("快速交替敲键未接触 "+nextKey+" "+f);
                }
                if(f>=393 && !view.Desk.PalmOnMouse(view.Worker.MouseWrist))
                    throw new Exception("快速打字后未重新握鼠");
                // The performer swings an arm through the turn. Check deceleration
                // against the captured root, not a wrist moving independently of it.
                double distance=view.Skin.Motion.Excursion;
                double delta=Math.Abs(distance-previousDistance);
                previousDistance=distance;
                furthest=Math.Max(furthest,distance);
                if(f>=264 && f<=277) turn=Math.Max(turn,delta);
                if(f>=186 && f<=235) run=Math.Max(run,delta);
                if(f>=184 && f<=320) maxWrist=Math.Max(maxWrist,(prev-wrist).Length);
                prev=wrist;
                if(sample && (f<98 || f>=151)) AddFrame(view,sequence,"索隆");
            }
            File.AppendAllText(report,string.Format("行走/转身最大帧间路线位移 {0:F4} / {1:F4}\r\n",run,turn));
            File.AppendAllText(report,string.Format("快打双腕垂直行程 {0:F3} / {1:F3}\r\n",high-low,highest-lowest));
            if(Math.Min(high-low,highest-lowest)<.086) throw new Exception("快打手腕缺少起落");
            if(furthest<.98 || maxWrist>.24) throw new Exception("动捕路线或腕部不连续");
            if(turn>=run*.8) throw new Exception("没有在转身前减速");
            File.AppendAllText(report,"交替敲击 A/L 九次、转身减速、恢复握鼠通过。");
            view.Mode=0;
            view.Desk.Release(14);
            double minShift=1,maxShift=-1,maxY=-1;
            for(int i=0;i<=224;i++)
            {
                double t=(i<105?14:28.4)+i/30.0;
                view.UpdateScene(t);
                var clip=view.Skin.Motion.Clip;
                if(i<105)
                {
                    if(clip.Current!=Capture.Take.Wait) throw new Exception("待机未启用真人重心");
                    minShift=Math.Min(minShift,clip.Offset);
                    maxShift=Math.Max(maxShift,clip.Offset);
                }
                if(clip.Current==Capture.Take.Stretch)
                    maxY=Math.Max(maxY,Math.Min(view.Worker.Wrist.Y,view.Worker.MouseWrist.Y));
                if(sample) AddFrame(view,sequence,i<105?"索隆 · 待机":"索隆 · 伸展");
            }
            if(maxShift-minShift<.06 || maxY<.43) throw new Exception("待机或伸展幅度异常 "+(maxShift-minShift)+" / "+maxY);
            File.AppendAllText(report,string.Format("\r\n动捕待机重心跨度 {0:F3}，双腕同时抬高至 {1:F3}。",maxShift-minShift,maxY));
            if(sample) WriteAnimation(sequence,Path.Combine(root,"预览","索隆动作演示.gif"),30);
            CheckWalk(root,report,sample);
            return 0;
        }
        catch(Exception e){File.AppendAllText(report,e.ToString()); return 1;}
        finally{view.StopRenderer();}
    }
}
