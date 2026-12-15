using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

internal sealed partial class DesktopPet
{
    private static int CheckNami(string root,string checks)
    {
        string report=Path.Combine(checks,"娜美桌面验证.txt");
        var view=new PetCanvas();
        try
        {
            view.Measure(new Size(256,255));
            view.Arrange(new Rect(0,0,256,255));
            string models=Path.Combine(root,"角色库","模型");
            var model=LuffyMesh.Load(Path.Combine(models,NamiRole));
            view.SetCharacter(null,false,model,false,false,true);
            var rig=view.Skin.Player;
            var sheet=new RenderTargetBitmap(1200,800,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            double travel=0,peak=0,maxStride=0;
            view.OnTravel=delegate(double s){travel=s;peak=Math.Max(peak,s);};
            var tip=new Point3D(.221,-.010,-.076);
            var mouse=new Point3D(-.201,.059,-.060);
            var ankle=new Point3D(-.073,-.430,-.013);
            Point3D start=mouse;
            string log="";
            for(int f=0;f<=282;f++)
            {
                double t=f/30.0;
                if(f==6) view.Desk.Key("A","A",true,t);
                if(f==14) view.Desk.Key("A","A",false,t);
                if(f==25) view.Desk.Key("L","L",true,t);
                if(f==33) view.Desk.Key("L","L",false,t);
                if(f==44) { view.Desk.Move(84,-63,t);view.Desk.Buttons(1,t); }
                if(f==50) view.Desk.Buttons(2,t);
                if(f==62) { view.Desk.Move(-80,45,t);view.Desk.Buttons(4,t); }
                if(f==70) view.Desk.Buttons(8,t);
                if(f==80) view.Mode=1;
                if(f==213) view.Desk.Key("A","A",true,t);
                if(f==222) view.Desk.Key("A","A",false,t);
                if(f==235) { view.Mode=0;rig.Greet(t); }
                view.UpdateScene(t);
                if(!view.Accelerated) throw new Exception("Direct3D "+view.GraphicsError);
                if(f==12 || f==31 || f==220)
                {
                    string key=f==31?"L":"A";
                    var p=view.Skin.WorkArea.Inverse.Transform(rig.Bones[19].Transform(tip));
                    log+=key+" tip "+p+"\r\n";
                    if(f!=220 && !view.Desk.FingerOnKey(key,p)) log+="MISS\r\n";
                    if(f!=220)DrawTile(view,sheet,f==12?0:1,key);
                }
                if(f==49) start=rig.Bones[5].Transform(mouse);
                if(f==67)
                {
                    var shift=(rig.Bones[5].Transform(mouse)-start).Length;
                    if(shift<.019) throw new Exception("鼠标跟随不足 "+shift);
                    DrawTile(view,sheet,2,"右键");
                }
                if(f>=150 && f<212)maxStride=Math.Max(maxStride,(rig.Bones[13].Transform(ankle)-ankle).Length);
                if(f==177 || f==186) DrawTile(view,sheet,f==177?3:4,"散步");
                if(f==231 && travel>.001) throw new Exception("输入后未归位");
                if(f==254) DrawTile(view,sheet,5,"挥手");
            }
            log+="peak "+peak+" stride "+maxStride;
            PetImage.Save(Path.Combine(root,"预览","多视重建","娜美·桌面.png"),sheet);
            if(peak<.2 || maxStride<.05 || log.Contains("MISS")) throw new Exception(log);
            view.Direct3D=false;view.UpdateScene(9.5);
            var mesh=(MeshGeometry3D)view.Skin.Shape.Geometry;
            if(mesh.Positions==view.Skin.Original.Positions || mesh.Bounds.SizeY<.8) throw new Exception("CPU 路径异常");
            view.SetCharacter(null,false,null,true);
            view.UpdateScene(9.6);
            if(view.Rigged) throw new Exception("角色切换失败");
            view.SetCharacter(null,false,model,false,false,true);
            view.Direct3D=true;
            view.UpdateScene(9.7);
            if(!view.Accelerated || view.Skin.Player==rig) throw new Exception("重新加载失败");
            view.StopRenderer();
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var pet=new DesktopPet(app,Path.Combine(root,"角色库"),false);
            try
            {
                if(!pet.AllRoles().Contains(NamiRole)) throw new Exception("没有发现动捕角色");
                pet.SetCharacter(NamiRole,null);
                if(pet.canvas.Skin.Player==null || pet.preview.Skin.Player==null || pet.preview.Skin.Player==pet.canvas.Skin.Player)
                    throw new Exception("角色绑定或独立预览失败");
                pet.petWindow.Opacity=0;
                pet.petWindow.Show();
                pet.input.Paused=true;
                var area=SystemParameters.WorkArea;
                foreach(double x in new[]{area.Left+12,area.Right-pet.petWindow.Width-12})
                {
                    pet.petWindow.Left=x;
                    pet.WalkWindow(1);
                    double end=pet.petWindow.Left;
                    pet.WalkWindow(0);
                    log+="\r\nwindow "+x+" -> "+end+" -> "+pet.petWindow.Left;
                    if(Math.Abs(end-x)<10 || end<area.Left || end+pet.petWindow.Width>area.Right ||
                        Math.Abs(x-pet.petWindow.Left)>1) throw new Exception(log);
                }
            }
            finally {pet.CloseWindows();}
            File.WriteAllText(report,log+"\r\nPASS");
            return 0;
        }
        catch(Exception ex){ File.WriteAllText(report,ex.ToString());return 1; }
        finally{view.StopRenderer();}
    }
}
