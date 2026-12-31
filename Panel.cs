using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace StudioBrightness
{
    // Discover the actual feature usage. Studio Display and XDR put it in
    // different HID collections, and the length includes unrelated fields.
    public static partial class Panel
    {
        const int Feature = 2, Success = 0x110000;
        const ushort Page = 0x82, Brightness = 0x10;
        public const int Min = 400, Max = 60000;

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_List_SizeW(out int length, ref Guid guid, string id, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_ListW(ref Guid guid, string id, IntPtr buffer, int length, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
            uint mode, uint flags, IntPtr template);
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr desc);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr desc);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr desc, [Out] ushort[] caps);
        [DllImport("hid.dll")]
        static extern int HidP_GetSpecificValueCaps(int type, ushort page, ushort link, ushort usage,
            [Out] byte[] values, ref ushort count, IntPtr desc);
        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_GetFeature(SafeFileHandle h, [In, Out] byte[] data, int length);
        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_SetFeature(SafeFileHandle h, byte[] data, int length);

        const string Prefix = @"\\?\hid#vid_05ac&pid_";
        internal static int Product(string path)
        {
            if (String.IsNullOrEmpty(path) || !path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return 0;
            int pos = Prefix.Length;
            if (path.Length < pos+5 || (path[pos+4]!='&' && path[pos+4]!='#')) return 0;
            switch (path.Substring(pos,4))
            {
                case "1114": return 0x1114; // Studio Display (2022)
                case "1116": return 0x1116; // Studio Display XDR
                case "1118": return 0x1118; // Studio Display (2026), experimental
                default: return 0;
            }
        }

        static string[] Paths()
        {
            Guid guid;
            HidD_GetHidGuid(out guid);
            int size;
            if (CM_Get_Device_Interface_List_SizeW(out size, ref guid, null, 0) != 0 || size <= 0)
                throw new IOException("无法列出 USB 设备");
            IntPtr buffer = Marshal.AllocHGlobal(checked(size * 2));
            try
            {
                if (CM_Get_Device_Interface_ListW(ref guid, null, buffer, size, 0) != 0)
                    throw new IOException("正在重新检测 USB 设备");
                return Marshal.PtrToStringUni(buffer, size).Split(new[]{'\0'},StringSplitOptions.RemoveEmptyEntries);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        internal static bool ValidBrightness(ushort[] caps, byte[] field)
        {
            return caps[1]==0x80 && caps[0]==1 && caps[4]>=5 && caps[4]<=4096 &&
                BitConverter.ToUInt16(field,0)==Page && field[2]!=0 &&
                BitConverter.ToUInt16(field,18)==32 && BitConverter.ToUInt16(field,20)==1 &&
                BitConverter.ToInt32(field,40)==Min && BitConverter.ToInt32(field,44)==Max;
        }

        static bool Descriptor(IntPtr desc, out int length, out byte report)
        {
            var caps=new ushort[32];
            var field=new byte[72];
            ushort count=1;
            length=0; report=0;
            if (HidP_GetCaps(desc,caps)!=Success ||
                HidP_GetSpecificValueCaps(Feature,Page,0,Brightness,field,ref count,desc)!=Success ||
                count!=1 || !ValidBrightness(caps,field)) return false;
            length=caps[4]; report=field[2]; return true;
        }

        static bool HasBrightness(string path)
        {
            using(var h=CreateFile(path,0,3,IntPtr.Zero,3,0,IntPtr.Zero))
            {
                IntPtr desc;
                if(h.IsInvalid || !HidD_GetPreparsedData(h,out desc))return false;
                try { int length; byte report; return Descriptor(desc,out length,out report); }
                finally { HidD_FreePreparsedData(desc); }
            }
        }

        static string Find(string endpoint=null)
        {
            string match=null;
            bool recognized=false;
            foreach(var path in Paths())
            {
                if(Product(path)==0)continue;
                recognized=true;
                if(endpoint==null ? !HasBrightness(path) :
                    path.IndexOf("&"+endpoint+"#",StringComparison.OrdinalIgnoreCase)<0)continue;
                if(match!=null)throw new IOException("检测到多个控制接口，请只连接一台 Studio Display");
                match=path;
            }
            if(match!=null)return match;
            if(recognized)throw new IOException("此 Studio Display 未提供兼容的控制接口");
            throw new FileNotFoundException("请连接显示器的雷雳或 USB 数据线");
        }

        static int Get(SafeFileHandle h, IntPtr desc, byte report, byte[] data)
        {
            data[0]=report;
            if(!HidD_GetFeature(h,data,data.Length))throw new Win32Exception();
            uint value;
            if(data[0]!=report || HidP_GetUsageValue(Feature,Page,0,Brightness,out value,desc,data,data.Length)!=Success ||
                value<Min || value>Max) throw new IOException("亮度超出可调范围，请检查 HDR 和参考模式");
            return (int)value;
        }

        public static int Read() { return Exchange(Find(),null); }
        public static int Set(int target) { return Exchange(Find(),target); }
        internal static int Read(out string path) { path=Find();return Exchange(path,null); }
        internal static int SetFor(string path,int target)
        {
            if(path==null || !String.Equals(Find(),path,StringComparison.OrdinalIgnoreCase))
                throw new IOException("显示器连接已改变，已取消调整");
            return Exchange(path,target);
        }
        static int Exchange(string path,int? target)
        {
            if(target<Min || target>Max)throw new ArgumentOutOfRangeException("target");
            using(var h=CreateFile(path,0xc0000000,3,IntPtr.Zero,3,0,IntPtr.Zero))
            {
                IntPtr desc;
                if(h.IsInvalid || !HidD_GetPreparsedData(h,out desc))throw new Win32Exception();
                try
                {
                    int length;byte report;
                    if(!Descriptor(desc,out length,out report))throw new IOException("亮度接口已改变");
                    var data=new byte[length];
                    int raw=Get(h,desc,report,data);
                    if(!target.HasValue || target.Value==raw)return raw;
                    // Modify the descriptor's brightness field in the original feature report.
                    if(HidP_SetUsageValue(Feature,Page,0,Brightness,(uint)target.Value,desc,data,length)!=Success ||
                       data[0]!=report)throw new IOException("无法构建亮度报告");
                    if(!HidD_SetFeature(h,data,length))throw new Win32Exception();
                    System.Threading.Thread.Sleep(25);
                    raw=Get(h,desc,report,data);
                    if(raw!=target.Value)
                    {
                        System.Threading.Thread.Sleep(160);
                        raw=Get(h,desc,report,data);
                    }
                    return raw;
                }
                finally { HidD_FreePreparsedData(desc); }
            }
        }

        public static int ToRaw(int percent)
        {
            if(percent<0 || percent>100)throw new ArgumentOutOfRangeException("percent");
            return Min + (int)Math.Round((Max-Min)*Math.Pow(percent/100.0,2));
        }
        public static int ToPercent(int raw)
        {
            return (int)Math.Round(100*Math.Sqrt((raw-Min)/(double)(Max-Min)));
        }
    }
}
