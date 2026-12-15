using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Windows.Media.Media3D;

internal sealed partial class DesktopPet
{
    private readonly ComboBox generationMode = new ComboBox();
    private Button generate;
    private readonly CheckBox keepBackground = new CheckBox();
    private const string SkinSuffix=".skin.glb";
    private static bool IsSkin(string file) { return file.EndsWith(SkinSuffix,StringComparison.OrdinalIgnoreCase); }
    private bool busy;
    private string Models { get { return Path.Combine(store,"模型"); } }

    private void AddGenerator(StackPanel controls)
    {
        controls.Children.Add(Label("添加角色",13,Ink));
        generationMode.ItemsSource=new[] {"原图皮肤 · 整体换肤","单图 AI · 静态检视","混元 3D · 人形站姿",
            "三视图 · 正面、右侧、背面","导入 3D · GLB 或 VRM","照片浮雕 · 快速导入","原图皮肤 · 手动校准双臂","猫狗正面照 · 前爪互动"};
        generationMode.SelectedIndex=0;
        generationMode.MinHeight=34;
        generationMode.Padding=new Thickness(7,5,7,5);
        generationMode.Margin=new Thickness(0,6,0,8);
        generate=MakeButton("＋ 添加图片角色…", ChooseSource,true);
        controls.Children.Add(generationMode);
        controls.Children.Add(generate);
        keepBackground.Content="保留背景（不抠图）";
        keepBackground.Foreground=Muted;
        keepBackground.Margin=new Thickness(0,8,0,2);
        controls.Children.Add(keepBackground);
        removeBackground.Content="尝试去掉纯色背景";
        removeBackground.IsChecked=true;
        removeBackground.Margin=new Thickness(0,8,0,2);
        removeBackground.Visibility=Visibility.Collapsed;
        controls.Children.Add(removeBackground);
        var note=Label("自动识别人形和猫狗。建议用单人全身照或猫狗正面照。",12,Muted);
        generationMode.SelectionChanged+=delegate {
            int mode=generationMode.SelectedIndex;
            removeBackground.Visibility=mode==5 ? Visibility.Visible : Visibility.Collapsed;
            keepBackground.Visibility=mode==0 ? Visibility.Visible : Visibility.Collapsed;
            generate.Content=mode==7?"选择猫狗正面照…":mode==6?"选图并标记六个关节…":mode==0?"＋ 添加图片角色…":mode==4?"选择本地模型":mode==5?"导入照片":mode==3?"依次选择三张图片":"选择图片生成 3D";
            note.Text=mode==2 ? "单人正面，双膝入镜。用本机 GPU 重建并绑定，条件不足时回退到普通换肤。" : mode==7 ? "需看清双眼和鼻子。保留脸部纹理，身体、四肢与尾巴由程序估算。" : mode==6 ? "依次点选两侧肩、肘、腕。成功后更新同一张图的皮肤。" : mode==0 ? "单人全身照自动尝试混元 3D。猫狗请使用正面照。" :
                      mode==4 ? "请使用内嵌纹理的 GLB 或 VRM。" : "图片仅在本机处理。建议用全身照，手臂与身体分开。";
        };
        note.Margin=new Thickness(0,9,0,15);
        controls.Children.Add(note);
    }

    private void ChooseSource()
    {
        int mode=generationMode.SelectedIndex;
        if(busy) return;
        string[] files=new string[mode==3 ? 3 : 1];
        for(int i=0;i<files.Length;i++)
        {
            var dialog=new Microsoft.Win32.OpenFileDialog {
                Title=mode==0 ? "选择要用作整套皮肤的图片" : mode==3 ? new[]{"1/3 选择正面照","2/3 从角色右手侧拍摄，面朝画面右边","3/3 选择背面照"}[i] :
                    mode==4 ? "选择内嵌纹理的 GLB / VRM" : "选择角色图片",
                Filter=mode==4 ? "三维模型|*.glb;*.vrm" : mode==5 ? "图片|*.png;*.jpg;*.jpeg;*.bmp" : "图片|*.png;*.jpg;*.jpeg;*.bmp;*.webp",
                CheckFileExists=true };
            if(dialog.ShowDialog(panel)!=true) return;
            files[i]=dialog.FileName;
        }
        HandleSources(files);
    }

    private void HandleSources(string[] files)
    {
        if(files.Length==0 || busy) return;
        string ext=Path.GetExtension(files[0]).ToLowerInvariant();
        if (ext==".glb" || ext==".vrm") generationMode.SelectedIndex=4;
        else if (files.Length==3) generationMode.SelectedIndex=3;
        else if (generationMode.SelectedIndex==4) generationMode.SelectedIndex=0;
        int mode=generationMode.SelectedIndex;
        if(files.Length!=(mode==3?3:1))
        {
            status.Text=mode==3?"请按正面、角色右侧、背面顺序选图。":"每次请选择一个文件。";
            return;
        }
        if(mode==5) TryAction(delegate { Import(files[0],removeBackground.IsChecked==true); });
        else GenerateAsync(new[]{keepBackground.IsChecked==true?"skin_raw":"skin","single","portrait","views","model","","manual","animal"}[mode],files);
    }

    private static string Quote(string file)
    {
        if(file.Contains("\"")) throw new IOException("文件路径无效。");
        return "\""+Path.GetFullPath(file)+"\"";
    }

    internal static string ConvertModel(string mode, string[] files,string output)
    {
        string root=AppDomain.CurrentDomain.BaseDirectory;
        string python=PythonPath(0);
        var info=new ProcessStartInfo(python,"-B -X utf8 "+Quote(Path.Combine(root,"程序文件","PhotoMesh.py"))+" "+
            mode+" "+Quote(output)+" "+string.Join(" ",files.Select(Quote))) {
            WorkingDirectory=root, UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,
            RedirectStandardOutput=true, StandardErrorEncoding=Encoding.UTF8,StandardOutputEncoding=Encoding.UTF8 };
        info.EnvironmentVariables["PYTHONDONTWRITEBYTECODE"]="1";
        info.EnvironmentVariables["TEMP"]=Path.GetDirectoryName(output);
        info.EnvironmentVariables["TMP"]=Path.GetDirectoryName(output);
        using (Process process=Process.Start(info))
        {
            var errors=process.StandardError.ReadToEndAsync();
            string log=process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if(process.ExitCode!=0 || !File.Exists(output))
                throw new IOException("创建失败。"+errors.Result.Trim().Split('\n').Last());
            string device=log.Contains("Hunyuan surface:") ?
                (log.Contains("Hunyuan surface: head shirt") ? "混元 3D（GPU）" : "混元 3D（GPU，局部）") :
                log.Contains("Fitted human") ? "已回退到本地人形拟合" : log.Contains("Silhouette depth fallback") ? "轮廓估深" : log.Contains("Peak CUDA MiB") ? "GPU" :
                log.Contains("Device: CPU") ? "CPU" : "本地";
            if(mode=="portrait" && !log.Contains("Fitted human")) device="普通换肤（"+device+"）";
            if(log.Contains("Pose: partial")) return device+" · 未定位肩胯，请用单人全身图";
            if(log.Contains("Pose: wrists")) return device+" · 肘或手腕不清晰";
            if(log.Contains("Pose: overlap")) return device+" · 双臂遮挡或姿势过斜";
            return device;
        }
    }

    private static string PythonPath(int index)
    {
        string config=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"程序文件","python.local.txt");
        string[] paths=File.Exists(config)?File.ReadAllLines(config):new string[0];
        if(index>=paths.Length || !Path.IsPathRooted(paths[index]) || !File.Exists(paths[index]))
            throw new IOException("请在程序文件/python.local.txt 第 "+(index+1)+" 行填写 Python 解释器的完整路径。");
        return paths[index];
    }

    private string SkinStatus()
    {
        if(canvas.Rigged)
        {
            if(canvas.Skin.Player!=null) return "多视动捕 · 试按 A、L 和鼠标左右键。选择散步陪伴，停手几秒后会走动。";
            if(canvas.Skin.Animal) return "双前爪跟随键鼠。脸部来自照片，身体和尾巴为估算。";
            if(canvas.Skin.Motion!=null && !canvas.Skin.Motion.Custom) return "停在头部可挥手，来回轻扫可摸头。空闲一会儿会做专属动作。";
            string face=canvas.Skin.HasFace?" · 表情联动":"";
            string hand=canvas.Skin.HasFingers?" · 分指按压":" · 手掌按压";
            if(canvas.Skin.FittedHuman) return "已还原站姿，可散步"+hand+face+"。手脚和背面为估算。";
            return (canvas.Skin.Layered?"双臂分层，遮挡处已估算":"双臂跟随键鼠")+hand+face+"。";
        }
        return
              currentFile.Contains(" · 原片-") ? "保留背景时仅整体互动。取消勾选后重新导入可尝试绑骨。" :
              "仅整体互动。可选「手动校准双臂」，用同一张图标记六个关节。";
    }

    private static string SkinKey(string path,bool raw)
    {
        using(var input=File.OpenRead(path))
        using(var digest=SHA256.Create())
        {
            if(input.Length>50*1024*1024) throw new IOException("图片须小于 50 MB。");
            return (raw?"原片":"主体")+"-"+BitConverter.ToString(digest.ComputeHash(input),0,8).Replace("-","")+SkinSuffix;
        }
    }

    private static string CachedSkin(string folder,string key,bool manual)
    {
        return Directory.GetFiles(folder,"*"+SkinSuffix).Select(Path.GetFileName)
            .Where(n=>n.EndsWith(" · "+key,StringComparison.OrdinalIgnoreCase) && (!manual || (!IsCrew(n) && !n.Contains(" · 前爪互动 · "))))
            .OrderByDescending(IsCrew).ThenByDescending(n=>n.Contains(" · 前爪互动 · ")).FirstOrDefault();
    }

    private async void GenerateAsync(string mode,string[] files)
    {
        if(busy) return;
        string tmp=Path.Combine(Models,Guid.NewGuid().ToString("N")+".tmp");
        bool manual=mode=="manual";
        bool photo=mode=="skin" || mode=="skin_raw" || manual || mode=="animal" || mode=="portrait";
        bool upgrade=false;
        string startRole=currentFile;
        busy=true;
        generate.IsEnabled=generationMode.IsEnabled=keepBackground.IsEnabled=false;
        status.Text=mode=="portrait" || mode=="skin" ? "正在识别姿态，适合的人形会在本机分两次重建。可继续使用桌宠…":photo?"正在本机制作原图皮肤，完成后可直接切换…":mode=="model"?"正在读取网格和骨骼…":"正在本地抠图并重建网格，可继续使用桌宠…";
        try
        {
            Directory.CreateDirectory(Models);
            string name=Path.GetFileNameWithoutExtension(files[0]).Trim(' ','.');
            if(name.Length==0) name="新模型";
            if(name.Length>68) name=name.Substring(0,68);
            string file=name+".glb";
            if(photo)
            {
                string key=await Task.Run(()=>SkinKey(files[0],mode=="skin_raw"));
                if(closing) return;
                string cached=mode=="animal" ?
                    Directory.GetFiles(Models,"* · 前爪互动 · "+key).Select(Path.GetFileName).FirstOrDefault() :
                    CachedSkin(Models,key,manual);
                // Re-importing an older cutout upgrades its cached mesh in place.
                upgrade=cached!=null && !IsCrew(cached) && !cached.Contains(" · 前爪互动 · ") && (manual || mode=="portrait" || mode=="skin" &&
                    File.GetLastWriteTimeUtc(Path.Combine(Models,cached)) <
                    new[]{"PoseRig.py","LayeredArms.py","AnimalRig.py","FittedHuman.py","NeuralSurface.py","HunyuanInference.py","PhotoMesh.py"}.Max(script=>File.GetLastWriteTimeUtc(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"程序文件",script))));
                if(cached!=null && !upgrade)
                {
                    SelectCharacter(cached);
                    if(!petWindow.IsVisible) TogglePet();
                    return;
                }
                file=cached??(name+(mode=="animal"?" · 前爪互动":"")+" · "+key);
                if(manual)
                {
                    await Task.Run(()=>ConvertModel("pose_preview",files,tmp+".png"));
                    if(closing) return;
                    string[] marks=MarkArms(tmp+".png");
                    if(marks==null) { status.Text="已取消校准，原皮肤保留。"; return; }
                    File.WriteAllLines(tmp+".txt",marks,new UTF8Encoding(false));
                    files=new[]{tmp+".png",tmp+".txt"};
                    status.Text="正在按标记的位置绑定双臂…";
                }
            }
            else
                for(int i=2; File.Exists(Path.Combine(Models,file)); i++) file=name+" "+i+".glb";
            string device=await Task.Run(()=>ConvertModel(mode,files,tmp));
            if(closing) return;
            Model3D mesh=LuffyMesh.Load(tmp);
            if(upgrade && mode=="portrait" && !device.StartsWith("混元 3D"))
            {
                status.Text="混元重建未通过检查，保留已有角色。请检查显存或改用清晰的单人全身照。";
                return;
            }
            if(!upgrade && mode=="skin" && LuffyMesh.AnimalModel(mesh))
                file=name+" · 前爪互动"+file.Substring(name.Length);
            if(upgrade) File.Replace(tmp,Path.Combine(Models,file),null);
            else File.Move(tmp,Path.Combine(Models,file));
            if(currentFile!=startRole)
            {
                RefreshChoices();
                status.Text="已存入角色库，保留当前选择。";
                return;
            }
            SetCharacter(file,null,mesh);
            SaveSelection();
            if(!petWindow.IsVisible) TogglePet();
            if(photo || (canvas.Rigged && canvas.Skin.FittedHuman)) status.Text=device+" · "+(device.Contains(" · ")?"仅整体互动，可手动校准双臂。":SkinStatus());
            else status.Text=device+" · "+(canvas.Rigged ? "已绑定双臂，支持键鼠跟随。" : "生成了静态模型。要操作键鼠，请用「原图皮肤」导入正面人形图。");
        }
        catch(Exception error) {status.Text=error.Message;}
        finally
        {
            busy=false;
            generate.IsEnabled=generationMode.IsEnabled=keepBackground.IsEnabled=true;
            if(File.Exists(tmp)) File.Delete(tmp);
            if(manual) { File.Delete(tmp+".png"); File.Delete(tmp+".txt"); }
        }
    }
}
