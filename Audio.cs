using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.IO;

namespace StudioBrightness
{
    public sealed class Sound
    {
        public int Level;
        public bool Muted;
        public string Id;
        public string Name;
        public bool Default;
        public override string ToString(){return Name+" "+Level+"% mute="+Muted+" primary="+Default;}
    }
    public static class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDevices {}
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnum {
            void EnumAudioEndpoints(int flow,int state,out ICollection collection);
            void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IDevice device);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICollection {void GetCount(out int n);void Item(int i,out IDevice device);}
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice {
            void Activate(ref Guid iid,int context,IntPtr args,[MarshalAs(UnmanagedType.IUnknown)] out object endpoint);
            void OpenPropertyStore(int mode,out IProperties properties);
            void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Key {public Guid format;public int pid;}
        [StructLayout(LayoutKind.Explicit,Size=24)]
        struct Prop {[FieldOffset(0)]public short type;[FieldOffset(8)]public IntPtr data;}
        [DllImport("ole32.dll")]static extern int PropVariantClear(ref Prop prop);
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IProperties {void GetCount();void GetAt();void GetValue(ref Key key,out Prop value);}
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume {
            void Register();void Unregister();void ChannelCount();void SetDb();
            void SetMasterVolumeLevelScalar(float level,ref Guid ctx);
            void GetDb();void GetMasterVolumeLevelScalar(out float level);
            void SetChannelDb();void SetChannel();void GetChannelDb();void GetChannel();
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute,ref Guid ctx);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
        static void Free(object obj){if(obj!=null)Marshal.ReleaseComObject(obj);}
        static string Property(IProperties store,string guid,int id){
            Key key=new Key {format=new Guid(guid),pid=id};Prop result;
            store.GetValue(ref key,out result);
            try{return result.type==31?Marshal.PtrToStringUni(result.data):"";}finally{PropVariantClear(ref result);}
        }
        // Always enumerate by data flow and exact hardware interface name. Never use the system default as fallback.
        public static Sound Access(bool mic,string expected,int? level,bool? muted)
        {
            var api=(IEnum)new MMDevices();
            ICollection collection=null;IDevice chosen=null,main=null;object volume=null;
            try {
                int flow=mic?1:0,count;
                api.EnumAudioEndpoints(flow,1,out collection);
                collection.GetCount(out count);
                string name=null,defaultId="";
                try{api.GetDefaultAudioEndpoint(flow,1,out main);main.GetId(out defaultId);}catch(COMException){}
                for(int i=0;i<count;i++){
                    IDevice d=null;IProperties store=null;
                    try{
                        collection.Item(i,out d);
                        d.OpenPropertyStore(0,out store);
                        string hardware=Property(store,"026E516E-B814-414B-83CD-856D6FEF4822",2);
                        string label=Property(store,"A45C254E-DF1C-4EFD-8020-67D146A850E0",14);
                        if(!String.Equals(hardware,"Studio Display Audio",StringComparison.OrdinalIgnoreCase) &&
                           !label.EndsWith("(Studio Display Audio)",StringComparison.OrdinalIgnoreCase))continue;
                        if(chosen!=null)throw new IOException("检测到多台显示器音频设备");
                        name=label;chosen=d;d=null;
                    }catch(COMException){}finally{Free(store);Free(d);}
                }
                if(chosen==null)throw new IOException("未找到 Studio Display 音频");
                string id;chosen.GetId(out id);
                if((level.HasValue||muted.HasValue) && expected!=id)throw new IOException("音频设备已改变，请重试");
                var iid=typeof(IVolume).GUID;var context=Guid.Empty;
                chosen.Activate(ref iid,23,IntPtr.Zero,out volume);
                var endpoint=(IVolume)volume;
                if(level.HasValue){
                    if(level<0||level>100)throw new ArgumentOutOfRangeException("level");
                    endpoint.SetMasterVolumeLevelScalar(level.Value/100f,ref context);
                }
                if(muted.HasValue)endpoint.SetMute(muted.Value,ref context);
                float scalar;bool mute;
                endpoint.GetMasterVolumeLevelScalar(out scalar);endpoint.GetMute(out mute);
                return new Sound {Level=(int)Math.Round(scalar*100),Muted=mute,Name=name,Id=id,Default=defaultId==id};
            } finally {Free(volume);Free(chosen);Free(main);Free(collection);Free(api);}
        }
        public static Sound Read(bool mic) {return Access(mic,null,null,null);}
    }
}
