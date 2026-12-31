using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
namespace StudioBrightness
{
    public sealed class Video
    {
        public string Source, Name, DevicePath, Key;
        public int Width, Height, Hz, Bits, Flags, Color = -1;
        public bool HasHdr { get { return Color >= 0 && (Flags&24)==16; } }
        public bool Hdr { get { return Color==2 || (Flags&32)!=0; } }
        public bool Sdr {get{return Color==0 && !Hdr;}}
        public List<int> Rates=new List<int>();
        public override string ToString(){return String.Format("{0} {1} {2}x{3}@{4} {5}bpc bits={6:X} color={7} rates={8} {9}",Source,Name,Width,Height,Hz,Bits,Flags,Color,String.Join(",",Rates),DevicePath);}

        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(int flags,out int pathCount,out int modeCount);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(int flags,ref int paths,[Out] byte[] p,ref int modes,[Out] byte[] m,IntPtr topology);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo([In,Out] byte[] data);
        [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(byte[] data);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device,int index,[In,Out] byte[] mode);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string device,byte[] mode,IntPtr window,int flags,IntPtr param);
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateDCW(string driver,string device,string output,IntPtr init);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(IntPtr dc,[Out] ushort[] ramp);
        [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr dc,ushort[] ramp);

        // DISPLAYCONFIG_PATH_INFO (72 bytes), DISPLAYCONFIG_DEVICE_INFO_HEADER (20 bytes).
        byte[] target=new byte[12];
        static int I(byte[] data,int off){return BitConverter.ToInt32(data,off);}
        static void Put(byte[] data,int off,int val){BitConverter.GetBytes(val).CopyTo(data,off);}
        static string S(byte[] data,int off,int length){return Encoding.Unicode.GetString(data,off,length).Split('\0')[0];}
        static byte[] Info(int type,int size,byte[] id,int start)
        {
            byte[] b=new byte[size];Put(b,0,type);Put(b,4,size);
            Buffer.BlockCopy(id,start,b,8,12);return b;
        }
        static byte[] Mode(){var b=new byte[220];b[68]=220;return b;}
        public static List<Video> All(bool rates)
        {
            int n,m;
            if(GetDisplayConfigBufferSizes(2,out n,out m)!=0 || n<1 || n>128 || m<1 || m>512)throw new IOException("无法读取当前桌面");
            byte[] paths=new byte[n*72], modes=new byte[m*64];
            if(QueryDisplayConfig(2,ref n,paths,ref m,modes,IntPtr.Zero)!=0)throw new IOException("显示器连接正在变化");
            var list=new List<Video>();
            for(int j=0;j<n;j++){
                var v=new Video();
                Buffer.BlockCopy(paths,j*72+20,v.target,0,12);
                var src=Info(1,84,paths,j*72);
                var tgt=Info(2,420,v.target,0);
                if(DisplayConfigGetDeviceInfo(src)!=0 || DisplayConfigGetDeviceInfo(tgt)!=0)continue;
                v.Source=S(src,20,64);
                v.Name=S(tgt,36,128);
                v.DevicePath=S(tgt,164,256);
                v.Key=v.Source+":"+BitConverter.ToString(v.target)+":"+v.DevicePath;
                var color=Info(15,36,v.target,0);
                if(DisplayConfigGetDeviceInfo(color)==0){v.Flags=I(color,20);v.Bits=I(color,28);v.Color=I(color,32);}
                var dm=Mode();
                if(!EnumDisplaySettingsW(v.Source,-1,dm))continue;
                v.Width=I(dm,172);v.Height=I(dm,176);v.Hz=I(dm,184);
                if(rates){
                    for(int i=0;i<2048;i++){
                        var candidate=Mode();
                        if(!EnumDisplaySettingsW(v.Source,i,candidate))break;
                        int hz=I(candidate,184);
                        if(I(candidate,172)==v.Width && I(candidate,176)==v.Height && I(candidate,168)==I(dm,168) &&
                          (hz==60 || hz==120 || hz==v.Hz) && !v.Rates.Contains(hz))v.Rates.Add(hz);
                    }
                    v.Rates.Sort();
                }
                list.Add(v);
            }
            return list;
        }
        public static Video Detect(bool rates)
        {
            var all=All(rates);
            var candidates=all.Where(x=>x.Name.IndexOf("Studio Display",StringComparison.OrdinalIgnoreCase)>=0 ||
                (x.Width==5120 && x.Height==2880 && ((x.Name=="" && all.Count==1) || x.DevicePath.IndexOf("#APP",StringComparison.OrdinalIgnoreCase)>=0))).ToList();
            if(candidates.Count!=1 || all.Count(x=>x.Source==candidates[0].Source)!=1)
                throw new IOException("无法单独识别 显示器视频输出");
            return candidates[0];
        }
        public Video Confirm(){
            var now=Detect(false);
            if(now.Key!=Key || now.Width!=Width || now.Height!=Height)throw new IOException("显示器已切换，请重新打开面板");
            return now;
        }
        public void ChangeRate(int hz,bool test)
        {
            Confirm();
            if(!Rates.Contains(hz))throw new IOException("系统未提供此刷新率");
            var dm=Mode();
            if(!EnumDisplaySettingsW(Source,-1,dm))throw new IOException("无法读取刷新率");
            Put(dm,72,0x400000);Put(dm,184,hz);
            if(ChangeDisplaySettingsExW(Source,dm,IntPtr.Zero,2,IntPtr.Zero)!=0||
             (!test && ChangeDisplaySettingsExW(Source,dm,IntPtr.Zero,0,IntPtr.Zero)!=0))
                throw new IOException("Windows 拒绝更换刷新率");
        }
        public void ChangeHdr(bool enabled)
        {
            var now=Confirm();
            if(!now.HasHdr)throw new IOException("当前链路不支持切换 HDR");
            var b=Info(16,24,now.target,0);Put(b,20,enabled?1:0);
            if(DisplayConfigSetDeviceInfo(b)!=0)throw new IOException("Windows 拒绝更改 HDR");
        }
        public ushort[] Ramp(ushort[] write)
        {
            if(write!=null && (write.Length!=768 || !Confirm().Sdr))throw new IOException("仅在 SDR 下支持色温调节");
            var dc=CreateDCW("DISPLAY",Source,null,IntPtr.Zero);
            try {
                var read=new ushort[768];
                if(dc==IntPtr.Zero || (write!=null && !SetDeviceGammaRamp(dc,write)) || !GetDeviceGammaRamp(dc,read) || read[255]<16000)
                    throw new IOException("此显示驱动不支持色温调节");
                return read;
            } finally {if(dc!=IntPtr.Zero)DeleteDC(dc);}
        }
    }
    public sealed class Tone
    {
        Video screen;
        ushort[] baseline,applied;
        public int Value {get; private set;}
        public static bool Matches(ushort[] a,ushort[] b)
        {
            if(a==null || b==null || a.Length!=b.Length)return false;
            for(int i=0;i<a.Length;i++)if(Math.Abs(a[i]-b[i])>350)return false;
            return true;
        }
        public static ushort[] Shift(ushort[] input,int strength)
        {
            if(strength>100 || strength< -100) throw new ArgumentOutOfRangeException();
            var output=new ushort[768];
            for(int c=0;c<3;c++){
                double gain=1-Math.Abs(strength)*0.01*(strength>=0?new[]{0,0.10,0.30}:new[]{0.16,0.06,0})[c];
                for(int i=256*c;i<256*(c+1);i++)output[i]=(ushort)Math.Round(input[i]*gain);
            }
            return output;
        }
        public void Apply(Video v,int strength)
        {
            if(!v.Confirm().Sdr)throw new IOException("当前色彩模式不支持调节色温");
            var actual=v.Ramp(null);
            if(screen==null || screen.Key!=v.Key || !Matches(actual,applied)){
                screen=v;baseline=actual;applied=null;Value=0;
            }
            var request=Shift(baseline,strength);
            var result=v.Ramp(request);
            if(!Matches(result,request)){
                v.Ramp(actual);throw new IOException("显卡拒绝了色温调整");
            }
            applied=result;
            Value=strength;
        }
        public void Restore()
        {
            try {
                if(screen!=null && Value!=0 && screen.Confirm().Sdr && Matches(screen.Ramp(null),applied))
                    screen.Ramp(baseline);
            } finally {screen=null;Value=0;applied=baseline=null;}
        }
    }
}
