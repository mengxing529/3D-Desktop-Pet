using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Forms = System.Windows.Forms;

internal sealed partial class DesktopPet
{
    private const string ScholarRole = "@scholar", HumanRole = "@human", WorkerRole = "@studio", PuppyRole = "@puppy", LuffyRole = "@luffy";
    private static readonly Brush Ink = PetCanvas.Paint(25,43,67), Muted = PetCanvas.Paint(75,97,123),
        Background = PetCanvas.Paint(244,248,253), White = PetCanvas.Paint(255, 255, 255),
        Mint = PetCanvas.Paint(207,222,242), Accent = PetCanvas.Paint(33,96,204);
    private readonly Application app;
    private readonly string store;
    private readonly string library;
    private readonly PetCanvas canvas = new PetCanvas();
    private readonly PetCanvas preview = new PetCanvas();
    private readonly Window petWindow;
    private readonly Window panel;
    private readonly ComboBox characters = new ComboBox();
    private readonly ComboBox moods = new ComboBox();
    private readonly CheckBox removeBackground = new CheckBox();
    private readonly TextBlock status;
    private readonly Button visibility;
    private Button demonstrate, removeRole, restoreRole, gesture;
    private readonly HashSet<string> removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private const int DefaultPetWidth=350;
    private readonly Forms.NotifyIcon tray;
    private DesktopInput input;
    private string currentFile = PuppyRole;
    private System.Windows.Media.Media3D.Model3D luffy;
    private Mood currentMood;
    private bool refreshing, closing;
    private Forms.ToolStripMenuItem passMenu;
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern int GetStyle(IntPtr hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)] private static extern int SetStyle(IntPtr hwnd,int index,int style);
    private bool ClickThrough
    {
        get { return (GetStyle(new WindowInteropHelper(petWindow).Handle,-20)&0x20)!=0; }
    }

    private void ToggleClickThrough()
    {
        var hwnd=new WindowInteropHelper(petWindow).Handle;
        // WS_EX_TRANSPARENT lets clicks through the layered pet, keeping the tray usable.
        if(SetStyle(hwnd,-20,GetStyle(hwnd,-20)^0x20)==0 && Marshal.GetLastWin32Error()!=0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        foreach(var win in guests.Values)
        {
            var handle=new WindowInteropHelper(win).Handle;
            SetStyle(handle,-20,GetStyle(handle,-20)^0x20);
        }
        if(passMenu!=null) passMenu.Checked=ClickThrough;
    }

    private void ToggleBubbles()
    {
        preview.HideBubbles=canvas.HideBubbles=!canvas.HideBubbles;
        preview.Bubbles.Clear();
        canvas.Bubbles.Clear();
        SaveSelection();
    }

    [DllImport("user32.dll")] private static extern void SetProcessDPIAware();

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs missing) {
            string name=new System.Reflection.AssemblyName(missing.Name).Name;
            if(!name.StartsWith("SharpDX",StringComparison.Ordinal)) return null;
            using(var src=typeof(DesktopPet).Assembly.GetManifestResourceStream(name+".dll"))
            {
                if(src==null) return null;
                using(var reader=new BinaryReader(src))
                    return System.Reflection.Assembly.Load(reader.ReadBytes((int)src.Length));
            }
        };
        SetProcessDPIAware();
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string checks=Path.Combine(root,"程序文件","验证");
        if(args.Contains("--public-demo")) return PublicDemo(root);
        if(args.Contains("--nami-test")) return CheckNami(root,Directory.CreateDirectory(checks).FullName);
        if(args.Contains("--crew-test") || args.Contains("--self-test") || args.Contains("--sample-frames"))
            Directory.CreateDirectory(checks);
        if(args.Contains("--motion-test")) return CheckMotion(root,Directory.CreateDirectory(checks).FullName,args.Contains("--sample-frames"));
        if(args.Contains("--animal-test"))
        {
            Directory.CreateDirectory(checks);
            try
            {
                CheckAnimal(Directory.GetFiles(Path.Combine(root,"角色库","模型"),"狗狗 · 前爪互动 · *.skin.glb").First(),checks,args.Contains("--sample-frames"));
                return 0;
            }
            catch(Exception error) {File.WriteAllText(Path.Combine(checks,"动物验证.txt"),error.ToString());return 1;}
        }
        if (args.Contains("--crew-test")) return CheckCrew(root,args.Contains("--sample-frames"));
        if (args.Contains("--self-test")) return SelfTest(checks,args.Contains("--models"));
        if (args.Contains("--sample-frames"))
        {
            SaveSampleFrames(checks);
            return 0;
        }
        bool first;
        using (Mutex oneApp = new Mutex(true, "3DDesktopPet.SingleImageDesktopPet", out first))
        {
            if (!first)
            {
                MessageBox.Show("桌宠已在运行。请从系统托盘打开控制面板。", "桌宠");
                return 0;
            }
            Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            try
            {
                DesktopPet pet = new DesktopPet(app, Path.Combine(root, "角色库"), true);
                pet.Show();
                if(args.Contains("--studio")) pet.ShowPanel();
                return app.Run();
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "桌宠启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }

    private DesktopPet(Application app, string store, bool useTray)
    {
        this.app = app;
        this.store = store;
        library = Path.Combine(store, "图片");
        Directory.CreateDirectory(library);
        petWindow = new Window {
            Title = "桌宠", Width = DefaultPetWidth, Height = DefaultPetWidth*PetCanvas.CanvasHeight/256, AllowsTransparency = true,
            Background = Brushes.Transparent, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            Topmost = true, ShowInTaskbar = false, ShowActivated = false, Content = canvas,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        Rect work = SystemParameters.WorkArea;
        petWindow.Left = work.Right - petWindow.Width - 14;
        petWindow.Top = work.Bottom - petWindow.Height - 12;
        petWindow.SourceInitialized += delegate {
            HwndSource source = (HwndSource)PresentationSource.FromVisual(petWindow);
            input = new DesktopInput(source, canvas, preview);
            source.AddHook(KeepFocus);
        };
        WireRotation(canvas, true);
        WireRotation(preview, false);
        petWindow.MouseWheel += delegate(object sender, MouseWheelEventArgs e) {
            TryAction(delegate {
                AdjustSize((int)petWindow.Width+(e.Delta>0?20:-20));
                KeepOnScreen();
                SaveSelection();
            });
        };
        petWindow.MouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) {
            ContextMenu menu = new ContextMenu();
            AddMenu(menu, "控制面板", ShowPanel);
            StudioMenu(menu);
            AddMenu(menu, "添加图片角色…", delegate { ShowPanel(); generationMode.SelectedIndex=0; ChooseSource(); });
            AddMenu(menu, "创建 3D 角色…", delegate { ShowPanel(); generationMode.SelectedIndex=1; ChooseSource(); });
            if(canvas.Rigged && canvas.Skin.Motion!=null) AddMenu(menu,"专属动作",PlayGesture);
            if(canvas.IsPhotoSkin) AddMenu(menu,"查看角色三视图…",delegate { TryAction(ShowAngles); });
            AddMenu(menu, "视角回正", canvas.ResetView);
            AddMenu(menu, "只看角色", delegate { SetSolo(!canvas.Solo); },canvas.Solo);
            MenuItem roles = new MenuItem { Header = "切换角色 / 皮肤" };
            foreach (string file in CharacterFiles())
            {
                string captured = file;
                AddMenu(roles, DisplayName(file), delegate { TryAction(delegate { SelectCharacter(captured); }); }, file == currentFile);
            }
            menu.Items.Add(roles);
            AddMenu(menu,"移除当前角色…",AskRemove);
            if(removed.Count>0) menu.Items.Add(RestoreMenu());
            MenuItem expressions = new MenuItem { Header = "切换表情" };
            for (int i = 0; i < PetCanvas.MoodNames.Length; i++)
            {
                Mood captured = (Mood)i;
                AddMenu(expressions, PetCanvas.MoodNames[i], delegate { TryAction(delegate { SelectMood(captured); }); }, currentMood == captured);
            }
            if (canvas.CanExpress) menu.Items.Add(expressions);
            AddMenu(menu, "显示键鼠气泡", delegate { TryAction(ToggleBubbles); },!canvas.HideBubbles);
            if(tray!=null) AddMenu(menu,"鼠标穿透（托盘可关闭）",delegate { TryAction(ToggleClickThrough); });
            AddMenu(menu, "隐藏桌宠", TogglePet);
            AddMenu(menu, "退出", Exit);
            menu.PlacementTarget = canvas;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen = true;
            e.Handled = true;
        };
        petWindow.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
            if (closing) return;
            e.Cancel = true;
            if (tray != null) TogglePet();
            else ShowPanel();
        };

        panel = new Window {
            Title = "桌宠 · 控制面板", Width = 808, Height = 660, MinWidth = 740, MinHeight = 625,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Background,
            FontFamily = new FontFamily("Microsoft YaHei UI"), Foreground = Ink, AllowDrop = true
        };
        panel.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
            if (!closing) { e.Cancel = true; panel.Hide(); }
        };
        petWindow.AllowDrop = true;
        petWindow.Drop += delegate(object sender, DragEventArgs e) {
            var files=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(files==null || files.Length==0 || busy) return;
            ShowPanel();
            generationMode.SelectedIndex=0;
            HandleSources(files);
        };
        panel.Drop += delegate(object sender, DragEventArgs e) {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0)
                HandleSources(files);
        };
        status = Label("", 12, Muted);
        status.MinHeight = 38;
        visibility = MakeButton("隐藏桌宠", TogglePet, false);
        panel.Content = BuildPanel();
        if (useTray)
        {
            tray = new Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Text = "桌宠", Visible = true };
            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
            menu.Items.Add("控制面板", null, delegate { ShowPanel(); });
            menu.Items.Add("和我聊聊",null,delegate { OpenChat(); });
            companionTimer.Start();
            menu.Items.Add("显示或隐藏桌宠", null, delegate { TogglePet(); });
            passMenu=new Forms.ToolStripMenuItem("鼠标穿透",null,delegate { TryAction(ToggleClickThrough); });
            menu.Items.Add(passMenu);
            menu.Items.Add("退出", null, delegate { Exit(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowPanel(); };
        }
        Restore();
    }

    private Grid BuildPanel()
    {
        Grid grid = new Grid { Margin = new Thickness(24) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(252) });
        Border stage = new Border {
            Background = new LinearGradientBrush(Color.FromRgb(29,52,80),Color.FromRgb(14,22,41),65), CornerRadius = new CornerRadius(20), Margin = new Thickness(0, 0, 24, 0)
        };
        Grid picture = new Grid();
        preview.Width = DefaultPetWidth;
        preview.Height = PetCanvas.CanvasHeight*DefaultPetWidth/256;
        picture.Children.Add(preview);
        TextBlock title = Label("桌宠工作室", 22, White);
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(18, 14, 0, 0);
        title.VerticalAlignment = VerticalAlignment.Top;
        picture.Children.Add(title);
        gesture=MakeButton("专属动作",PlayGesture,true);
        gesture.HorizontalAlignment=HorizontalAlignment.Right;
        gesture.VerticalAlignment=VerticalAlignment.Top;
        gesture.Width=96;
        gesture.Margin=new Thickness(0,14,16,0);
        picture.Children.Add(gesture);
        TextBlock hint = Label("拖动旋转   ·   双击回正   ·   拖入图片或模型", 12, PetCanvas.Paint(171,202,231));
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.VerticalAlignment = VerticalAlignment.Bottom;
        hint.Margin = new Thickness(0, 0, 0, 70);
        AddStudio(picture);
        picture.Children.Add(hint);
        stage.Child = picture;
        grid.Children.Add(stage);

        StackPanel controls = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(controls, 1);
        grid.Children.Add(controls);
        controls.Children.Add(Label("角色 / 皮肤", 13, Ink));
        characters.MinHeight = 32;
        characters.Padding = new Thickness(7, 4, 7, 4);
        characters.Margin = new Thickness(0, 6, 0, 9);
        characters.SelectionChanged += delegate {
            if (!refreshing && characters.SelectedIndex >= 0)
            {
                string file = ((ComboBoxItem)characters.SelectedItem).Tag as string;
                TryAction(delegate { SelectCharacter(file); });
                if (currentFile != file) RefreshChoices();
            }
        };
        controls.Children.Add(characters);
        var manage=new System.Windows.Controls.Primitives.UniformGrid { Rows=1,Columns=2,Margin=new Thickness(0,0,0,9) };
        removeRole=MakeButton("移除当前角色",AskRemove,false);
        removeRole.Margin=new Thickness(0,0,4,0);
        restoreRole=MakeButton("恢复角色 ▾",delegate {
            var menu=new ContextMenu { PlacementTarget=restoreRole, Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom };
            FillRestore(menu);
            menu.IsOpen=true;
        },false);
        restoreRole.Margin=new Thickness(4,0,0,0);
        manage.Children.Add(removeRole);
        manage.Children.Add(restoreRole);
        controls.Children.Add(manage);
        var actions=new System.Windows.Controls.Primitives.UniformGrid {Rows=1,Columns=2,Margin=new Thickness(0,0,0,16)};
        var inspect=MakeButton("整体 / 只看角色",delegate { SetSolo(!canvas.Solo); },false);
        inspect.Margin=new Thickness(0,0,4,0);
        actions.Children.Add(inspect);
        demonstrate=MakeButton("演示全部动作",delegate {
            SetSolo(false);
            if(!petWindow.IsVisible) TogglePet();
            canvas.StartDemo();
            preview.StartDemo();
        },false);
        demonstrate.Margin=new Thickness(4,0,0,0);
        demonstrate.ToolTip="演示 12 秒键鼠和待机动作。按键或点击可中断。";
        actions.Children.Add(demonstrate);
        controls.Children.Add(actions);
        AddGenerator(controls);
        controls.Children.Add(Label("表情", 13, Ink));
        moods.MinHeight = 32;
        moods.Padding = new Thickness(7, 4, 7, 4);
        moods.Margin = new Thickness(0, 6, 0, 13);
        foreach (string name in PetCanvas.MoodNames) moods.Items.Add(name);
        moods.SelectionChanged += delegate {
            if (!refreshing && moods.SelectedIndex >= 0)
                TryAction(delegate { SelectMood((Mood)moods.SelectedIndex); });
        };
        controls.Children.Add(moods);
        controls.Children.Add(visibility);
        status.Margin = new Thickness(0, 9, 0, 0);
        controls.Children.Add(status);
        return grid;
    }

    private static TextBlock Label(string title, double size, Brush color)
    {
        return new TextBlock { Text = title, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap };
    }

    private static Button MakeButton(string title, Action action, bool primary)
    {
        Button button = new Button { Content = title, Height = 36, HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = primary ? Accent : White, Foreground = primary ? White : Ink,
            BorderBrush = primary ? Accent : Mint, BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
        ControlTemplate template = new ControlTemplate(typeof(Button));
        FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") {
            RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") {
            RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        template.VisualTree = border;
        Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.83));
        template.Triggers.Add(hover);
        button.Template = template;
        button.Click += delegate { action(); };
        return button;
    }

    private static void AddMenu(ItemsControl parent, string title, Action action, bool selected = false)
    {
        MenuItem item = new MenuItem { Header = title, IsChecked = selected };
        item.Click += delegate { action(); };
        parent.Items.Add(item);
    }

    private static IntPtr KeepFocus(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0x21) return IntPtr.Zero;
        handled = true;
        return new IntPtr(3); // MA_NOACTIVATE
    }

    private void WireRotation(PetCanvas view, bool movableWindow)
    {
        bool rotating = false;
        Point previous = new Point();
        view.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
            Point point = e.GetPosition(view);
            if (e.ClickCount == 2)
            {
                view.ResetView();
                e.Handled = true;
                return;
            }
            if (movableWindow && (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            {
                var host=Window.GetWindow(view);
                if(host==petWindow) WalkWindow(0);
                host.DragMove();
                KeepOnScreen(host);
                if(host==petWindow) TryAction(SaveSelection);
                e.Handled = true;
                return;
            }
            if (view.CaptureMouse())
            {
                previous = point;
                rotating = true;
                e.Handled = true;
            }
        };
        view.MouseMove += delegate(object sender, MouseEventArgs e) {
            if (!rotating) return;
            Point current = e.GetPosition(view);
            view.RotateView(current.X - previous.X, current.Y - previous.Y);
            previous = current;
        };
        view.MouseLeftButtonUp += delegate { if (rotating) view.ReleaseMouseCapture(); };
        view.LostMouseCapture += delegate { rotating = false; };
    }

    private void KeepOnScreen(Window host=null)
    {
        if(host==null) host=petWindow;
        PresentationSource source = PresentationSource.FromVisual(host);
        Matrix fromDevice = source == null ? Matrix.Identity : source.CompositionTarget.TransformFromDevice;
        var middle=source==null ? new Point(host.Left,host.Top) :
            source.CompositionTarget.TransformToDevice.Transform(new Point(host.Left+host.Width/2,host.Top+host.Height/2));
        var screen = Forms.Screen.FromPoint(new System.Drawing.Point((int)middle.X,(int)middle.Y)).WorkingArea;
        Point min = fromDevice.Transform(new Point(screen.Left, screen.Top));
        Point max = fromDevice.Transform(new Point(screen.Right, screen.Bottom));
        host.Left = Math.Max(min.X, Math.Min(max.X - host.Width, host.Left));
        host.Top = Math.Max(min.Y, Math.Min(max.Y - host.Height, host.Top));
    }

    private void Show()
    {
        petWindow.Show();
        KeepOnScreen();
        if (currentFile.Length == 0) ShowPanel();
    }

    private static BitmapSource ThreeAngles(string path)
    {
        var view=new PetCanvas();
        view.Measure(new Size(256,255));
        view.Arrange(new Rect(0,0,256,255));
        view.SetCharacter(null,false,LuffyMesh.Load(path),false,false,true);
        view.SetSolo(true);
        var sheet=new RenderTargetBitmap(1200,400,96,96,PixelFormats.Pbgra32);
        for(int i=0;i<3;i++)
        {
            if(i!=0) view.RotateView(90/.85,0);
            view.UpdateScene(i*.1);
            DrawTile(view,sheet,i,new[]{"正面","侧面","背面"}[i]);
        }
        sheet.Freeze();
        return sheet;
    }

    private void ShowAngles()
    {
        var sheet=ThreeAngles(Path.Combine(Models,currentFile));
        var inspect=new Window {Title=RoleName()+" · 三视图（侧面和背面为模型估算）",
            Width=Math.Min(1030,SystemParameters.WorkArea.Width*.88),
            Height=Math.Min(395,SystemParameters.WorkArea.Height*.85),
            WindowStartupLocation=WindowStartupLocation.CenterScreen,Background=Ink,
            Content=new Image {Source=sheet,Stretch=Stretch.Uniform}};
        inspect.Show();
    }

    private void SetSolo(bool value)
    {
        canvas.SetSolo(value);
        preview.SetSolo(value);
    }

    private void PlayGesture()
    {
        SetSolo(false);
        if(!petWindow.IsVisible) TogglePet();
        canvas.StartGesture();
        preview.StartGesture();
    }

    private void ShowPanel()
    {
        panel.Show();
        if (panel.WindowState == WindowState.Minimized) panel.WindowState = WindowState.Normal;
        panel.Activate();
    }

    private void TogglePet()
    {
        if (petWindow.IsVisible) petWindow.Hide();
        else petWindow.Show();
        foreach(var win in guests.Values)
                if(petWindow.IsVisible) win.Show(); else win.Hide();
        visibility.Content = petWindow.IsVisible ? "隐藏桌宠" : "显示桌宠";
    }

    private void TryAction(Action action)
    {
        try { action(); }
        catch (Exception error)
        {
            status.Text = error.Message;
            if (!panel.IsVisible) MessageBox.Show(error.Message, "桌宠", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AdjustSize(int pixels)
    {
        WalkWindow(0);
        double width=Math.Max(145,Math.Min(600,pixels));
        petWindow.Left+=(petWindow.Width-width)/2;
        petWindow.Top+=(petWindow.Height-width*PetCanvas.CanvasHeight/256)/2;
        petWindow.Width=width;
        petWindow.Height=width*PetCanvas.CanvasHeight/256;
    }

    private void AskRemove()
    {
        if(!CharacterFiles().Skip(1).Any()) { ShowPanel(); status.Text="请先添加一个角色，至少保留一个角色。"; return; }
        string file=currentFile;
        if(MessageBox.Show("从角色列表移除「"+DisplayName(file)+"」？原图和模型会保留，可随时恢复。",
            "移除角色", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)==MessageBoxResult.Yes)
            TryAction(delegate { RemoveCharacter(file); });
    }

    private void RemoveCharacter(string file)
    {
        string next=CharacterFiles().FirstOrDefault(f=>f!=file);
        if(next==null) throw new InvalidOperationException("至少保留一个角色。");
        removed.Add(file);
        try { SelectCharacter(next); }
        catch { removed.Remove(file); RefreshChoices(); throw; }
        status.Text="已移除「"+DisplayName(file)+"」。可从「恢复角色」找回。";
    }

    private void FillRestore(ItemsControl menu)
    {
        foreach(string file in AllRoles().Where(removed.Contains))
        {
            string captured=file;
            AddMenu(menu,DisplayName(file),delegate { TryAction(delegate { SelectCharacter(captured); }); });
        }
    }

    private MenuItem RestoreMenu()
    {
        var item=new MenuItem { Header="恢复角色" };
        FillRestore(item);
        return item;
    }

    private IEnumerable<string> CharacterFiles() { return AllRoles().Where(f=>!removed.Contains(f)); }

    private IEnumerable<string> AllRoles()
    {
        var builtIn = new List<string> { ScholarRole, HumanRole, WorkerRole };
        if(PetCanvas.HasDogPhoto) builtIn.Add(PuppyRole);
        builtIn.Add("");
        if(File.Exists(LuffyMesh.FileName)) builtIn.Add(LuffyRole);
        var models=Directory.Exists(Models) ? Directory.GetFiles(Models,"*.glb")
            .Where(p=>!string.Equals(p,LuffyMesh.FileName,StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileName) :
            Enumerable.Empty<string>();
        return models.Where(f=>IsCrew(f) || f.Contains(" · 前爪互动 · ")).OrderBy(f=>f.StartsWith("五档路飞")?0:1)
            .Concat(builtIn).Concat(models.Where(f=>!IsCrew(f) && !f.Contains(" · 前爪互动 · "))).Concat(Directory.GetFiles(library, "*.png").Select(Path.GetFileName)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase));
    }

    private const string CrewTag=" · 双手互动 · 主体-";
    private const string NamiRole="娜美 · 多视动捕.skin.glb";
    private static bool IsCrew(string file) { return file==NamiRole || (IsSkin(file) && file.Contains(CrewTag)); }

    private static string DisplayName(string file)
    {
        if (file == ScholarRole) return "青屿（动态人形 · 双手互动）";
        if (file == HumanRole) return "小岚（动态人形 · 双手互动）";
        if (file == WorkerRole) return "霁蓝（键鼠互动 3D）";
        if (file == LuffyRole) return "五档路飞（静态检视）";
        if (file == PuppyRole) return "狗狗原照（内置）";
        if(file==NamiRole) return "娜美（多视动捕）";
        if(IsCrew(file)) return file.Substring(0,file.IndexOf(CrewTag,StringComparison.Ordinal))+"（动态 3D · 双手互动）";
        if(IsSkin(file))
        {
            string name=file.Substring(0,file.Length-SkinSuffix.Length);
            int separator=name.LastIndexOf(" · ",StringComparison.Ordinal);
            string title=separator>0 ? name.Substring(0,separator) : name;
            if(title.EndsWith(" · 前爪互动")) return title.Split('·')[0].Trim()+"（前爪互动 · 3D）";
            return title+(name.Contains(" · 原片-") ? "（原图含背景）" : "（原图皮肤）");
        }
        if(file.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)) return Path.GetFileNameWithoutExtension(file)+"（3D）";
        return file.Length == 0 ? "橘团（内置）" : Path.GetFileNameWithoutExtension(file);
    }

    private void Import(string source, bool cutout)
    {
        BitmapSource bitmap = PetImage.Load(source, cutout);
        string name = Path.GetFileNameWithoutExtension(source);
        if (name.Length > 80) name = name.Substring(0, 80);
        name = name.Trim(' ', '.');
        if (name.Length == 0) name = "新角色";
        string file = name + ".png";
        for (int number = 2; File.Exists(Path.Combine(library, file)); number++)
            file = name + " " + number + ".png";
        string temporary = Path.Combine(library, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            PetImage.Save(temporary, bitmap);
            File.Move(temporary, Path.Combine(library, file));
        }
        finally { File.Delete(temporary); }
        SetCharacter(file, bitmap);
        SaveSelection();
        status.Text = "已创建「" + DisplayName(file) + "」";
        if (!petWindow.IsVisible) TogglePet();
    }

    private void SelectCharacter(string file)
    {
        BitmapSource bitmap = file.EndsWith(".png",StringComparison.OrdinalIgnoreCase) ? PetImage.Load(Path.Combine(library,file),false) : null;
        SetCharacter(file, bitmap);
        SaveSelection();
    }

    private void SetCharacter(string file, BitmapSource bitmap, System.Windows.Media.Media3D.Model3D imported=null)
    {
        var mesh = file == LuffyRole ? (luffy ?? (luffy = LuffyMesh.Load(LuffyMesh.FileName))) :
            file.EndsWith(".glb",StringComparison.OrdinalIgnoreCase) ? imported??LuffyMesh.Load(Path.Combine(Models,file)) : null;
        removed.Remove(file);
        if(guests.ContainsKey(file)) guests[file].Close();
        currentFile = file;
        canvas.SetCharacter(bitmap, file == PuppyRole, mesh, file == WorkerRole, file == HumanRole, IsSkin(file), file == ScholarRole);
        preview.SetCharacter(bitmap, file == PuppyRole, mesh, file == WorkerRole, file == HumanRole, IsSkin(file), file == ScholarRole);
        ResetChat();
        if(!canvas.Rigged || canvas.Skin.Motion==null) preview.Mode=canvas.Mode=0;
        SyncGuests();
        status.Text = canvas.IsPhotoSkin ? SkinStatus() : canvas.Rigged ? "双臂跟随已开启，使用霁蓝的动作。" :
            canvas.Worker!=null ? "双手互动已开启。试试移动鼠标、交替按 A 和 L，再按 Ctrl + C。" :
            canvas.HasMesh ? "静态检视，人物不会操作键鼠。切换到青屿或小岚可体验双手互动。" : "";
        RefreshChoices();
    }

    private void SelectMood(Mood mood)
    {
        if(canvas.Solo && canvas.Rigged && canvas.Skin.Motion!=null) SetSolo(false);
        if(canvas.Mode==3) { canvas.Mode=preview.Mode=0; SyncGuests(); }
        currentMood = canvas.Expression = preview.Expression = mood;
        RefreshChoices();
        SaveSelection();
    }

    private void RefreshChoices()
    {
        refreshing = true;
        try
        {
            characters.Items.Clear();
            foreach (string file in CharacterFiles())
            {
                ComboBoxItem item = new ComboBoxItem { Content = RoleItem(file), Tag = file };
                characters.Items.Add(item);
                if (file == currentFile) characters.SelectedItem = item;
            }
            removeRole.IsEnabled=characters.Items.Count>1;
            restoreRole.IsEnabled=removed.Count>0;
            demonstrate.IsEnabled=canvas.Worker!=null;
            gesture.Visibility=canvas.Rigged && canvas.Skin.Motion!=null ? Visibility.Visible : Visibility.Collapsed;
            quality.SelectedIndex=canvas.Quality;
            activity.SelectedIndex=canvas.Mode;
            activity.IsEnabled=gesture.Visibility==Visibility.Visible;
            moods.IsEnabled = canvas.CanExpress;
            moods.SelectedIndex = !moods.IsEnabled ? -1 : (int)currentMood;
            moods.ToolTip = !moods.IsEnabled ? "这个模型暂不支持表情切换" : null;
        }
        finally { refreshing = false; }
    }

    private void Restore()
    {
        string file = Path.Combine(store, "使用设置.txt");
        SetCharacter(ScholarRole,null);
        if (File.Exists(file))
        {
            try
            {
                string[] saved = File.ReadAllLines(file);
                string role = saved.Length > 0 ? saved[0] : "";
                int pixels;
                if(saved.Length>=3 && int.TryParse(saved[2],out pixels)) AdjustSize(pixels);
                canvas.HideBubbles=preview.HideBubbles=saved.Contains("@noBubbles");
                string position=saved.FirstOrDefault(line=>line.StartsWith("@position "));
                if(position!=null)
                {
                    var parts=position.Split(' ');
                    int x,y;
                    if(parts.Length==3 && int.TryParse(parts[1],out x) && int.TryParse(parts[2],out y) &&
                       Math.Abs((double)x)<100000 && Math.Abs((double)y)<100000)
                    {
                        petWindow.Left=x;
                        petWindow.Top=y;
                    }
                }
                removed.UnionWith(saved.Skip(3).Intersect(AllRoles(),StringComparer.OrdinalIgnoreCase));
                if(removed.Contains(currentFile))
                {
                    string fallback=CharacterFiles().FirstOrDefault();
                    if(fallback==null) removed.Remove(currentFile);
                    else SetCharacter(fallback, fallback.EndsWith(".png",StringComparison.OrdinalIgnoreCase) ?
                        PetImage.Load(Path.Combine(library,fallback),false) : null);
                }
                if (CharacterFiles().Contains(role))
                    SetCharacter(role, !role.EndsWith(".png",StringComparison.OrdinalIgnoreCase) ? null :
                        PetImage.Load(Path.Combine(library, role), false));
                preview.Direct3D=canvas.Direct3D=!saved.Contains("@compat");
                reminders=saved.Contains("@break");
                for(int k=0;k<4;k++)
                {
                    if(saved.Contains("@quality "+k)) preview.Quality=canvas.Quality=k;
                    if(canvas.Rigged && canvas.Skin.Motion!=null && saved.Contains("@mode "+k)) preview.Mode=canvas.Mode=k;
                }
                Mood mood;
                // Older crew settings inherited an inactive mood from the last non-crew skin.
                if (saved.Length > 1 && (!IsCrew(currentFile) || saved.Contains("@crewMood")) && Enum.TryParse(saved[1], out mood) && Enum.IsDefined(typeof(Mood), mood))
                    currentMood = canvas.Expression = preview.Expression = mood;
            }
            catch (Exception error) { status.Text = "无法恢复上次的角色。 " + error.Message; }
        }
        RefreshChoices();
    }

    private void SaveSelection()
    {
        string target = Path.Combine(store, "使用设置.txt");
        string pending = target + ".tmp";
        try
        {
            var lines=new List<string> { currentFile,currentMood.ToString(),((int)petWindow.Width).ToString(),"@crewMood",
                "@quality "+canvas.Quality,"@mode "+canvas.Mode,
                "@position "+Math.Round(double.IsNaN(home)?petWindow.Left:home)+" "+Math.Round(petWindow.Top) };
            if(!canvas.Direct3D) lines.Add("@compat");
            if(reminders) lines.Add("@break");
            if(canvas.HideBubbles) lines.Add("@noBubbles");
            File.WriteAllLines(pending,lines.Concat(removed));
            if (File.Exists(target)) File.Replace(pending, target, null);
            else File.Move(pending, target);
        }
        finally { File.Delete(pending); }
    }

    private void Exit()
    {
        CloseWindows();
        app.Shutdown();
    }

    private void CloseWindows()
    {
        if (closing) return;
        closing = true;
        companionTimer.Stop();
        CloseGuests();
        if(chat!=null) chat.Close();
        canvas.StopRenderer();preview.StopRenderer();
        if (input != null) input.Dispose();
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
        panel.Close();
        petWindow.Close();
    }

    private static void TestSkinDrop(DesktopPet pet,string path)
    {
        var frame=new System.Windows.Threading.DispatcherFrame();
        var poll=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(40) };
        var started=Stopwatch.StartNew();
        poll.Tick+=delegate {
            if(!pet.busy || started.Elapsed.TotalMinutes>6) frame.Continue=false;
        };
        pet.panel.Dispatcher.BeginInvoke(new Action(delegate {
            pet.HandleSources(new[]{path});
            poll.Start();
        }));
        try { System.Windows.Threading.Dispatcher.PushFrame(frame); }
        finally { poll.Stop(); }
        if(pet.busy || !pet.canvas.IsPhotoSkin) throw new Exception("Skin drop failed. "+pet.status.Text);
    }

    private static void VerifyHumanSwap(DesktopPet pet,string root)
    {
        var view=pet.canvas;
        var driver=view.Worker;
        var witness=pet.preview.Worker;
        view.UpdateLayout();
        view.UpdateScene(0);
        view.Desk.Key("A","A",true,.2);
        view.Desk.Move(46,-40,.2);
        for(int j=0;j<=6;j++) view.UpdateScene(.2+j*.02);
        if(!view.Desk.PalmOnMouse(driver.MouseWrist) || !view.Desk.FingerOnKey("A",driver.Tip(1)))
            throw new Exception("Default human did not contact the key and mouse.");
        SavePreview(view,Path.Combine(root,"青屿预览.png"),.32);
        byte[] front=RenderUpper(view);
        var mouse=driver.MouseWrist;
        var key=driver.Wrist;
        pet.SelectCharacter(HumanRole);
        if(view.Worker!=driver || pet.preview.Worker!=witness || driver.Scholar || !driver.Human ||
           mouse!=driver.MouseWrist || key!=driver.Wrist || !view.Desk.Held("A"))
            throw new Exception("Changing the outer model reset the working pose.");
        view.UpdateScene(.33);
        if(front.SequenceEqual(RenderUpper(view))) throw new Exception("The outer model did not change.");
        view.Desk.Key("A","A",false,.38);
        view.Desk.Key("A","A",true,.65);
        view.Desk.Key("L","L",true,.79);
        for(int j=0;j<=6;j++) view.UpdateScene(.79+j*.02);
        if(driver.MouseWrist.X<-.45 || driver.Wrist.X<driver.MouseWrist.X+.25)
            throw new Exception("Typing did not engage both hands.");
        pet.SelectCharacter(ScholarRole);
        view.Desk.Move(-72,12,.92);
        view.Desk.Buttons(4,.92);
        for(int j=0;j<=7;j++) view.UpdateScene(.92+j*.02);
        if(view.Worker!=driver || !driver.Scholar || !view.Desk.PalmOnMouse(driver.MouseWrist) || driver.RightPress<.9)
            throw new Exception("Mouse did not take priority over typing.");
        var neutral=RenderUpper(view);
        pet.SelectMood(Mood.Happy);
        view.UpdateScene(1.06);
        if(neutral.SequenceEqual(RenderUpper(view))) throw new Exception("Human expression did not change.");
        pet.SelectMood(Mood.Neutral);
        view.Desk.Release(1.07);
        view.UpdateScene(3);
        VerifyRotation(view);
        pet.demonstrate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        double demo=view.Seconds;
        view.UpdateScene(demo+.22);
        if(!view.Desk.Held("K")) throw new Exception("Demo button failed.");
        view.SetKey("J","J",true);
        if(view.Desk.Held("K") || !view.Desk.Held("J")) throw new Exception("Live input did not interrupt demo.");
        view.SetKey("J","J",false);
        view.UpdateScene(demo+6);
        if(view.Desk.Held("L Ctrl")) throw new Exception("Demo left modifier pressed.");
        view.StartDemo();
        demo=view.Seconds;
        for(int i=0;i<140;i++) view.UpdateScene(demo+i*.05);
        if(driver.Stretch<.95) throw new Exception("Demo omitted stretch.");
        for(int i=140;i<=209;i++) view.UpdateScene(demo+i*.05);
        if(driver.Yawn<.95) throw new Exception("Demo omitted yawn.");
        view.UpdateScene(demo+12.2);
        if(driver.Stretch+driver.Yawn>0) throw new Exception("Demo did not finish.");
    }

    private static void VerifyIdle(PetCanvas target,string root,bool photo)
    {
        var rig=target.Worker;
        target.Desk.Release(8);
        target.UpdateScene(9);
        double raised=double.NegativeInfinity;
        for(int i=0;i<42;i++)
        {
            target.UpdateScene(26+i*.05);
            // Both wrists must clear the threshold together, even if one descends first.
            if(rig.Stretch>.8) raised=Math.Max(raised,Math.Min(rig.Wrist.Y,rig.MouseWrist.Y));
        }
        if(rig.Stretch<.95 || raised<.6)
            throw new Exception("Idle stretch failed, simultaneous wrist height "+raised);
        if(!photo) SavePreview(target,Path.Combine(root,"伸展预览.png"),28.06);
        target.Desk.Move(-38,28,28.1);
        for(int i=0;i<9;i++) target.UpdateScene(28.1+i*.025);
        if(rig.Stretch!=0 || !target.Desk.PalmOnMouse(rig.MouseWrist))
            throw new Exception("Mouse did not interrupt stretch.");
        for(int i=0;i<=32;i++) target.UpdateScene(61.1+i*.05);
        if(rig.Yawn<.95 || rig.Wrist.Y<.20) throw new Exception("Idle yawn failed.");
        if(!photo) SavePreview(target,Path.Combine(root,"哈欠预览.png"),62.71);
        target.Desk.Key("K","K",true,62.75);
        target.UpdateScene(62.86);
        if(rig.Yawn!=0 || !target.Desk.Held("K")) throw new Exception("Key did not interrupt yawn.");
        double peak=rig.Tap;
        if(photo)
        {
            // The hand must lower from the face before the finger presses.
            for(int i=1;i<=8;i++)
            {
                target.UpdateScene(62.86+i*.025);
                peak=Math.Max(peak,rig.Tap);
            }
        }
        if(peak<.85 || rig.Wrist.Y>-.19) throw new Exception("Hand did not return to K after yawn.");
        target.UpdateScene(82.75);
        if(rig.Stretch>0 || rig.Yawn>0) throw new Exception("Held key did not suppress idle.");
        target.Desk.Key("K","K",false,82.77);
        target.UpdateScene(83.30);
    }

    private static void VerifyFingerMotion(ArmSkin skin)
    {
        var mesh=(System.Windows.Media.Media3D.MeshGeometry3D)skin.Shape.Geometry;
        var m=new System.Windows.Media.Media3D.Point3D(-1,-.55,.74);
        var k=new System.Windows.Media.Media3D.Point3D(.62,-.52,.72);
        skin.Update(1,m,k,1,0,0,0,0,0,0,0);
        var a=mesh.Positions.ToArray();
        skin.Update(1.1,m,k,0,1,0,0,0,0,0,0);
        var b=mesh.Positions.ToArray();
        int first=0,second=0;
        for(int i=0;i<a.Length;i++)
        {
            if(a[i].Y-b[i].Y>.004) first++;
            if(b[i].Y-a[i].Y>.004) second++;
        }
        if(first<3 || second<3) throw new Exception("Mouse finger response missing "+first+" / "+second);
        skin.Update(1.2,m,k,0,0,0,0,1,0,0,0);
        var wheel=mesh.Positions.ToArray();
        skin.Update(1.3,m,k,0,0,0,0,0,0,0,0);
        if(wheel.SequenceEqual(mesh.Positions)) throw new Exception("Scroll motion missing.");
    }

    private static void CapturePanel(Window window,string path)
    {
        window.UpdateLayout();
        var body=(FrameworkElement)window.Content;
        var frame=new RenderTargetBitmap((int)(body.ActualWidth+body.Margin.Left+body.Margin.Right),(int)(body.ActualHeight+body.Margin.Top+body.Margin.Bottom),96,96,PixelFormats.Pbgra32);
        var bg=new DrawingVisual();
        using(var dc=bg.RenderOpen()) dc.DrawRectangle(window.Background,null,new Rect(0,0,frame.Width,frame.Height));
        frame.Render(bg);
        frame.Render(body);
        PetImage.Save(path,frame);
    }

    private void CheckStudio(string root,bool measure)
    {
        string crew=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"角色库","模型");
        if(!Directory.Exists(crew)) return;
        var files=Directory.GetFiles(crew,"*.skin.glb").Where(IsCrew).Take(3).ToArray();
        if(files.Length!=3) return;
        Directory.CreateDirectory(Models);
        foreach(string file in files) File.Copy(file,Path.Combine(Models,Path.GetFileName(file)));
        SelectCharacter(Path.GetFileName(files[0]));
        ToggleGuest(Path.GetFileName(files[1]));
        ToggleGuest(Path.GetFileName(files[2]));
        petWindow.UpdateLayout();
        if(input.Others.Count!=2 || !input.Others.All(v=>v.IsVisible && v.Rigged)) throw new Exception("伙伴启动失败");
        foreach(var view in input.Others)
        {
            view.UpdateLayout();
            view.UpdateScene(view.Seconds);
            if(!view.Accelerated) throw new Exception("多人同屏未启用 D3D11 "+view.GraphicsError);
            view.Desk.Key("K","K",true,view.Seconds);
        }
        if(measure)
        {
            var frame=new System.Windows.Threading.DispatcherFrame();
            var sample=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(125)};
            var proc=System.Diagnostics.Process.GetCurrentProcess();
            var start=proc.TotalProcessorTime;
            var watch=System.Diagnostics.Stopwatch.StartNew();
            long peak=0;
            int tick=0;
            sample.Tick+=delegate {
                foreach(var view in input.Others.Concat(new[]{canvas}))
                {
                    view.Desk.Key("K","K",tick%2==0,view.Seconds);
                    view.Desk.Move(tick%6<3?15:-15,1,view.Seconds);
                }
                proc.Refresh();
                peak=Math.Max(peak,proc.WorkingSet64);
                if(++tick==40) frame.Continue=false;
            };
            sample.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            sample.Stop();
            double percent=(proc.TotalProcessorTime-start).TotalSeconds/watch.Elapsed.TotalSeconds/Environment.ProcessorCount;
            File.WriteAllText(Path.Combine(root,"同屏占用.txt"),String.Format("三角色同屏模拟键鼠 {0:f1} 秒，整机 CPU {1:p2}，进程工作集最高 {2} MiB。",watch.Elapsed.TotalSeconds,percent,peak/1048576));
            proc.Dispose();
        }
        ChangeMode(3);
        if(!input.Others.All(v=>v.Mode==3 && !v.Desk.Held("K"))) throw new Exception("伙伴睡眠失败");
        ChangeMode(0);
        TogglePet();
        if(input.Others.Any(v=>v.IsVisible)) throw new Exception("伙伴隐藏失败");
        TogglePet();
        ShowPanel();
        panel.UpdateLayout();
        preview.UpdateScene(2);
        CapturePanel(panel,Path.Combine(root,"控制面板.png"));
        OpenChat();
        CapturePanel(chat,Path.Combine(root,"对话窗口.png"));
        if(!Recall("我叫什么名字？","我叫小可，喜欢猫。",RoleName()).Contains("小可")) throw new Exception("称呼识别失败");
        question.Text="测试";
        chat.Close();
        if(input.Paused || question.Text.Length!=0) throw new Exception("关闭对话失败");
        panel.Hide();
        SelectCharacter(Path.GetFileName(files[1]));
        if(input.Others.Count!=1) throw new Exception("重复角色没有收起");
        CloseGuests();
        if(input.Others.Count!=0) throw new Exception("伙伴未释放");
        SelectCharacter(ScholarRole);
        foreach(string file in files) File.Delete(Path.Combine(Models,Path.GetFileName(file)));
        using(var reader=new System.Speech.Synthesis.SpeechSynthesizer())
        {
            reader.SetOutputToNull();
            reader.Speak("你好。");
        }
        File.WriteAllText(Path.Combine(root,"陪伴验证.txt"),"三人同屏、隐藏恢复、睡眠、伙伴切换、对话关闭、系统语音合成（静音输出）通过。");
    }

    private static int SelfTest(string root, bool models)
    {
        string report = Path.Combine(root, "验证结果.txt");
        string scratch = Path.Combine(root, ".验证-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        DesktopPet pet = null;
        try
        {
            string source = Path.Combine(scratch, "测试角色.png");
            byte[] pixels = Enumerable.Repeat((byte)255, 96 * 96 * 4).ToArray();
            for (int y = 16; y < 80; y++)
                for (int x = 24; x < 72; x++)
                {
                    int index = (y * 96 + x) * 4;
                    pixels[index] = 80;
                    pixels[index + 1] = 144;
                    pixels[index + 2] = 211;
                }
            PetImage.Save(source, BitmapSource.Create(96, 96, 96, 96, PixelFormats.Bgra32, null, pixels, 384));
            pet = new DesktopPet(app, scratch, false);
            pet.Show();
            bool hasLuffy = File.Exists(LuffyMesh.FileName);
            if(pet.currentFile!=ScholarRole || !pet.canvas.Worker.Scholar || !pet.preview.Worker.Scholar || !pet.moods.IsEnabled)
                throw new Exception("The interactive human was not selected at startup.");
            pet.CheckStudio(root,models);
            VerifyHumanSwap(pet,root);
            VerifyIdle(pet.canvas,root,false);
            pet.SelectCharacter(PuppyRole);
            if (pet.currentFile != PuppyRole || !pet.canvas.Puppy || pet.canvas.Picture == null ||
                pet.canvas.Picture.PixelWidth != 252 || pet.canvas.Picture.PixelHeight != 300)
                throw new Exception("The dog was not selected for a new character library.");
            if (pet.input == null) throw new Exception("Native input registration did not run.");
            pet.Import(source, true);
            if (pet.canvas.Picture.PixelWidth != 48 || pet.canvas.Picture.PixelHeight != 64)
                throw new Exception("Background removal or crop failed.");
            pet.Import(source, false);
            if (pet.canvas.Picture.PixelWidth != 96 || pet.CharacterFiles().Count() != (hasLuffy ? 8 : 7))
                throw new Exception("Original image or duplicate import failed.");
            string second = pet.currentFile;
            if(pet.petWindow.Width!=DefaultPetWidth) throw new Exception("初始尺寸错误");
            pet.AdjustSize(380);
            pet.petWindow.Left=58;
            pet.petWindow.Top=64;
            pet.ToggleClickThrough();
            if(!pet.ClickThrough) throw new Exception("穿透未开启");
            pet.ToggleClickThrough();
            if(pet.ClickThrough) throw new Exception("穿透未关闭");
            pet.ChangeRate(0);
            pet.ToggleBubbles();
            pet.canvas.Desk.Key("H","H",true,10);
            if(pet.canvas.Bubbles.Count!=0 || !pet.canvas.Desk.Held("H")) throw new Exception("隐藏气泡仍需保留动作");
            pet.RemoveCharacter(second);
            if(pet.CharacterFiles().Contains(second) || !File.Exists(Path.Combine(pet.library,second)))
                throw new Exception("角色移除失败");
            pet.CloseWindows();
            pet=new DesktopPet(app,scratch,false);
            pet.Show();
            if(pet.CharacterFiles().Contains(second) || pet.petWindow.Width!=380 || !pet.restoreRole.IsEnabled)
                throw new Exception("移除列表或桌宠大小未恢复");
            if(pet.canvas.Quality!=0 || !pet.canvas.HideBubbles || !pet.preview.HideBubbles || Math.Abs(pet.petWindow.Left-58)>1 || Math.Abs(pet.petWindow.Top-64)>1)
                throw new Exception("位置或气泡状态未恢复");
            pet.ToggleBubbles();
            pet.ChangeRate(1);
            pet.SelectCharacter(second);
            if(!pet.CharacterFiles().Contains(second) || pet.restoreRole.IsEnabled)
                throw new Exception("无法恢复已移除的角色");
            pet.characters.SelectedItem=pet.characters.Items.Cast<ComboBoxItem>().First(item=>(string)item.Tag=="");
            if (pet.canvas.Picture != null || pet.canvas.Puppy) throw new Exception("Character picker failed.");
            pet.SelectCharacter(second);
            pet.moods.SelectedIndex = (int)Mood.Happy;
            if (pet.preview.Expression != Mood.Happy || pet.canvas.Expression != Mood.Happy)
                throw new Exception("Expression picker failed.");
            DesktopInput.Exercise(pet.canvas);
            VerifyRotation(pet.canvas);
            pet.TogglePet();
            if (pet.petWindow.IsVisible) throw new Exception("Hide failed.");
            pet.TogglePet();
            if (!pet.petWindow.IsVisible) throw new Exception("Show failed.");
            pet.CloseWindows();
            pet = new DesktopPet(app, scratch, false);
            if (pet.currentFile != second || pet.currentMood != Mood.Happy)
                throw new Exception("Role or expression was not restored.");
            pet.SelectCharacter("");
            pet.ShowPanel();
            VerifyRotation(pet.preview);
            pet.SelectCharacter(PuppyRole);
            pet.SelectMood(Mood.Neutral);
            pet.panel.UpdateLayout();
            var view = new PetCanvas();
            view.Measure(new Size(256,255));
            view.Arrange(new Rect(0,0,256,255));
            SavePreview(view, Path.Combine(root, "狗狗预览.png"), .10);
            view.RotateView(65, 9);
            SavePreview(view, Path.Combine(root, "狗狗侧面.png"), .12);
            view.ResetView();
            VerifyRotation(view);
            view.Desk.Key("L Ctrl", "L Ctrl", true, .30);
            view.Desk.Key("L Ctrl", "L Ctrl", true, .31);
            view.Desk.Key("C", "C", true, .33);
            view.Desk.Key("C", "C", false, .41);
            view.Desk.Buttons(4, .34);
            view.Desk.Buttons(8, .42);
            if (view.Bubbles.Count != 2 || !view.Bubbles.HasLabel("Ctrl + C"))
                throw new Exception("The shortcut should replace the standalone modifier bubble.");
            SavePreview(view, Path.Combine(root, "气泡预览.png"), .68);
            if (view.Bubbles.Count != 2 || view.Bubbles.BurstCount(.68) != 0 ||
                view.Desk.KeyLift("L Ctrl") <= 0 || view.Desk.KeyLift("C") <= 0)
                throw new Exception("Shortcut keys did not light up independently.");
            SavePreview(view, Path.Combine(root, "气泡炸开.png"), 1.67);
            if (view.Bubbles.BurstCount(1.67) != 2 || !view.Desk.Held("L Ctrl"))
                throw new Exception("Bubbles did not pop independently of the held key state.");
            view.UpdateScene(1.95);
            if (view.Bubbles.Count != 0)
                throw new Exception("Expired bubbles remained on screen.");
            view.Desk.Key("L Ctrl","L Ctrl",false,2);
            view.Desk.Scroll(120,2);
            view.Desk.Scroll(120,2.01);
            view.Desk.Scroll(-120,2.02);
            if(!view.Bubbles.HasLabel("滚轮 ↑ ×2") || !view.Bubbles.HasLabel("滚轮 ↓"))
                throw new Exception("滚轮方向或连滚计数错误");
            view.Bubbles.Clear();
            for (int i=0;i<3;i++)
            {
                view.Desk.Key("A","A",true,2.1+i*.1);
                view.Desk.Key("A","A",false,2.14+i*.1);
            }
            if (view.Bubbles.Count!=1 || !view.Bubbles.HasLabel("A ×3") ||
                InputBubbles.Opacity(.9)>=InputBubbles.Opacity(.35) || InputBubbles.Opacity(1.5)!=0)
                throw new Exception("Repeated keys or bubble fading failed.");
            for(int i=0;i<8;i++) view.Desk.Key("F"+i,"F"+i,true,2.4);
            if(view.Bubbles.Count!=5) throw new Exception("Bubble limit failed.");
            pet.SelectCharacter(WorkerRole);
            pet.panel.UpdateLayout();
            if (pet.generate.ActualWidth<150 || pet.status.TranslatePoint(new Point(0,pet.status.ActualHeight),pet.panel).Y>pet.panel.ActualHeight)
                throw new Exception("Control panel did not fit.");
            view.SetCharacter(null,false,null,true);
            view.Desk.Release(3);
            view.UpdateScene(3.6);
            view.Desk.Key("A","A",true,4);
            view.Desk.Move(43,-34,4);
            view.Desk.Buttons(1,4);
            for(int i=0;i<6;i++) view.UpdateScene(4+i*.02);
            if (view.Worker.Wrist.X<.88 || view.Worker.MouseWrist.X> -1.10 || view.Worker.Tap<.9)
                throw new Exception("Arm targets or contact timing failed.");
            var humanView = new PetCanvas();
            humanView.Measure(new Size(256,255));
            humanView.Arrange(new Rect(0,0,256,255));
            humanView.SetCharacter(null,false,null,false,true);
            humanView.UpdateScene(3.60);
            humanView.Desk.Key("A","A",true,4);
            humanView.Desk.Move(43,-34,4);
            humanView.Desk.Buttons(1,4);
            for(int i=0;i<6;i++) humanView.UpdateScene(4+i*.02);
            if (!humanView.Worker.Human || humanView.Worker.LeftPress<.9 || humanView.Worker.RightPress!=0 ||
                (humanView.Worker.MouseWrist-view.Worker.MouseWrist).Length>.005 ||
                (humanView.Worker.Wrist-view.Worker.Wrist).Length>.005)
                throw new Exception("The two skins diverged.");
            humanView.UpdateScene(4.12);
            if (!humanView.Desk.FingerOnKey("A",humanView.Worker.Tip(1)))
                throw new Exception("The finger did not reach A.");
            SavePreview(humanView,Path.Combine(root,"验证预览.png"),4.15);
            humanView.Desk.Buttons(2,4.16);
            humanView.Desk.Buttons(4,4.4);
            humanView.Desk.Move(-98,72,4.4);
            humanView.UpdateScene(4.43);
            if (humanView.Worker.LeftPress!=0 || humanView.Worker.RightPress<.9 ||
                !humanView.Desk.PalmOnMouse(humanView.Worker.MouseWrist))
                throw new Exception("Mouse grip lost on reversal.");
            pet.SelectCharacter(HumanRole);
            if(!pet.canvas.Worker.Human || !pet.preview.Worker.Human)
                throw new Exception("Human skin did not load.");
            VerifyRotation(humanView);
            view.SetSolo(true);
            if (!view.Solo || view.Bubbles.Count>0) throw new Exception("Solo mode failed");
            VerifyRotation(view);
            view.SetSolo(false);
            if(models)
            {
                var info=new ProcessStartInfo(PythonPath(0),"-B -X utf8 "+Quote(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"程序文件","VerifyMeshes.py"))+" "+Quote(scratch))
                    { WorkingDirectory=root, UseShellExecute=false,CreateNoWindow=true };
                using (var test=Process.Start(info))
                {
                    test.WaitForExit();
                    if(test.ExitCode!=0) throw new Exception("VRM or 3-view fixture failed.");
                }
                view.SetCharacter(null,false,LuffyMesh.Load(Path.Combine(scratch,"inferred.glb")));
                if(!view.Rigged || view.Worker==null || view.Worker.Shape.Children.Count!=1)
                    throw new Exception("Imported skin is missing or still draws the robot.");
                view.SetCharacter(null,false,LuffyMesh.Load(Path.Combine(scratch,"rig.glb")));
                if(!view.Rigged || !view.Skin.HasFingers) throw new Exception("Skin binding missing");
                VerifyFingerMotion(view.Skin);
                view.UpdateScene(5);
                var rest=((System.Windows.Media.Media3D.MeshGeometry3D)view.Skin.Shape.Geometry).Positions.ToArray();
                view.Desk.Key("K","K",true,5.05);
                view.Desk.Move(-55,40,5.06);
                view.UpdateScene(5.16);
                if(rest.SequenceEqual(((System.Windows.Media.Media3D.MeshGeometry3D)view.Skin.Shape.Geometry).Positions)) throw new Exception("Skinning did not change the mesh.");
                Directory.CreateDirectory(pet.Models);
                string dog=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"程序文件","狗狗原图.jpg");
                TestSkinDrop(pet,dog);
                string skinFile=pet.currentFile;
                string skinPath=Path.Combine(pet.Models,skinFile);
                if (!pet.status.Text.StartsWith("GPU") || !skinFile.EndsWith(SkinKey(dog,false)))
                    throw new Exception("Photo skin did not run on GPU. "+pet.status.Text);
                var originalStamp=File.GetLastWriteTimeUtc(skinPath);
                File.Move(Path.Combine(scratch,"arms.skin.glb"),Path.Combine(pet.Models,"arms.skin.glb"));
                pet.SelectCharacter(skinFile);
                if(!pet.canvas.IsPhotoSkin || !pet.preview.IsPhotoSkin || pet.canvas.Worker==null ||
                    !pet.canvas.Rigged || !pet.canvas.Skin.Animal || !pet.canvas.Skin.HasLegs || pet.generationMode.SelectedIndex!=0)
                    throw new Exception("狗狗照片没有自动生成四肢和前爪。");
                var skinView=new PetCanvas();
                skinView.Measure(new Size(256,255));
                skinView.Arrange(new Rect(0,0,256,255));
                skinView.SetCharacter(null,false,LuffyMesh.Load(skinPath),false,false,true);
                skinView.SetSolo(true);
                SavePreview(skinView,Path.Combine(root,"原图换肤预览.png"),0);
                byte[] originalFront=RenderUpper(skinView);
                skinView.SetSolo(false);
                skinView.UpdateScene(0);
                skinView.Desk.Move(68,-32,.10);
                skinView.Desk.Key("K","K",true,.1);
                skinView.UpdateScene(.19);
                if (originalFront.SequenceEqual(RenderUpper(skinView))) throw new Exception("Photo motion missing.");
                CheckAnimal(skinPath,root,false);
                skinView.SetSolo(true);
                skinView.UpdateScene(.2);
                if (!originalFront.SequenceEqual(RenderUpper(skinView))) throw new Exception("Original view changed.");
                VerifyRotation(skinView);
                pet.SelectCharacter("arms.skin.glb");
                if(!pet.canvas.Rigged || !pet.canvas.IsPhotoSkin || pet.canvas.Worker.Shape.Children.Count!=1)
                    throw new Exception("Full body skin not bound to the shared rig.");
                pet.SetSolo(true);
                pet.SetSolo(false);
                pet.generationMode.SelectedIndex=7;
                TestSkinDrop(pet,dog);
                pet.generationMode.SelectedIndex=0;
                if(pet.currentFile!=skinFile || Directory.GetFiles(pet.Models,"*.skin.glb").Length!=2 ||
                    File.GetLastWriteTimeUtc(skinPath)!=originalStamp)
                    throw new Exception("Repeated photo was not reused.");
                pet.keepBackground.IsChecked=true;
                TestSkinDrop(pet,dog);
                if(!pet.currentFile.EndsWith(SkinKey(dog,true)) || pet.canvas.Rigged)
                    throw new Exception("Original background was not preserved.");
                pet.SelectCharacter(skinFile);
                pet.CloseWindows();
                pet=new DesktopPet(app,scratch,false);
                if(pet.currentFile!=skinFile || !pet.canvas.IsPhotoSkin || !pet.preview.IsPhotoSkin)
                    throw new Exception("Last photo skin was not restored.");
                pet.SelectCharacter(ScholarRole);
                var activeRig=pet.canvas.Worker;
                string armPhoto=Path.Combine(scratch,"bent.png");
                TestSkinDrop(pet,armPhoto);
                if(!pet.canvas.Rigged || !pet.preview.Rigged || pet.canvas.Worker!=activeRig ||
                   !(pet.status.Text.StartsWith("GPU") || pet.status.Text.StartsWith("混元 3D（GPU")))
                    throw new Exception("Automatic image rig failed. "+pet.status.Text);
                string bound=Path.Combine(pet.Models,pet.currentFile);
                // Simulate a pre-upgrade cache and make sure a repeat import repairs it.
                File.Copy(skinPath,bound,true);
                File.SetLastWriteTimeUtc(bound,new DateTime(2020,1,1));
                TestSkinDrop(pet,armPhoto);
                if(!pet.canvas.Rigged || Path.Combine(pet.Models,pet.currentFile)!=bound)
                    throw new Exception("Old skin was not upgraded in place.");
                var fitted=LuffyMesh.Load(bound);
                var original=((System.Windows.Media.Media3D.MeshGeometry3D)((System.Windows.Media.Media3D.GeometryModel3D)fitted).Geometry).Positions;
                // Photo meshes are unit height. Fitted avatars use desk units with the crown at Y=0.
                if(pet.canvas.Skin.FittedHuman)
                {
                    double minY=original.Min(p=>p.Y),height=original.Max(p=>p.Y)-minY;
                    original=new Point3DCollection(original.Select(p=>new Point3D(p.X/height,(p.Y-minY)/height-.5,p.Z/height)));
                }
                skinView.SetSolo(false);
                skinView.SetCharacter(null,false,fitted,false,false,true);
                if(!skinView.Skin.HasLegs || skinView.Skin.Motion==null || !skinView.Skin.HasFace || !skinView.CanExpress)
                    throw new Exception("Missing face or leg controls.");
                VerifyFingerMotion(skinView.Skin);
                skinView.UpdateScene(6);
                var surface=(System.Windows.Media.Media3D.MeshGeometry3D)skinView.Skin.Shape.Geometry;
                var before=surface.Positions.ToArray();
                skinView.Desk.Key("A","A",true,6.05);
                skinView.Desk.Move(-70,35,6.06);
                skinView.UpdateScene(6.15);
                int right=0,left=0,headMoves=0,knees=0;
                for(int i=0;i<before.Length;i++)
                {
                    if((surface.Positions[i]-before[i]).Length<.003) continue;
                    if(original[i].Y>.38) headMoves++;
                    if(original[i].Y<-.47) throw new Exception("Foot slid on ground.");
                    if(original[i].Y<-.18 && original[i].Y>-.34) knees++;
                    if(Math.Abs(original[i].X)<.035)
                    {
                        // A fitted avatar leans and turns its head. Its centre line must never
                        // inherit wrist or elbow weights even while the whole chest moves.
                        if(skinView.Skin.FittedHuman ? skinView.Skin.ArmInfluences(i) :
                            (surface.Positions[i]-before[i]).Length>.14)
                            throw new Exception("Arm motion pulled torso.");
                    }
                    if(original[i].X<-.22) right++;
                    if(original[i].X>.22) left++;
                }
                if(headMoves<30 || knees<30) throw new Exception("Head or knee motion missing "+headMoves+" / "+knees);
                if(right<30 || left<30) throw new Exception("Imported wrists did not move.");
                SavePreview(skinView,Path.Combine(root,"通用骨架验证.png"),6.16);
                string touch=Path.Combine(scratch,"touching.png");
                string cropped=Path.Combine(scratch,"cropped.png");
                ConvertModel("pose_preview",new[]{touch},cropped);
                bool editorOpened=false;
                app.Dispatcher.BeginInvoke(new Action(delegate {
                    var dialog=app.Windows.Cast<Window>().FirstOrDefault(win=>win.Title=="校准双臂");
                    if(dialog==null) return;
                    var fields=(StackPanel)dialog.Content;
                    editorOpened=((TextBlock)fields.Children[0]).Text.StartsWith("1 / 6");
                    dialog.Close();
                }));
                if(pet.MarkArms(cropped)!=null || !editorOpened) throw new Exception("Manual editor did not cancel.");
                string marks=Path.Combine(scratch,"joints.txt");
                var values=new List<Point>();
                foreach(Point pt in new[]{new Point(38,111),new Point(27,178),new Point(27,248),
                    new Point(148,111),new Point(159,178),new Point(159,248)})
                    values.Add(new Point(pt.X/187,pt.Y/486));
                File.WriteAllLines(marks,Coordinates(values),new System.Text.UTF8Encoding(false));
                string calibrated=Path.Combine(scratch,"calibrated.glb");
                ConvertModel("manual",new[]{cropped,marks},calibrated);
                skinView.SetCharacter(null,false,LuffyMesh.Load(calibrated),false,false,true);
                if(!skinView.Rigged || !skinView.Skin.HasLegs) throw new Exception("Manual calibration failed.");
                skinView.Desk.Key("L","L",true,7);
                SavePreview(skinView,Path.Combine(root,"贴身手臂验证.png"),7.12);
                VerifyIdle(skinView,root,true);
                var waist=LuffyMesh.Load(Path.Combine(scratch,"waist.glb"));
                skinView.SetCharacter(null,false,waist,false,false,true);
                if(!skinView.Skin.Layered || !skinView.CanExpress) throw new Exception("Layered photo rig missing.");
                var layer=(System.Windows.Media.Media3D.MeshGeometry3D)skinView.Skin.Shape.Geometry;
                var firstWrist=skinView.Worker.MouseWrist;
                var secondWrist=skinView.Worker.Wrist;
                skinView.Skin.Update(84,firstWrist,secondWrist,0,0,0,0,0,0,0,0);
                var neutralFace=layer.Positions.ToArray();
                skinView.Skin.Update(84.04,firstWrist,secondWrist,0,0,0,0,0,0,0,0,Mood.Happy);
                int changed=0;
                for(int j=0;j<neutralFace.Length;j++)
                    if(neutralFace[j].Y>.36 && (neutralFace[j]-layer.Positions[j]).Length>.002) changed++;
                if(changed<3) throw new Exception("Photo smile is missing.");
                skinView.Expression=Mood.Happy;
                skinView.Desk.Key("G","G",true,84.05);
                SavePreview(skinView,Path.Combine(root,"前臂分层验证.png"),84.17);
                VerifyRotation(skinView);
                var sanji=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"角色库","图片","海贼王全身图","山治.jpg");
                if(File.Exists(sanji))
                {
                    string generated=Path.Combine(scratch,"raised.glb");
                    ConvertModel("skin",new[]{sanji},generated);
                    skinView.SetCharacter(null,false,LuffyMesh.Load(generated),false,false,true);
                    if(!skinView.Rigged || !skinView.Skin.Layered) throw new Exception("抬臂照片绑骨失败");
                    skinView.Desk.Key("R","R",true,88);
                    SavePreview(skinView,Path.Combine(root,"抬臂单图验证.png"),88.13);
                    var rgb=RenderUpper(skinView);
                    if(rgb.Where((v,i)=>i%4!=3 && v>60).Count()<300)
                        throw new Exception("单图材质丢失");
                }
                using(var bot=ChatProcess())
                {
                    var sentence=Ask(bot,"{\"role\":\"伙伴\",\"style\":\"友好\",\"input\":\"请问你好怎么用英语说？\"}");
                    if(!sentence.Any(Char.IsLetter)) throw new Exception("本地对话返回空文本");
                    File.WriteAllText(Path.Combine(root,"离线对话验证.txt"),sentence);
                }
                SaveSampleFrames(root,fitted);
                string testGlb=Path.Combine(scratch,"test.glb");
                string device=ConvertModel("single",new[]{Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"角色库","模型","路飞参考图","front.jpg")},testGlb);
                if(device!="GPU") throw new Exception("GPU model check ran on "+device);
                view.SetCharacter(null,false,LuffyMesh.Load(testGlb));
                view.SetSolo(true);
                SavePreview(view,Path.Combine(root,"单图预览.png"),5);
                VerifyRotation(view);
            }
            if (hasLuffy)
            {
                pet.SelectCharacter(LuffyRole);
                var luffyView = new PetCanvas();
                luffyView.Measure(new Size(256,255));
                luffyView.Arrange(new Rect(0,0,256,255));
                luffyView.SetCharacter(null, false, pet.luffy);
                SavePreview(luffyView, Path.Combine(root, "路飞正面预览.png"), 2);
                byte[] front = RenderUpper(luffyView);
                luffyView.RotateView(106, 0);
                SavePreview(luffyView, Path.Combine(root, "路飞侧面预览.png"), 2);
                byte[] side = RenderUpper(luffyView);
                luffyView.RotateView(106, 0);
                SavePreview(luffyView, Path.Combine(root, "路飞背面预览.png"), 2);
                byte[] rear = RenderUpper(luffyView);
                if (luffyView.ViewYaw < 170 || !luffyView.HasMesh || rear.SequenceEqual(front) ||
                    rear.SequenceEqual(side) || !rear.Where((value,index) => index%4==3).Any(alpha => alpha>200))
                    throw new Exception("Could not inspect Luffy from behind.");
                luffyView.RotateView(212, 0);
                if (Math.Abs(luffyView.ViewYaw) > 1) throw new Exception("The full turn did not wrap.");
                luffyView.ResetView();
                VerifyRotation(luffyView);
                DesktopInput.Exercise(luffyView);
                pet.CloseWindows();
                pet = new DesktopPet(app, scratch, false);
                if (pet.currentFile != LuffyRole || !pet.canvas.HasMesh)
                    throw new Exception("The 3D role selection was not restored.");
            }
            File.WriteAllText(report, (models ? "直臂、弯肘、贴腰分离、腹前手臂分层、表情控制、遮挡保护、六点校准、独立手指权重及滚轮响应、头部跟随、膝关节运动和脚底固定、旧缓存升级通过。整图换肤、保留背景、缓存复用、键鼠互动、原姿势还原、双皮肤切换与重启恢复通过。GPU 单图生成、三视图网格、无骨骼人形 GLB 自动绑定、VRM 测试骨骼加载与变形通过。" : "") +
                "窗口位置恢复、穿透切换、气泡开关、默认尺寸、滚轮尺寸存储、角色移除与重启恢复、原图保留、待机伸展、打哈欠、输入中断与长按保护、青屿默认启动、青屿与小岚原位换肤、双手打字、鼠标优先、心情切换、小岚和霁蓝共用动作、指尖触键、鼠标反向移动和左右指分离通过。双臂跟随、滚轮、连击合并、渐隐、气泡上限及单独检视通过。" + (hasLuffy ? "五档路飞 GLB 加载、360° 旋转、键鼠模拟和角色恢复通过。" : "未检测到路飞模型，跳过模型测试。") +
                "狗狗前侧渲染与 ±20° 检视、组合键气泡与单键响应、鼠标移动和双键反馈、气泡淡出与清理、Windows Raw Input 注册、图片导入、角色和表情设置恢复通过。");
            return 0;
        }
        catch (Exception error) { File.WriteAllText(report, error.ToString()); return 1; }
        finally
        {
            if (pet != null) pet.CloseWindows();
            string modelsPath=Path.Combine(scratch,"模型");
            if(Directory.Exists(modelsPath))
            {
                foreach(string skin in Directory.GetFiles(modelsPath,"*.skin.glb")) File.Delete(skin);
                Directory.Delete(modelsPath);
            }
            string images = Path.Combine(scratch, "图片");
            if (Directory.Exists(images))
            {
                foreach (string file in Directory.GetFiles(images)) File.Delete(file);
                Directory.Delete(images);
            }
            foreach (string file in Directory.GetFiles(scratch)) File.Delete(file);
            Directory.Delete(scratch);
        }
    }

    private static void SaveSampleFrames(string root,System.Windows.Media.Media3D.Model3D fitted=null)
    {
        var sequence = new GifBitmapEncoder();
        var view = new PetCanvas();
        view.Measure(new Size(256, 255));
        view.Arrange(new Rect(0, 0, 256, 255));
        if(fitted==null) view.SetCharacter(null,false,null,false,false,false,true);
        else view.SetCharacter(null,false,fitted,false,false,true);
        for (int frame = 0; frame < 238; frame++)
        {
            double time = frame / 20.0;
            if(fitted==null && frame==46) view.SetCharacter(null,false,null,false,true);
            if(fitted==null && frame==62) view.Expression=Mood.Happy;
            if(frame>=65 && frame<77) view.RotateView(2.1,-.3);
            if(frame<100) view.Desk.DemoFrame(frame,time);
            // Skip inactive seconds in the sample while keeping gestures at their normal speed.
            if(frame>=100)
            {
                view.Expression=Mood.Neutral;
                time=frame<174 ? 22.25+(frame-100)*.05 : 37.25+(frame-174)*.05;
            }
            view.UpdateLayout();
            view.UpdateScene(time);
            var raster=new RenderTargetBitmap(512,510,192,192,PixelFormats.Pbgra32);
            var bg=new DrawingVisual();
            using(var dc=bg.RenderOpen())
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(32,56,85),Color.FromRgb(12,22,40),70),
                    null,new Rect(0,0,256,255));
            raster.Render(bg);
            raster.Render(view);
            sequence.Frames.Add(BitmapFrame.Create(raster));
        }
        WriteAnimation(sequence,Path.Combine(root,fitted==null?"桌宠无桌版动态样片.gif":"通用骨架动作.gif"));
    }

    private static void WriteAnimation(GifBitmapEncoder sequence,string output,int fps=20)
    {
        using(var stream=new MemoryStream())
        {
            sequence.Save(stream);
            byte[] gif=stream.ToArray();
            int afterTable=13+((gif[10]&128)==0?0:3*(2<<(gif[10]&7)));
            // WIC emits zero frame delays even when BitmapMetadata specifies a delay.
            int delayCount=0;
            for(int i=afterTable;i+8<gif.Length;i++)
            {
                if(gif[i]==33 && gif[i+1]==249 && gif[i+2]==4 && gif[i+7]==0 && gif[i+8]==44)
                {
                    gif[i+4]=(byte)(100*(delayCount+1)/fps-100*delayCount/fps);
                    gif[i+5]=0;
                    delayCount++;
                }
            }
            if(delayCount!=sequence.Frames.Count) throw new InvalidDataException("输出帧时间无效。");
            using(var writer=new BinaryWriter(File.Create(output)))
            {
                writer.Write(gif,0,afterTable);
                writer.Write(new byte[]{33,255,11});
                writer.Write(System.Text.Encoding.ASCII.GetBytes("NETSCAPE2.0"));
                writer.Write(new byte[]{3,1,0,0,0});
                writer.Write(gif,afterTable,gif.Length-afterTable);
            }
        }
    }

    private static void SavePreview(PetCanvas view, string path, double seconds)
    {
        view.UpdateLayout();
        view.UpdateScene(seconds);
        var preview = new RenderTargetBitmap(512, 510, 192, 192, PixelFormats.Pbgra32);
        preview.Render(view);
        PetImage.Save(path, preview);
    }

    private static void VerifyRotation(PetCanvas view)
    {
        view.UpdateLayout();
        view.UpdateScene(view.Seconds);
        byte[] front = RenderUpper(view);
        view.RotateView(118, 13);
        view.UpdateScene(view.Seconds);
        byte[] turned = RenderUpper(view);
        bool frontVisible = front.Where((value, index) => index % 4 == 3).Any(alpha => alpha > 200);
        bool sideVisible = turned.Where((value, index) => index % 4 == 3).Any(alpha => alpha > 200);
        if (view.ViewYaw < (view.Puppy ? 20 : 90) || !frontVisible || !sideVisible || front.SequenceEqual(turned))
            throw new Exception("3D viewport failed. Size " + view.ActualWidth + "x" + view.ActualHeight + ", dog: " + view.Puppy + ", image: " + (view.Picture != null) +
                ", front visible: " + frontVisible + ", side visible: " + sideVisible + ".");
        view.ResetView();
        if (view.ViewYaw != 0) throw new Exception("View reset failed.");
    }

    private static byte[] RenderUpper(PetCanvas view)
    {
        view.UpdateLayout();
        // Render the actual viewport at a constant test resolution regardless of zoom.
        var bitmap=new RenderTargetBitmap(256,255,96*256/view.ActualWidth,96*255/view.ActualHeight,PixelFormats.Pbgra32);
        bitmap.Render(VisualTreeHelper.GetChild(view,0) as Visual);
        byte[] pixels = new byte[256 * 112 * 4];
        bitmap.CopyPixels(new Int32Rect(0, 18, 256, 112), pixels, 256 * 4, 0);
        return pixels;
    }
}
