using System;
using System.IO;
using System.Text;
using System.Xml.Serialization;
using Microsoft.Win32;

namespace StudioBrightness
{
    public class Scene {
        public string Name;
        public int Light, Warm;
        public Scene(){}
        public Scene(string name,int light,int warm) {Name=name;Light=light;Warm=warm;}
        public string Details {get{return Light+"%  ·  "+Preferences.Tint(Warm);}}
    }

    [Serializable]
    public class Preferences {
        public bool Keys=true,Schedule=false;
        public int Start=22*60,End=7*60;
        public Scene[] Scenes=Defaults();
        public static Scene[] Defaults(){return new[]{new Scene("办公",40,0),new Scene("影音",55,0),new Scene("游戏",65,-10),new Scene("深夜",18,45)};}
        public static string Tint(int value){return value==0?"原色":(value>0?"暖 ":"冷 ")+Math.Abs(value);}
        public bool IsNight(int at){return Start<End?(at>=Start&&at<End):(at>=Start||at<End);}
        public static string Clock(int mins){return String.Format("{0:00}:{1:00}",mins/60,mins%60);}
        public static int Parse(string s){
            TimeSpan time;
            return TimeSpan.TryParseExact(s.Trim(),new[]{"h\\:mm","hh\\:mm"},System.Globalization.CultureInfo.InvariantCulture,out time)?(int)time.TotalMinutes:-1;
        }
        public static string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"StudioDisplayControl","preferences.xml");
        public static Preferences Load(){
            try{
                using(var file=File.OpenRead(FileName)){
                    if(file.Length>32768)return new Preferences();
                    var p=(Preferences)new XmlSerializer(typeof(Preferences)).Deserialize(file);
                    if(p.Scenes==null || p.Scenes.Length!=4 || p.Start<0 || p.End<0 || p.Start>=1440 || p.End>=1440 || p.Start==p.End)return new Preferences();
                    var defaults=Defaults();
                    for(int i=0;i<4;i++){
                        var s=p.Scenes[i];
                        if(s==null||s.Light<0||s.Light>100||s.Warm< -100||s.Warm>100)return new Preferences();
                        s.Name=defaults[i].Name;
                    }
                    return p;
                }
            }catch{return new Preferences();}
        }
        public void Save(){
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            string temp=FileName+".new";
            using(var f=File.Create(temp))new XmlSerializer(typeof(Preferences)).Serialize(f,this);
            if(File.Exists(FileName))File.Replace(temp,FileName,null);else File.Move(temp,FileName);
        }
        const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        static string Command{get{return "\""+typeof(Preferences).Assembly.Location+"\" --tray";}}
        public static bool Login{
            get{using(var k=Registry.CurrentUser.OpenSubKey(RunKey))return k!=null && (string)k.GetValue("StudioDisplayControl")==Command;}
            set{using(var k=Registry.CurrentUser.CreateSubKey(RunKey)){
                if(value)k.SetValue("StudioDisplayControl",Command);
                else k.DeleteValue("StudioDisplayControl",false);
            }}
        }
    }
}
