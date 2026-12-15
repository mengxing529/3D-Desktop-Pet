using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Speech.Synthesis;
using System.Speech.Recognition;
using System.Web.Script.Serialization;
using Forms=System.Windows.Forms;

internal sealed partial class DesktopPet
{
    private readonly ComboBox activity=new ComboBox(), quality=new ComboBox();
    private readonly DispatcherTimer companionTimer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(5) };
    private double home=double.NaN, route, lastBreak, lastGreeting=-80;
    private bool reminders;
    private readonly Random variety=new Random();
    private double nextExchange;
    private int lastLine;
    private void AddStudio(Grid stage)
    {
        var row=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,19)};
        activity.ItemsSource=PetCanvas.ModeNames;
        activity.SelectedIndex=0;
        activity.ToolTip="工作跟随键鼠，散步会离开键盘。互动会回应伙伴、变化心情和打盹，睡眠收起键鼠。";
        quality.ItemsSource=PetCanvas.QualityNames;
        quality.SelectedIndex=1;
        quality.ToolTip="目标帧率。节能和游戏模式关闭多重采样。";
        foreach(var list in new[]{activity,quality})
        {
            list.Width=list==activity?108:121;
            list.Margin=new Thickness(0,0,9,0);
            list.Padding=new Thickness(8,6,4,6);
            list.VerticalContentAlignment=VerticalAlignment.Center;
            row.Children.Add(list);
        }
        var talk=MakeButton("和我聊聊",OpenChat,true);
        talk.Width=100;
        row.Children.Add(talk);
        stage.Children.Add(row);
        activity.SelectionChanged+=delegate {
            if(!refreshing && activity.SelectedIndex>=0) TryAction(delegate { ChangeMode(activity.SelectedIndex); });
        };
        quality.SelectionChanged+=delegate {
            if(!refreshing && quality.SelectedIndex>=0) TryAction(delegate { ChangeRate(quality.SelectedIndex); });
        };
        canvas.OnTravel=WalkWindow;
        companionTimer.Tick+=delegate {
            if(!petWindow.IsVisible || canvas.Mode==3 || canvas.Quality==3 || canvas.Solo || (chat!=null && chat.IsActive)) return;
            double now=canvas.Seconds,idle=now-canvas.Desk.LastInput;
            if(idle>180) lastBreak=now;
            if(reminders && now-lastBreak>2700 && idle<60)
            {
                lastBreak=now;
                canvas.Say("已经忙了好一会儿，起来走走，喝口水吧。");
            }
            if(canvas.Mode!=2 || !canvas.Rigged || canvas.Skin.Motion==null || canvas.Skin.Motion.Napping || canvas.Desk.HasInput) return;
            if(guests.Count>0 && idle>21 && idle<45 && now>nextExchange)
            {
                var partner=guests.Values.ElementAt(variety.Next(guests.Count));
                var other=(PetCanvas)partner.Content;
                if(other.Rigged && other.Skin.Motion!=null)
                {
                    double side=partner.Left<petWindow.Left?-1:1;
                    canvas.Skin.Motion.Greet(now,side);
                    other.Skin.Motion.Greet(other.Seconds+.85,-side);
                    nextExchange=now+variety.Next(85,160);
                }
            }
            if(idle>50 && idle<70 && now-lastGreeting>240)
            {
                lastGreeting=now;
                lastLine=(lastLine+variety.Next(1,4))%4;
                var lines=new[]{ RoleLine(),DateTime.Now.Hour<7 || DateTime.Now.Hour>=23?
                    "夜深了，我陪你把手头的事收个尾。":"抬头看看远处吧，我也歇一会儿。",
                    canvas.Skin.Motion.Affinity>.25?"又来摸摸我的头吗？":"我晃一会儿，你忙完再叫我。",
                    canvas.Skin.Animal?"把爪子搭在键盘上，等你回来。":"刚才忙了好一会儿，松松肩膀吧。" };
                canvas.Say(lines[lastLine]);
            }
        };
    }

    private string RoleLine()
    {
        if(canvas.Rigged && canvas.Skin.Animal) return canvas.Skin.Motion.Name=="cat"?"喵，要不要摸摸我？":"我把爪子放好了，等你回来！";
        switch(RoleName())
        {
            case "五档路飞":return "歇一会儿吧！你想吃点什么？";
            case "索隆":return "你先休息。我在这儿守着。";
            case "山治":return "休息一下，来杯热茶怎么样？";
            case "娜美":return "下一个小目标，想好了吗？";
            case "乔巴":return "我在这里呢，记得放松一下肩膀呀。";
            case "罗宾":return "不着急，我们慢慢想。";
            default:return "我在这儿陪你，随时可以聊聊。";
        }
    }

    private void ChangeMode(int index)
    {
        WalkWindow(0);
        if(index!=0) SetSolo(false);
        canvas.Mode=preview.Mode=index;
        SyncGuests();
        canvas.Desk.Release(canvas.Seconds);
        preview.Desk.Release(preview.Seconds);
        canvas.Bubbles.Clear();preview.Bubbles.Clear();
        RefreshChoices();
        SaveSelection();
    }

    private void ChangeRate(int value)
    {
        canvas.Quality=preview.Quality=value;
        SyncGuests();
        RefreshChoices();
        SaveSelection();
    }

    private void StudioMenu(ContextMenu menu)
    {
        AddMenu(menu,"和我聊聊…",OpenChat);
        GuestMenu(menu);
        if(canvas.Rigged && canvas.Skin.Motion!=null)
        {
            var m=canvas.Skin.Motion;
            var modes=new MenuItem {Header="陪伴模式"};
            if(canvas.Mode==2)
                modes.Items.Add(new MenuItem { IsEnabled=false,Header=String.Format("{0}  ·  精力 {1:0}%   亲密 {2:0}%   好奇 {3:0}%",
                    m.Napping?"打盹中":PetCanvas.MoodNames[(int)m.Feeling],100*m.Energy,100*m.Affinity,100*m.Curiosity) });
            for(int i=0;i<4;i++)
            {
                int k=i;
                AddMenu(modes,PetCanvas.ModeNames[k],delegate { TryAction(delegate { ChangeMode(k); }); },canvas.Mode==k);
            }
            menu.Items.Add(modes);
        }
        var rates=new MenuItem {Header="画质与性能"};
        for(int i=0;i<4;i++)
        {
            int k=i;
            AddMenu(rates,PetCanvas.QualityNames[k],delegate { TryAction(delegate { ChangeRate(k); }); },canvas.Quality==k);
        }
        AddMenu(rates,canvas.GraphicsError==null?"Direct3D 11 加速":"重新尝试 Direct3D 11",delegate {
            preview.Direct3D=canvas.Direct3D=canvas.GraphicsError!=null || !canvas.Direct3D;
            canvas.GraphicsError=preview.GraphicsError=null;
            SyncGuests();
            TryAction(SaveSelection);
        },canvas.Direct3D && canvas.GraphicsError==null);
        menu.Items.Add(rates);
        AddMenu(menu,"45 分钟休息提醒",delegate {
            reminders=!reminders;lastBreak=canvas.Seconds;TryAction(SaveSelection);
        },reminders);
    }

    private void WalkWindow(double distance)
    {
        if(distance<=0)
        {
            if(!double.IsNaN(home)){petWindow.Left=home;home=double.NaN;}
            return;
        }
        if(double.IsNaN(home))
        {
            var src=PresentationSource.FromVisual(petWindow);
            if(src==null) return;
            home=petWindow.Left;
            var screen=Forms.Screen.FromHandle(new WindowInteropHelper(petWindow).Handle).WorkingArea;
            var m=src.CompositionTarget.TransformFromDevice;
            double l=home-m.Transform(new Point(screen.Left,0)).X;
            double r=m.Transform(new Point(screen.Right,0)).X-home-petWindow.Width;
            canvas.Side=l>r?-1:1;
            double span=petWindow.Width*canvas.Skin.WalkWidth;
            route=canvas.Side*Math.Max(0,Math.Min(Math.Max(l,r)-4,span));
            canvas.Skin.Motion.RouteScale=span>0?Math.Abs(route)/span:1;
        }
        petWindow.Left=home+route*distance;
    }

    private Window chat;
    private TextBox question,memory;
    private TextBlock answer,chatTitle;
    private Button send,mic;
    private CheckBox voice,subtitle;
    private SpeechSynthesizer speaker;
    private SpeechRecognitionEngine listener;
    private Process thinking;
    private int session;
    private string Preference()
    {
        if(!File.Exists(MemoryFile)) return "";
        using(var reader=File.OpenText(MemoryFile))
        {
            var buffer=new char[160];
            return new string(buffer,0,reader.ReadBlock(buffer,0,buffer.Length));
        }
    }
    private readonly List<string[]> history=new List<string[]>();
    private string MemoryFile { get { return Path.Combine(store,"陪伴记忆.txt"); } }
    private string RoleName()
    {
        return IsCrew(currentFile) && canvas.Rigged && canvas.Skin.Motion!=null ?
            canvas.Skin.Motion.Name : DisplayName(currentFile).Split('（')[0].Split('·')[0].Trim();
    }
    private static string Style(string role)
    {
        switch(role)
        {
            case "五档路飞":return "直率开朗，喜欢冒险和美食";
            case "索隆":return "话少，沉着可靠";
            case "山治":return "礼貌体贴，懂得料理";
            case "娜美":return "机智爽快，善于规划";
            case "乔巴":return "活泼害羞，喜欢鼓励朋友";
            case "罗宾":return "温和沉静，喜欢阅读";
            default:return "友善可靠";
        }
    }

    private void OpenChat()
    {
        if(chat==null)
        {
            chat=new Window {Title="桌宠 · 本地对话",Width=492,Height=554,ResizeMode=ResizeMode.CanMinimize,
                Background=Background,FontFamily=new FontFamily("Microsoft YaHei UI"),WindowStartupLocation=WindowStartupLocation.CenterScreen};
            var box=new StackPanel {Margin=new Thickness(22)};
            chat.Content=box;
            chatTitle=Label(RoleName()+"   ·   本地对话",21,Ink);
            chatTitle.FontWeight=FontWeights.SemiBold;
            box.Children.Add(chatTitle);
            answer=Label(RoleLine(),15,White);
            answer.LineHeight=24;
            var scroll=new ScrollViewer {Content=answer,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            box.Children.Add(new Border {CornerRadius=new CornerRadius(15),Background=Ink,Height=143,
                Padding=new Thickness(16,12,16,12),Margin=new Thickness(0,13,0,12),Child=scroll});
            question=new TextBox {MaxLength=240,Height=42,FontSize=14,Padding=new Thickness(9,8,9,5)};
            question.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.Key==Key.Enter && send.IsEnabled) { e.Handled=true; SendChat(); }
            };
            box.Children.Add(question);
            var actions=new System.Windows.Controls.Primitives.UniformGrid {Rows=1,Columns=3,Margin=new Thickness(0,9,0,15)};
            mic=MakeButton("语音转文字",Listen,false);
            send=MakeButton("发送",SendChat,true);
            var clear=MakeButton("清空对话",delegate {
                ResetChat();
                answer.Text="本次对话已清空。";
            },false);
            clear.Margin=new Thickness(7,0,7,0);
            actions.Children.Add(mic);actions.Children.Add(clear);actions.Children.Add(send);
            box.Children.Add(actions);
            voice=new CheckBox {Content="用系统语音朗读回复",Margin=new Thickness(0,0,0,12)};
            voice.Unchecked+=delegate { StopSpeaking(); };
            var outputs=new StackPanel {Orientation=Orientation.Horizontal};
            outputs.Children.Add(voice);
            subtitle=new CheckBox {Content="在桌面显示回复",Margin=new Thickness(26,0,0,12)};
            outputs.Children.Add(subtitle);
            box.Children.Add(outputs);
            box.Children.Add(Label("称呼或偏好（例「我叫小可，喜欢猫」。可选，所有角色共用）",12,Muted));
            memory=new TextBox {MaxLength=160,Padding=new Thickness(6),Margin=new Thickness(0,5,0,7)};
            TryAction(delegate { memory.Text=Preference(); });
            box.Children.Add(memory);
            box.Children.Add(MakeButton("保存记忆   ·   留空保存可清除",delegate { TryAction(delegate {
                File.WriteAllText(MemoryFile,memory.Text.Trim());
                answer.Text=memory.Text.Trim().Length==0?"已清除本地记忆。":"已保存在本机。";
            }); },false));
            var hint=Label("只发送你确认的文字。保留本次最近三轮，不保存聊天记录。小模型的回答可能有误。",11,Muted);
            hint.Margin=new Thickness(0,8,0,0);box.Children.Add(hint);
            chat.Activated+=delegate {
                if(input!=null) input.Paused=true;
                foreach(var view in new[]{canvas,preview}.Concat(guests.Values.Select(w=>(PetCanvas)w.Content)))
                {
                    view.Desk.Release(view.Seconds);
                    view.Bubbles.Clear();
                }
            };
            chat.Deactivated+=delegate { if(input!=null) input.Paused=false; };
            chat.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e) {
                ResetChat();
                if(!closing){e.Cancel=true;chat.Hide();}
                if(input!=null) input.Paused=false;
            };
        }
        if(chat.WindowState==WindowState.Minimized) chat.WindowState=WindowState.Normal;
        chat.Show();chat.Activate();question.Focus();
    }

    private void ResetChat()
    {
        session++;
        history.Clear();StopSpeaking();
        canvas.Say("");
        if(listener!=null){listener.Dispose();listener=null;}
        if(thinking!=null)
        {
            try { if(!thinking.HasExited) thinking.Kill(); }
            catch(InvalidOperationException) {}
            thinking=null;
        }
        if(chat!=null)
        {
            chatTitle.Text=RoleName()+"   ·   本地对话";
            answer.Text=RoleLine();question.Clear();mic.IsEnabled=send.IsEnabled=true;
        }
    }
    private void StopSpeaking()
    {
        canvas.Talking=preview.Talking=false;
        if(speaker!=null) {speaker.SpeakAsyncCancelAll();speaker.Dispose();speaker=null;}
    }

    private void Listen()
    {
        if(listener!=null || thinking!=null) return;
        try
        {
            StopSpeaking();
            var recognizer=new SpeechRecognitionEngine(new System.Globalization.CultureInfo("zh-CN"));
            listener=recognizer;
            recognizer.LoadGrammar(new DictationGrammar());
            recognizer.SetInputToDefaultAudioDevice();
            recognizer.InitialSilenceTimeout=TimeSpan.FromSeconds(7);
            recognizer.RecognizeCompleted+=delegate(object sender,RecognizeCompletedEventArgs e) {
                chat.Dispatcher.InvokeAsync(delegate {
                    if(listener!=recognizer) return;
                    if(!e.Cancelled && e.Error==null && e.Result!=null) question.Text=e.Result.Text;
                    answer.Text=question.Text.Length>0?"请检查文字，再点击发送。":"没听清，可以再试一次。";
                    recognizer.Dispose();listener=null;mic.IsEnabled=send.IsEnabled=true;
                });
            };
            mic.IsEnabled=send.IsEnabled=false;
            answer.Text="正在听，停顿后会自动结束。";
            recognizer.RecognizeAsync(RecognizeMode.Single);
        }
        catch(Exception ex) { ResetChat();send.IsEnabled=true;answer.Text="语音输入不可用。"+ex.Message; }
    }

    private static Process ChatProcess()
    {
        var dir=AppDomain.CurrentDomain.BaseDirectory;
        string lib=Path.Combine(dir,"角色库","本地对话");
        var info=new ProcessStartInfo(PythonPath(1),"-B -X utf8 "+Quote(Path.Combine(dir,"程序文件","LocalTalk.py"))) {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=dir,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8 };
        info.EnvironmentVariables["TEMP"]=info.EnvironmentVariables["TMP"]=lib;
        return Process.Start(info);
    }

    private static string Ask(Process process,string request)
    {
        var errors=process.StandardError.ReadToEndAsync();
        var result=process.StandardOutput.ReadToEndAsync();
        using(var stream=process.StandardInput.BaseStream)
        {
            var bytes=Encoding.UTF8.GetBytes(request);
            stream.Write(bytes,0,bytes.Length);
        }
        if(!process.WaitForExit(90000)){process.Kill();throw new TimeoutException("对话超时");}
        if(process.ExitCode!=0 || String.IsNullOrWhiteSpace(result.Result))
            throw new IOException("本地模型未能回答，请检查模型文件和可用内存。");
        errors.Wait();
        return result.Result.Trim();
    }

    private static string Recall(string prompt,string preference,string role)
    {
        var q=prompt.TrimEnd('？','?','。','！','!');
        if(q.StartsWith("你叫什么")) q=q.Split('？','?','，',',').Last().Trim();
        if(q=="你记得什么" || q=="你记住了什么" || q=="我的偏好是什么")
            return preference.Length>0?"你让我记住的是「"+preference+"」。":"还没有保存偏好。";
        if(q=="你叫什么" || q=="你叫什么名字" || q=="你是谁") return "我是"+role+"。";
        if(q!="我叫什么" && q!="我叫什么名字" && q!="还记得我的名字吗") return null;
        var match=System.Text.RegularExpressions.Regex.Match(preference,@"(?:我叫|我的名字是|叫我|称呼我为|称呼[：:])\s*([\w·-]{1,20})(?=[，。！、,.;；\s]|$)");
        var name=match.Success?match.Groups[1].Value:"";
        if(name.Length==0) return "你可以在记忆里写「我叫小可」这样的称呼，再点保存。";
        return "你叫"+name+"，我是"+role+"。";
    }

    private async void SendChat()
    {
        string prompt=question.Text.Trim();
        if(prompt.Length==0 || thinking!=null || listener!=null) return;
        string role=RoleName();
        int active=session;
        answer.Text="正在本机思考…";send.IsEnabled=mic.IsEnabled=false;
        StopSpeaking();
        try
        {
            string preference=Preference();
            string text=Recall(prompt,preference,role);
            if(text==null)
            {
                string request=new JavaScriptSerializer().Serialize(new { role=role,style=Style(role),input=prompt,
                    memory=preference,history=history.ToArray() });
                using(var process=ChatProcess())
                {
                    thinking=process;
                    text=await Task.Run(()=>Ask(process,request));
                }
            }
            if(closing || !chat.IsVisible || active!=session) return;
            answer.Text=text;
            if(question.Text.Trim()==prompt) question.Clear();
            history.Add(new[]{prompt,text});
            if(canvas.Rigged && canvas.Skin.Motion!=null) canvas.Skin.Motion.Encourage(canvas.Seconds);
            if(history.Count>3) history.RemoveAt(0);
            if(subtitle.IsChecked==true) canvas.Say(text);
            if(voice.IsChecked==true)
            {
                var reader=new SpeechSynthesizer();
                speaker=reader;
                reader.SpeakCompleted+=delegate { chat.Dispatcher.InvokeAsync(delegate {
                    if(speaker==reader) canvas.Talking=preview.Talking=false;
                }); };
                reader.SetOutputToDefaultAudioDevice();
                reader.SpeakAsync(text);
                canvas.Talking=preview.Talking=true;
            }
        }
        catch(Exception ex) { if(!closing && active==session) answer.Text=ex.Message; }
        finally {if(active==session){thinking=null;send.IsEnabled=mic.IsEnabled=true;}}
    }
}
