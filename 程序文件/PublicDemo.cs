using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed partial class DesktopPet
{
    private static int PublicDemo(string root)
    {
        var view=new PetCanvas();
        try
        {
            view.Measure(new Size(256,255));
            view.Arrange(new Rect(0,0,256,255));
            var seq=new GifBitmapEncoder();
            var bot=Path.Combine(root,"角色库","模型","星铃.skin.glb");
            bool extra=File.Exists(bot);
            for(int j=0;j<(extra?3:2);j++)
            {
                view.SetCharacter(null,false,j==2?LuffyMesh.Load(bot):null,j==1,false,j==2,j==0);
                if(j==2 && (view.Skin==null || view.Skin.Motion==null)) throw new Exception("未绑定角色");
                view.ResetView();
                for(int i=0;i<56;i++)
                {
                    double t=(j*56+i)*.05;
                    view.Desk.DemoFrame(i,t);
                    if(i>30)view.RotateView(1.65,0);
                    view.UpdateScene(t);
                    AddFrame(view,seq,j==0?"青屿":j==1?"霁蓝":"星铃 · 扩展包");
                }
            }
            WriteAnimation(seq,Path.Combine(root,"demo.gif"));
            return 0;
        }
        catch(Exception e){File.WriteAllText(Path.Combine(root,"demo-error.txt"),e.ToString());return 1;}
        finally{view.StopRenderer();}
    }
}
