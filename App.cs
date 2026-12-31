using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

[assembly:AssemblyTitle("Studio Display Control")]
[assembly:AssemblyProduct("Studio Display Control")]
[assembly:AssemblyVersion("2.1.0.0")]
namespace StudioBrightness
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\StudioDisplayControl_Show",out first)){
                if(!first){wake.Set();return;}
                var app=new Application();
                var control=new ControlWindow(false);
                control.ConnectShell(wake);
                if(args.Contains("--tray"))control.Window.Loaded+=delegate{control.Hide();};
                app.Run(control.Window);
            }
        }
    }

    public sealed class ControlWindow
    {
        public readonly Window Window;
        readonly Preferences prefs;
        readonly bool preview;
        readonly Tone tone=new Tone();
        readonly DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(90)};
        readonly DispatcherTimer rollback=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(250)};
        readonly string[] pages={"Home","Picture","Settings"};
        readonly Brush accent,muted;
        readonly Brush active=new SolidColorBrush(Color.FromRgb(67,60,53)), normal=new SolidColorBrush(Color.FromRgb(35,36,41));
        readonly Dictionary<string,int> queue=new Dictionary<string,int>();
        Video video;
        Sound speaker,mic;
        List<Reference> modes;
        Reference current;
        int? original,raw,nightRaw;
        int nightTint,page;
        bool busy,updating,closed,keys,night,canTone,changing,detect=true;
        DateTime next=DateTime.MinValue,messageUntil,deadline;
        string notice="",signal="",issue="", devicePath;
        Action accept,cancel,restore;
        Forms.NotifyIcon tray;
        IntPtr handle;
        RegisteredWaitHandle listener;
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mod,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);

        T F<T>(string name) where T:FrameworkElement { return (T)Window.FindName(name); }
        Button B(string name){return F<Button>(name);}
        TextBlock T(string name){return F<TextBlock>(name);}
        Slider Bar(string name){return F<Slider>(name);}
        CheckBox Check(string name){return F<CheckBox>(name);}
        void Click(string name,Action action){B(name).Click+=delegate{Safe(action);};}
        void Safe(Action action){try{action();}catch(Exception ex){Flash(Error(ex));}}
        static string Error(Exception ex){return ex is IOException ? ex.Message : "操作未完成，请检查设备连接后再试";}
        public ControlWindow(bool previewOnly)
        {
            preview=previewOnly;
            prefs=Preferences.Load();
            using(var stream=typeof(ControlWindow).Assembly.GetManifestResourceStream("Window.xaml"))
                Window=(Window)XamlReader.Load(stream);
            using(var stream=typeof(ControlWindow).Assembly.GetManifestResourceStream("Graphite.ico"))
                F<Image>("Logo").Source=new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames.First(x=>x.PixelWidth==48);
            accent=(Brush)Window.Resources["Accent"];muted=(Brush)Window.Resources["Muted"];
            double scale=Math.Min(1,Math.Min((SystemParameters.WorkArea.Height-16)/636,(SystemParameters.WorkArea.Width-16)/446));
            if(!preview && scale<1 && scale>0)F<Grid>("Root").LayoutTransform=new ScaleTransform(scale,scale);
            F<Grid>("TitleBar").MouseLeftButtonDown+=(s,e)=>{if(e.ButtonState==MouseButtonState.Pressed)Window.DragMove();};
            Click("Exit",Window.Close);Click("Minimize",Hide);
            Click("Pin",delegate{Window.Topmost=!Window.Topmost;B("Pin").Foreground=Window.Topmost?accent:muted;});
            for(int i=0;i<pages.Length;i++){int p=i;Click(pages[i]+"Tab",()=>Page(p));}
            Page(0);
            for(int i=0;i<4;i++){int index=i;Click("Scene"+i,()=>UseScene(index));}
            Click("SaveScene",SaveScene);
            Click("ResetScenes",()=>Dialog("还原默认场景","将覆盖四个场景的自定义值，当前显示设置保持不变。",delegate{
                prefs.Scenes=Preferences.Defaults();Save();Paint();Flash("已还原四个默认场景");},"还原"));
            foreach(string id in new[]{"Bar","Temp","Speaker","Mic"}){
                string key=id;Slider slider=Bar(key);
                slider.ValueChanged+=delegate{if(!updating && slider.IsEnabled)Request(key,(int)Math.Round(slider.Value));};
                slider.PreviewMouseWheel+=(s,e)=>{slider.Value=Math.Min(slider.Maximum,Math.Max(slider.Minimum,slider.Value+Math.Sign(e.Delta)*2));e.Handled=true;};
            }
            Bar("Temp").MouseDoubleClick+=(s,e)=>{if(Bar("Temp").IsEnabled){Bar("Temp").Value=0;e.Handled=true;}};
            Bar("Bar").ToolTip="滚轮微调亮度，右键选择快捷档位";
            var lightMenu=new ContextMenu();
            foreach(int amount in new[]{15,30,50,75}){
                int value=amount;
                var item=new MenuItem{Header="亮度    "+value+"%"};
                item.Click+=delegate{if(Bar("Bar").IsEnabled)Bar("Bar").Value=value;};
                lightMenu.Items.Add(item);
            }
            Bar("Bar").ContextMenu=lightMenu;
            Click("SpeakerMute",()=>Mute(false));Click("MicMute",()=>Mute(true));
            Click("Undo",delegate{if(original.HasValue){queue["Bar"]=original.Value;Preview("Bar",Panel.ToPercent(original.Value));}});
            Click("Reload",delegate{detect=true;next=DateTime.MinValue;Flash("正在重新检测显示器…",2);});
            Click("AudioSettings",()=>Process.Start("ms-settings:sound"));
            Click("DisplaySettings",()=>Process.Start("ms-settings:display"));
            Click("ChooseMode",ChooseMode);
            Click("Hz60",()=>ChangeHz(60));Click("Hz120",()=>ChangeHz(120));
            Check("Hdr").Click+=delegate{Safe(ChangeHdr);};
            Check("Keys").IsChecked=prefs.Keys;
            Check("Keys").Click+=delegate{prefs.Keys=Check("Keys").IsChecked==true;Save();UpdateKeys();Status();};
            Check("Login").IsChecked=Preferences.Login;
            Check("Login").Click+=delegate{Safe(()=>Preferences.Login=Check("Login").IsChecked==true);Check("Login").IsChecked=Preferences.Login;};
            Check("Schedule").IsChecked=prefs.Schedule;
            Check("Schedule").Click+=delegate{prefs.Schedule=Check("Schedule").IsChecked==true;Save();RunSchedule();};
            F<TextBox>("Start").Text=Preferences.Clock(prefs.Start);
            F<TextBox>("End").Text=Preferences.Clock(prefs.End);
            Click("SaveHours",delegate{
                int a=Preferences.Parse(F<TextBox>("Start").Text),b=Preferences.Parse(F<TextBox>("End").Text);
                if(a<0||b<0||a==b){Flash("请用 24 小时制输入不同的起止时间，如 22:00 和 07:00");return;}
                prefs.Start=a;prefs.End=b;
                if(Save())Flash("已保存时段   "+Preferences.Clock(a)+" – "+Preferences.Clock(b));
                RunSchedule();
            });
            Click("Accept",delegate{var a=accept;Dismiss();if(a!=null)a();});
            Click("Cancel",Cancel);
            Window.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){if(Modal)Cancel();else Hide();e.Handled=true;}};
            Window.StateChanged+=delegate{if(Window.WindowState==WindowState.Minimized)Hide();};
            Window.Loaded+=delegate{if(!preview){timer.Start();Pump();}};
            Window.Closing+=delegate{
                if(closed)return;
                closed=true;timer.Stop();rollback.Stop();
                if(restore!=null)Safe(restore);
                if(night && nightRaw.HasValue && !preview) Safe(()=>Panel.SetFor(devicePath,nightRaw.Value));
                Safe(tone.Restore);ReleaseKeys();
                if(listener!=null)listener.Unregister(null);
                if(tray!=null){tray.Visible=false;tray.Dispose();}
            };
            timer.Tick+=delegate{Pump();};
            rollback.Tick+=delegate{CountDown();};
        }

        void Page(int n){
            page=n;
            for(int i=0;i<pages.Length;i++){
                F<FrameworkElement>(pages[i]).Visibility=n==i?Visibility.Visible:Visibility.Collapsed;
                var btn=B(pages[i]+"Tab");
                btn.Foreground=n==i?Brushes.White:muted;
                btn.Background=n==i?new SolidColorBrush(Color.FromRgb(62,63,70)):Brushes.Transparent;
            }
            Status();
        }
        public void ConnectShell(EventWaitHandle wake){
            tray=new Forms.NotifyIcon();
            tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(typeof(ControlWindow).Assembly.Location);
            tray.Text="Studio Display Control";tray.ContextMenuStrip=new Forms.ContextMenuStrip();
            tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)Show();};
            tray.ContextMenuStrip.Items.Add("打开控制中心",null,delegate{Show();});
            tray.ContextMenuStrip.Items.Add("调亮   +5",null,delegate{Step(5);});
            tray.ContextMenuStrip.Items.Add("调暗   −5",null,delegate{Step(-5);});
            tray.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
            for(int i=0;i<4;i++){int idx=i;tray.ContextMenuStrip.Items.Add(prefs.Scenes[i].Name,null,delegate{UseScene(idx);});}
            tray.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
            tray.ContextMenuStrip.Items.Add("退出",null,delegate{Window.Close();});
            tray.Visible=true;
            Window.SourceInitialized+=delegate{
                handle=new WindowInteropHelper(Window).Handle;
                HwndSource.FromHwnd(handle).AddHook(Message);
                int value=2;DwmSetWindowAttribute(handle,33,ref value,4);
            };
            listener=ThreadPool.RegisterWaitForSingleObject(wake,(s,b)=>Window.Dispatcher.BeginInvoke(new Action(Show)),null,Timeout.Infinite,false);
        }
        void Show(){if(closed)return;Window.Show();Window.WindowState=WindowState.Normal;Window.Activate();next=DateTime.MinValue;}
        public void Hide(){if(!changing && !preview){if(Modal)Cancel();Window.Hide();}}
        void UpdateKeys(){
            if(handle==IntPtr.Zero||closed)return;
            if(!prefs.Keys || !Bar("Bar").IsEnabled){ReleaseKeys();return;}
            if(!keys && RegisterHotKey(handle,1,3,0x21)){
                if(RegisterHotKey(handle,2,3,0x22))keys=true;
                else UnregisterHotKey(handle,1);
            }
        }
        void ReleaseKeys(){if(keys){UnregisterHotKey(handle,1);UnregisterHotKey(handle,2);keys=false;}}
        IntPtr Message(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
            if(msg==0x312&&keys&&(w.ToInt32()==1||w.ToInt32()==2)){Step(w.ToInt32()==1?5:-5);handled=true;}
            if(msg==0x219||msg==0x7E){next=DateTime.MinValue;detect=true;}
            return IntPtr.Zero;
        }
        void Step(int delta){var b=Bar("Bar");if(b.IsEnabled&&!Modal)b.Value=Math.Max(0,Math.Min(100,b.Value+delta));}
        bool Save(){try{prefs.Save();return true;}catch{Flash("无法保存偏好设置，本次更改仅临时有效");return false;}}
        void Flash(string text,int seconds=5){notice=text;messageUntil=DateTime.UtcNow.AddSeconds(seconds);Status();}
        void Status(){
            string s;
            if(DateTime.UtcNow<messageUntil)s=notice;
            else if(!raw.HasValue)s=issue.Length>0?issue:"请连接显示器的雷雳或 USB 数据线";
            else if(page==1)s="切换后有 15 秒确认时间，超时自动还原";
            else if(page==2)s="点击 × 退出，最小化后定时和快捷键继续运行";
            else if(current!=null&&!current.General)s="当前参考模式固定亮度，可在显示模式中切回通用模式";
            else if(video!=null&&video.Hdr)s="HDR 已开启，请在 Windows 调节 SDR 内容亮度";
            else if(night)s="深夜时段   ·   "+Preferences.Clock(prefs.End)+" 结束";
            else if(prefs.Keys&&!keys&&!preview)s="快捷键已被占用，仍可拖动滑块调节";
            else s=prefs.Keys?"Ctrl + Alt + PgUp / PgDn    调节亮度     ·     最小化到托盘":"滚轮微调     ·     最小化到托盘";
            T("Hint").Text=s;
        }

        // The two HID reports, display pipeline and Core Audio have independent lifetimes.
        sealed class Snapshot {
            public int? Light;
            public string Path;
            public Video Screen;
            public int Mode=-1;
            public List<Reference> Catalog;
            public Sound Output,Input;
            public string Error="";
            public bool Tone;
        }
        static Snapshot Read(bool inspect,List<Reference> catalog,Video previous,bool knownTone){
            var r=new Snapshot();
            try{r.Light=Panel.Read(out r.Path);}catch(Exception ex){r.Error=ex is IOException?ex.Message:"无法读取显示器，请检查 USB 数据连接";}
            try{r.Output=Audio.Read(false);}catch{}
            try{r.Input=Audio.Read(true);}catch{}
            try{
                if(r.Path!=null){
                    r.Mode=Panel.CurrentMode();
                    r.Catalog=inspect||catalog==null?Panel.Catalog():catalog;
                }
            }catch{}
            if(r.Light.HasValue||r.Mode>=0){
                try{
                    var v=Video.Detect(false);
                    bool update=inspect||previous==null||v.Key!=previous.Key||v.Hz!=previous.Hz||v.Color!=previous.Color;
                    if(update)v=Video.Detect(true);else v.Rates=previous.Rates;
                    r.Screen=v;
                    if(v.Sdr)r.Tone=update?v.Ramp(null)!=null:knownTone;
                }catch{}
            }
            return r;
        }
        void Adopt(Snapshot s){
            bool disconnect=!s.Light.HasValue && s.Mode<0;
            if(disconnect || devicePath!=s.Path){
                original=nightRaw=null;night=false;queue.Clear();
                if(tone.Value!=0)Safe(tone.Restore);
            }
            if(video!=null && (s.Screen==null||s.Screen.Key!=video.Key||!s.Screen.Sdr) && tone.Value!=0)Safe(tone.Restore);
            devicePath=s.Path;
            issue=s.Error;raw=s.Light;if(!original.HasValue)original=raw;
            speaker=s.Output;mic=s.Input;video=s.Screen;canTone=s.Tone;
            modes=s.Catalog;current=modes==null?null:modes.FirstOrDefault(x=>x.Index==s.Mode);
            detect=disconnect;
            Paint();
        }
        void Preview(string key,int value){
            bool saved=updating;updating=true;
            Bar(key).Value=value;
            string label=key=="Bar"?"Level":key=="Temp"?"TempLevel":key=="Mic"?"MicLevel":"SoundLevel";
            T(label).Text=key=="Temp"?Preferences.Tint(value):value+"%";
            updating=saved;
        }
        void AudioPaint(bool input,Sound sound){
            string id=input?"Mic":"Speaker";
            Bar(id).IsEnabled=B(id+"Mute").IsEnabled=sound!=null;
            if(sound!=null){
                if(!queue.ContainsKey(id))Preview(id,sound.Level);
                var button=B(id+"Mute");
                button.Content=input?(sound.Muted?"\uE74F":"\uE720"):(sound.Muted?"\uE74F":"\uE767");
                button.Foreground=sound.Muted?Brushes.LightSalmon:accent;
                button.ToolTip=(sound.Muted?"取消静音":"静音")+"  ·  "+sound.Name+(sound.Default?"（默认）":"");
                Bar(id).ToolTip=sound.Name+(sound.Default?"（默认设备）":"（非默认设备）");
                if(sound.Muted)T(input?"MicLevel":"SoundLevel").Text="已静音";
            }else T(input?"MicLevel":"SoundLevel").Text="—";
        }
        void Paint(){
            updating=true;
            bool online=raw.HasValue,identified=video!=null, hdr=identified&&video.Hdr;
            bool canLight=online&&!hdr&&(current==null||current.General);
            signal=identified?video.Width+" × "+video.Height+"   ·   "+video.Hz+" Hz   ·   "+(hdr?"HDR":video.Color==0?"SDR":video.Color==1?"WCG":"USB"):online?"USB 已连接   ·   等待视频信号":"等待连接";
            int pid=Panel.Product(devicePath);
            T("DeviceName").Text=pid==0x1116?"Studio Display XDR":"Studio Display";
            T("DeviceName").ToolTip=pid==0?null:"USB   05AC:"+pid.ToString("X4");
            T("State").Text=signal;
            F<Ellipse>("Dot").Fill=online?Brushes.MediumAquamarine:Brushes.DarkOrange;
            Bar("Bar").IsEnabled=canLight;
            Bar("Temp").IsEnabled=online&&canTone&&!hdr&&(current==null||current.General);
            Bar("Temp").ToolTip=Bar("Temp").IsEnabled?"显卡色温偏移，退出时恢复。双击滑块可回到原色。":"仅在支持的 SDR 通用模式下可用";
            if(online&&!queue.ContainsKey("Bar"))Preview("Bar",Panel.ToPercent(raw.Value));
            if(!canLight)T("Level").Text=online?"锁定":"—";
            if(!queue.ContainsKey("Temp"))Preview("Temp",tone.Value);
            if(!Bar("Temp").IsEnabled)T("TempLevel").Text="—";
            AudioPaint(false,speaker);AudioPaint(true,mic);
            B("Undo").IsEnabled=canLight&&original!=raw;
            B("SaveScene").IsEnabled=canLight;
            for(int i=0;i<4;i++){
                var scene=prefs.Scenes[i];var btn=B("Scene"+i);
                btn.IsEnabled=canLight;btn.ToolTip=scene.Details;
                bool selected=canLight && Panel.ToPercent(raw.Value)==scene.Light && scene.Warm==tone.Value;
                btn.BorderBrush=selected?accent:Brushes.Transparent;btn.Background=selected?active:normal;
            }
            B("ChooseMode").IsEnabled=current!=null && identified && video.Color>=0;
            B("ChooseMode").Content=current!=null?current.Name+"    ﹀":"参考模式不可用";
            T("ModeNote").Text=current==null?"需要显示器的 USB 数据连接。":!identified?"未识别唯一的 显示器视频输出，已暂停切换。":
                current.General?"通用模式支持调节亮度。专业参考模式会固定亮度。":"专业参考模式会固定亮度，切回通用模式 可恢复调节。";
            bool xdr=pid==0x1116;
            B("Hz120").Visibility=xdr?Visibility.Visible:Visibility.Collapsed;
            foreach(int n in new[]{60,120}){
                Button b=B("Hz"+n);bool selected=identified&&video.Hz==n;
                b.IsEnabled=identified&&video.Rates.Contains(n)&&video.Rates.Contains(video.Hz) && (n==60||xdr);
                b.Background=selected?active:normal;b.BorderBrush=selected?accent:Brushes.Transparent;
            }
            Check("Hdr").IsChecked=hdr;
            Check("Hdr").IsEnabled=xdr&&identified&&video.HasHdr && current!=null && current.General;
            T("HdrNote").Text=pid!=0&&!xdr?"标准版 Studio Display 不提供 HDR 切换。":!identified?"未识别独立的视频输出。":!video.HasHdr?"Windows 未在此连接上提供 HDR。":current==null||!current.General?"先切换至通用模式。":"HDR 开启时将暂停手动亮度与冷暖调节。";
            T("Bits").Text=identified?(video.Width==5120?"5K":video.Width+" × "+video.Height)+"   ·   "+video.Hz+" Hz"+(video.Bits>0?"   ·   "+video.Bits+" 位 / 通道":""):"未获取视频参数";
            if(tray!=null)tray.Text="Studio Display Control  ·  "+(canLight?T("Level").Text:signal);
            updating=false;
            UpdateKeys();Status();
        }
        void Request(string id,int value){
            if(preview||closed||changing)return;
            queue[id]=id=="Bar"?Panel.ToRaw(value):value;
            Preview(id,value);
        }
        void Mute(bool input){
            var a=input?mic:speaker;
            if(a==null||preview)return;
            string id=input?"MicMute":"SpeakerMute";
            queue[id]=queue.ContainsKey(id)?1-queue[id]:a.Muted?0:1;
        }
        async void Pump(){
            if(busy||preview||closed||changing)return;
            busy=true;
            try{
                if(queue.Count>0){
                    var cmds=queue.ToArray();queue.Clear();
                    foreach(var command in cmds){
                        if(closed)return;
                        string id=command.Key;int value=command.Value;
                        try{
                            if(id=="Bar" && Bar(id).IsEnabled){
                                raw=await Task.Run(()=>Panel.SetFor(devicePath,value));
                                if(raw!=value)Flash("显示器未接受亮度更改，请检查参考模式");
                            }else if(id=="Temp" && Bar(id).IsEnabled){
                                tone.Apply(video,value);
                            }else if(id.StartsWith("Mic")||id.StartsWith("Speaker")){
                                bool input=id.StartsWith("Mic"),mute=id.EndsWith("Mute");
                                var endpoint=input?mic:speaker;
                                if(endpoint==null)continue;
                                var read=await Task.Run(()=>Audio.Access(input,endpoint.Id,mute?(int?)null:value,mute?(bool?)(value==1):null));
                                if(input)mic=read;else speaker=read;
                            }
                        }catch(Exception ex){Flash(Error(ex));detect=true;next=DateTime.MinValue;}
                    }
                    if(!closed)Paint();
                }
                if(!closed && queue.Count==0 && DateTime.UtcNow>=next && !Window.IsMouseCaptureWithin){
                    next=DateTime.UtcNow.AddSeconds(Window.IsVisible?3:6);
                    var snapshot=await Task.Run(()=>Read(detect,modes,video,canTone));
                    if(closed)return;
                    Adopt(snapshot);
                }
                if(!closed && !Modal && queue.Count==0)RunSchedule();
                Status();
            }catch(Exception e){Flash(Error(e));}
            finally{busy=false;}
        }

        void UseScene(int index){
            if(!Bar("Bar").IsEnabled||Modal||preview)return;
            var scene=prefs.Scenes[index];
            Request("Bar",scene.Light);
            if(Bar("Temp").IsEnabled)Request("Temp",scene.Warm);
            Flash(scene.Name+"   ·   "+(Bar("Temp").IsEnabled?scene.Details:"已应用亮度，当前不支持冷暖调节"),3);
        }
        void RunSchedule(){
            if(preview || changing || !Bar("Bar").IsEnabled || Modal || queue.Count>0)return;
            int minutes=DateTime.Now.Hour*60+DateTime.Now.Minute;
            bool should=prefs.Schedule&&prefs.IsNight(minutes);
            if(should==night)return;
            if(should){
                nightRaw=raw;nightTint=tone.Value;night=true;
                UseScene(3);
            }else{
                night=false;
                if(nightRaw.HasValue)queue["Bar"]=nightRaw.Value;
                if(Bar("Temp").IsEnabled)Request("Temp",nightTint);
                nightRaw=null;
            }
        }
        bool Modal{get{return F<Grid>("Overlay").Visibility==Visibility.Visible;}}
        void Dialog(string title,string message,Action yes,string caption){
            F<Grid>("Main").IsEnabled=false;
            F<Grid>("Overlay").Visibility=Visibility.Visible;
            T("OverlayTitle").Text=title;T("OverlayText").Text=message;
            F<StackPanel>("Options").Children.Clear();F<ScrollViewer>("OptionsScroll").ScrollToTop();
            accept=yes;cancel=null;
            B("Cancel").Content="取消";
            B("Accept").Visibility=yes!=null?Visibility.Visible:Visibility.Collapsed;
            B("Accept").Content=caption;
            B("Cancel").Focus();
        }
        void Dismiss(){
            F<Grid>("Overlay").Visibility=Visibility.Collapsed;F<Grid>("Main").IsEnabled=true;
            cancel=accept=null;
        }
        void Cancel(){var a=cancel;Dismiss();if(a!=null)Safe(a);}
        void Option(string label,Action action,bool enabled,bool selected){
            var button=new Button {Content=label,Margin=new Thickness(0,2,4,2),Padding=new Thickness(4,8,4,8),IsEnabled=enabled};
            if(selected){button.Foreground=accent;button.BorderBrush=accent;}
            button.Click+=delegate{Dismiss();Safe(action);};
            F<StackPanel>("Options").Children.Add(button);
        }
        void SaveScene(){
            int light=(int)Bar("Bar").Value,tint=(int)Bar("Temp").Value;
            Dialog("保存到场景","将当前 "+light+"% 亮度和"+Preferences.Tint(tint)+"保存到所选场景。声音设置保持独立。",null,"");
            for(int i=0;i<4;i++){
                int index=i;var scene=prefs.Scenes[i];
                Option(scene.Name+"     ·     "+scene.Details,delegate{
                    prefs.Scenes[index]=new Scene(scene.Name,light,tint);
                    if(Save())Flash("已更新"+scene.Name+"场景");
                    Paint();
                },true,false);
            }
        }
        void ChooseMode(){
            if(current==null||video==null)return;
            Dialog("参考模式",video.Hdr?"HDR 下仅开放两种通用模式。":"使用显示器内置的预设。专业模式将锁定亮度和冷暖。",null,"");
            foreach(var item in modes){
                var choice=item;
                bool selected=choice.Index==current.Index;
                Option((selected?"✓   ":"")+choice.Name,()=>ChangeMode(choice),!selected&&(!video.Hdr||choice.General),selected);
            }
        }
        void ChangeMode(Reference choice){
            if(current==null||video==null||current.Index==choice.Index)return;
            var before=current;var screen=video;
            if(!choice.General&&screen.Hdr){Flash("请先关闭 HDR");return;}
            Dialog("切换参考模式",choice.Name+"。切换时画面可能短暂变黑，若未确认将在 15 秒后恢复。",delegate{
                BeginChange(choice.Name,delegate{
                    var now=screen.Confirm();
                    if((now.Hdr&&!choice.General)||now.Color<0||Panel.CurrentMode()!=before.Index)throw new IOException("当前模式已变化，请重新检测");
                    Panel.Activate(choice);
                },()=>Panel.CurrentMode()==choice.Index,delegate{
                    if(screen.Confirm().Hdr && !before.General)throw new IOException("HDR 下无法恢复专业模式");
                    Panel.Activate(before);
                });
            },"预览");
        }
        void ChangeHz(int hz){
            var screen=video;
            if(screen==null||hz==screen.Hz||(hz==120&&Panel.Product(devicePath)!=0x1116))return;
            BeginChange(hz+" Hz",delegate{
                if(screen.Confirm().Hz!=screen.Hz)throw new IOException("刷新率已变化，请重新检测");
                screen.ChangeRate(hz,false);
            },()=>screen.Confirm().Hz==hz,delegate{if(screen.Confirm().Hz==hz)screen.ChangeRate(screen.Hz,false);});
        }
        void ChangeHdr(){
            var screen=video;
            if(screen==null)return;
            bool requested=!screen.Hdr;
            Check("Hdr").IsChecked=screen.Hdr;
            if(Panel.Product(devicePath)!=0x1116||!screen.HasHdr||current==null||!current.General)return;
            BeginChange(requested?"开启 HDR":"关闭 HDR",delegate{
                if(screen.Confirm().Hdr!=screen.Hdr || Panel.CurrentMode()!=current.Index)throw new IOException("当前模式已变化，请重新检测");
                screen.ChangeHdr(requested);
            },()=>screen.Confirm().Hdr==requested,delegate{if(screen.Confirm().Hdr==requested)screen.ChangeHdr(screen.Hdr);});
        }
        void BeginChange(string description,Action change,Func<bool> verified,Action reset){
            if(preview||changing)return;
            if(busy||queue.Count>0){Flash("正在同步显示器，请稍后重试",2);return;}
            changing=true;
            int previousTone=tone.Value;
            var previousVideo=video;
            int? previousLight=raw;
            bool adjustable=Bar("Bar").IsEnabled;
            bool attempted=false;
            bool keepTemperature=false;
            restore=delegate{
                if(attempted)reset();
                System.Threading.Thread.Sleep(330);
                if(adjustable && previousLight.HasValue && Panel.Read()!=previousLight)Panel.SetFor(devicePath,previousLight.Value);
                if(previousTone!=0 && !closed)tone.Apply(previousVideo,previousTone);
            };
            try{
                tone.Restore();
                if(current!=null && Panel.CurrentMode()!=current.Index)throw new IOException("当前参考模式已变化");
                attempted=true;
                change();
                bool ok=false;
                for(int i=0;i<8&&!ok;i++){
                    System.Threading.Thread.Sleep(160);
                    try{ok=verified();}catch{}
                }
                if(!ok)throw new IOException("设备没有确认更改");
                keepTemperature=previousTone!=0 && previousVideo.Confirm().Sdr && (current==null||Panel.CurrentMode()==current.Index);
                Dialog("保留新的显示设置？",description+"。如画面异常，请还原或等待倒计时结束。",delegate{
                    Finish(true);
                    if(keepTemperature)Safe(()=>tone.Apply(previousVideo,previousTone));
                },"保留更改");
                cancel=()=>Finish(false);
                deadline=DateTime.UtcNow.AddSeconds(15);
                CountDown();rollback.Start();
            }catch(Exception ex){
                Finish(false);
                if(!notice.StartsWith("恢复失败"))Flash(Error(ex));
            }
        }
        void CountDown(){
            int seconds=(int)Math.Ceiling((deadline-DateTime.UtcNow).TotalSeconds);
            if(seconds<=0){Cancel();return;}
            B("Cancel").Content="还原  ("+seconds+" s)";
        }
        void Finish(bool kept){
            rollback.Stop();
            try{
                if(!kept&&restore!=null)restore();
                Flash(kept?"已保留新的显示设置":"已还原显示设置");
            }catch{Flash("恢复失败，请检查连接并打开 Windows 显示设置",12);}
            finally{restore=null;detect=true;changing=false;next=DateTime.MinValue;}
        }

        // Render only this application's visual tree, without changing system preferences or opening the tray.
        public string Inspect(string directory){
            if(!preview)throw new InvalidOperationException();
            var state=Read(true,null,null,false);
            Adopt(state);
            var root=F<Grid>("Root");
            for(int i=0;i<pages.Length;i++){
                Page(i);
                root.Measure(new Size(446,636));root.Arrange(new Rect(0,0,446,636));root.UpdateLayout();
                var bmp=new RenderTargetBitmap(669,954,144,144,PixelFormats.Pbgra32);
                bmp.Render(root);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
                using(var f=File.Create(System.IO.Path.Combine(directory,pages[i].ToLowerInvariant()+".png")))png.Save(f);
            }
            Dismiss();
            return T("DeviceName").Text+" · "+signal+" · "+(modes==null?0:modes.Count)+" presets";
        }
    }
}
