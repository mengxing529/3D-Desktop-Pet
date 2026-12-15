using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;

internal sealed partial class DesktopPet
{
    private readonly Dictionary<string,Window> guests=new Dictionary<string,Window>();
    private readonly Dictionary<string,ImageSource> portraits=new Dictionary<string,ImageSource>();

    private object RoleItem(string file)
    {
        string label=DisplayName(file);
        if(!IsCrew(file)) return label;
        string name=label.Split('（')[0];
        ImageSource face;
        if(!portraits.TryGetValue(name,out face))
        {
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"程序文件","头像",name+".png");
            if(!File.Exists(path)) return label;
            try { portraits[name]=face=PetImage.Load(path,false); }
            catch(IOException) { return label; }
            catch(FileFormatException) { return label; }
        }
        var row=new StackPanel {Orientation=Orientation.Horizontal};
        row.Children.Add(new Border {Background=new ImageBrush(face),Width=24,Height=24,
            CornerRadius=new CornerRadius(12),Margin=new Thickness(0,0,7,0)});
        row.Children.Add(new TextBlock {Text=label,VerticalAlignment=VerticalAlignment.Center});
        return row;
    }

    private void GuestMenu(ContextMenu menu)
    {
        var list=new MenuItem {Header="一起工作   ·   "+(1+guests.Count)+" / 3"};
        foreach(string file in CharacterFiles().Where(f=>(IsCrew(f) || f.Contains(" · 前爪互动 · ")) && f!=currentFile))
        {
            string role=file;
            bool showing=guests.ContainsKey(role);
            var option=new MenuItem {Header=RoleItem(role),IsChecked=showing,IsEnabled=showing || guests.Count<2};
            option.Click+=delegate { TryAction(delegate { ToggleGuest(role); }); };
            list.Items.Add(option);
        }
        if(guests.Count>0) AddMenu(list,"只留主角色",CloseGuests);
        if(list.Items.Count>0) menu.Items.Add(list);
    }

    private void SyncGuests()
    {
        foreach(var win in guests.Values)
        {
            var view=(PetCanvas)win.Content;
            view.Direct3D=canvas.Direct3D;
            view.Quality=canvas.Quality==3?3:0;
            view.Mode=canvas.Mode>=2?canvas.Mode:0;
            view.Desk.Release(view.Seconds);
            view.Bubbles.Clear();
        }
    }

    private void CloseGuests()
    {
        foreach(var win in guests.Values.ToArray()) win.Close();
    }

    private void ToggleGuest(string role)
    {
        Window open;
        if(guests.TryGetValue(role,out open)) { open.Close(); return; }
        if(input==null || guests.Count>=2 || role==currentFile || !(IsCrew(role) || role.Contains(" · 前爪互动 · "))) return;
        var view=new PetCanvas { HideBubbles=true };
        view.SetCharacter(null,false,LuffyMesh.Load(Path.Combine(Models,role)),false,false,true);
        double width=Math.Min(320,petWindow.Width*.85);
        var win=new Window {
            Title="桌宠 · "+DisplayName(role).Split('（')[0],Width=width,Height=width*PetCanvas.CanvasHeight/256,
            AllowsTransparency=true,Background=Brushes.Transparent,WindowStyle=WindowStyle.None,
            ResizeMode=ResizeMode.NoResize,Topmost=true,ShowInTaskbar=false,ShowActivated=false,Content=view,
            WindowStartupLocation=WindowStartupLocation.Manual,Top=petWindow.Top+petWindow.Height-width*PetCanvas.CanvasHeight/256
        };
        var screen=System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(petWindow).Handle).WorkingArea;
        var scale=PresentationSource.FromVisual(petWindow).CompositionTarget.TransformFromDevice;
        double left=scale.Transform(new Point(screen.Left,0)).X,right=scale.Transform(new Point(screen.Right,0)).X;
        var windows=guests.Values.Concat(new[]{petWindow});
        double start=windows.Min(w=>w.Left),end=windows.Max(w=>w.Left+w.Width);
        win.Left=start-left>right-end ? start-width : end;
        WireRotation(view,true);
        win.SourceInitialized+=delegate { ((HwndSource)PresentationSource.FromVisual(win)).AddHook(KeepFocus); };
        win.MouseWheel+=delegate(object s,System.Windows.Input.MouseWheelEventArgs e) {
            double size=Math.Max(145,Math.Min(600,win.Width+(e.Delta>0?20:-20)));
            win.Left+=(win.Width-size)/2;win.Top+=(win.Width-size)/2;
            win.Width=size;win.Height=size*PetCanvas.CanvasHeight/256;
            KeepOnScreen(win);
        };
        win.MouseRightButtonUp+=delegate {
            var menu=new ContextMenu();
            AddMenu(menu,"专属动作",view.StartGesture);
            AddMenu(menu,"视角回正",view.ResetView);
            AddMenu(menu,"收起这位伙伴",win.Close);
            menu.PlacementTarget=view;
            menu.Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen=true;
        };
        win.Closed+=delegate {
            view.StopRenderer();
            guests.Remove(role);
            input.Others.Remove(view);
        };
        guests.Add(role,win);
        input.Others.Add(view);
        SyncGuests();
        try { win.Show(); KeepOnScreen(win); }
        catch { win.Close(); throw; }
    }
}
