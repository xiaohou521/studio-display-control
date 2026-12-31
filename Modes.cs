using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace StudioBrightness
{
    public sealed class Reference
    {
        public int Index;
        public string Name;
        public bool General
        {
            get
            {
                foreach (string name in new[]{"Apple Display","Apple XDR Display","Apple 显示器","Apple XDR 显示器"})
                    if (Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
        }
        public override string ToString() { return Name; }
    }

    public static partial class Panel
    {
        const ushort Presets = 0xff20;
        [DllImport("hid.dll")] static extern int HidP_SetUsageValue(int type,ushort page,ushort link,ushort usage,uint value,IntPtr desc,[In,Out] byte[] data,int length);
        [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int type,ushort page,ushort link,ushort usage,out uint value,IntPtr desc,byte[] data,int length);
        [DllImport("hid.dll")] static extern int HidP_GetUsageValueArray(int type,ushort page,ushort link,ushort usage,[Out] byte[] values,ushort size,IntPtr desc,byte[] data,int length);
        static void Guard(bool ok) { if(!ok) throw new IOException("无法验证此显示器的参考模式接口"); }

        sealed class ModePort : IDisposable
        {
            SafeFileHandle handle;
            IntPtr desc;
            int length;
            public ModePort()
            {
                handle=CreateFile(Find("mi_06&col02"),0xc0000000,3,IntPtr.Zero,3,0,IntPtr.Zero);
                try {
                    if(handle.IsInvalid || !HidD_GetPreparsedData(handle,out desc)) throw new Win32Exception();
                    ushort[] caps=new ushort[32];
                    Guard(HidP_GetCaps(desc,caps)==Success && caps[1]==0xff00 && caps[0]==2);
                    length=caps[4];
                    Guard(length>=1024 && length<=16384);
                    Validate(3,3,4);
                    Validate(4,4,4);
                    Validate(6,5,1);
                    Validate(8,5,256);
                } catch {Dispose();throw;}
            }
            void Validate(ushort usage,int report,int size)
            {
                ushort count=1;var info=new byte[72];
                Guard(HidP_GetSpecificValueCaps(2,Presets,0,usage,info,ref count,desc)==Success &&
                    count==1 && info[2]==report && BitConverter.ToUInt16(info,18)==8 && BitConverter.ToUInt16(info,20)==size);
            }
            public void Dispose()
            {
                if(desc!=IntPtr.Zero) HidD_FreePreparsedData(desc);
                desc=IntPtr.Zero;
                handle.Dispose();
            }
            byte[] Fetch(byte id)
            {
                var b=new byte[length];b[0]=id;
                if(!HidD_GetFeature(handle,b,length)) throw new Win32Exception();
                Guard(b[0]==id);
                return b;
            }
            int ReadNumber(byte[] data,ushort usage)
            {
                uint v;
                Guard(HidP_GetUsageValue(2,Presets,0,usage,out v,desc,data,length)==Success);
                return checked((int)v);
            }
            public int Current() {return ReadNumber(Fetch(3),3);}
            void SetIndex(ushort usage,int index)
            {
                Guard(index>=0 && index<32 && (usage==3||usage==4));
                var data=new byte[length];
                data[0]=(byte)usage;
                Guard(HidP_SetUsageValue(2,Presets,0,usage,(uint)index,desc,data,length)==Success);
                Guard(data[0]==usage && ReadNumber(data,usage)==index);
                if(!HidD_SetFeature(handle,data,length)) throw new Win32Exception();
            }
            public Reference Describe(int index)
            {
                // Usage 4 moves only the catalogue cursor. Usage 3 changes the image.
                SetIndex(4,index);
                var b=Fetch(5);
                if(ReadNumber(b,6)==0) return null;
                var text=new byte[256];
                Guard(HidP_GetUsageValueArray(2,Presets,0,8,text,256,desc,b,length)==Success);
                string name=Encoding.Unicode.GetString(text).Split('\0')[0].Trim();
                if(name.Length==0 || name.Length>120) throw new IOException("参考模式名称无效");
                return new Reference {Name=name,Index=index};
            }
            public void Activate(Reference mode)
            {
                var descriptor=Describe(mode.Index);
                Guard(descriptor!=null && descriptor.Name==mode.Name);
                SetIndex(3,mode.Index);
            }
        }
        public static List<Reference> Catalog()
        {
            using(var port=new ModePort()){
                var list=new List<Reference>();
                for(int i=0;i<32;i++){
                    Reference mode=port.Describe(i);
                    if(mode==null) break;
                    list.Add(mode);
                }
                return list;
            }
        }
        public static int CurrentMode() { using(var port=new ModePort())return port.Current(); }
        internal static void Activate(Reference mode) {using(var port=new ModePort())port.Activate(mode);}
    }
}
