using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Beatpicker {
internal sealed class Clip {
    public byte[] Bytes;public long Stamp,Size;public double Seconds {get{return Bytes.Length/176400.0;}}
    public static Clip Load(string path,CancellationToken cancel){
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            var w=Wav.Read(stream,cancel);
            int frames=(int)Math.Ceiling(w.Frames*44100.0/w.Rate);
            if(frames>16000000)throw new InvalidDataException("WAV exceeds the preview buffer for one-shot samples.");
            byte[] pcm=new byte[frames*4];
            for(int i=0;i<frames;i++){
                if((i&8191)==0)cancel.ThrowIfCancellationRequested();
                double source=(double)i*w.Rate/44100;int a=Math.Min(w.Frames-1,(int)source),b=Math.Min(w.Frames-1,a+1);
                for(int ch=0;ch<2;ch++){
                    double value=0;int used=0;
                    for(int c=w.Channels==1?0:ch;c<w.Channels;c+=2){value+=w.Pcm[c][a]+(source-a)*(w.Pcm[c][b]-w.Pcm[c][a]);used++;}
                    short n=(short)Math.Round(32767*value/Math.Max(1,used));int j=4*i+ch*2;pcm[j]=(byte)n;pcm[j+1]=(byte)(n>>8);
                }
            }
            return new Clip{Bytes=pcm,Size=stream.Length,Stamp=File.GetLastWriteTimeUtc(path).Ticks};
        }
    }
}
internal sealed class ClipCache {
    sealed class Item {public string Hash;public Clip Clip;public long Use;}
    readonly Dictionary<string,Item> items=new Dictionary<string,Item>();long clock;
    HashSet<string> preferred=new HashSet<string>();
    public void Prefer(IEnumerable<string> ids){lock(items){preferred=new HashSet<string>(ids.Where(id=>id!=null));}}
    public Clip Get(Sample s,CancellationToken token){
        var file=new FileInfo(s.Path);if(!file.Exists)throw new FileNotFoundException("File missing",s.Path);
        lock(items){Item hit;if(items.TryGetValue(s.Id,out hit)&&hit.Hash==s.Hash&&hit.Clip.Size==file.Length&&hit.Clip.Stamp==file.LastWriteTimeUtc.Ticks){hit.Use=++clock;return hit.Clip;}}
        var clip=Clip.Load(s.Path,token);token.ThrowIfCancellationRequested();
        lock(items){
            items[s.Id]=new Item{Hash=s.Hash,Clip=clip,Use=++clock};
            while(items.Count>1 && (items.Count>12 || items.Values.Sum(x=>(long)x.Clip.Bytes.Length)>64*1024*1024))items.Remove(items.OrderBy(x=>preferred.Contains(x.Key)).ThenBy(x=>x.Value.Use).First().Key);
        }
        return clip;
    }
}
internal sealed class Device:IDisposable {
    [StructLayout(LayoutKind.Sequential,Pack=2)]struct Format{public ushort Tag,Channels;public uint Rate,Speed;public ushort Align,Bits,Extra;}
    [StructLayout(LayoutKind.Sequential)]struct Header{public IntPtr Data;public uint Length,Recorded;public IntPtr User;public uint Flags,Loops;public IntPtr Next,Reserved;}
    const string Lib="winmm.dll";
    [DllImport(Lib)]static extern int waveOutOpen(out IntPtr h,uint id,ref Format format,IntPtr callback,IntPtr instance,uint flags);
    [DllImport(Lib)]static extern int waveOutPrepareHeader(IntPtr h,IntPtr hdr,uint size);
    [DllImport(Lib)]static extern int waveOutWrite(IntPtr h,IntPtr hdr,uint size);
    [DllImport(Lib)]static extern int waveOutReset(IntPtr h);
    [DllImport(Lib)]static extern int waveOutUnprepareHeader(IntPtr h,IntPtr hdr,uint size);
    [DllImport(Lib)]static extern int waveOutClose(IntPtr h);
    [DllImport(Lib)]static extern int waveOutSetVolume(IntPtr h,uint volume);
    [DllImport(Lib,CharSet=CharSet.Unicode)]static extern int waveOutGetErrorTextW(int err,System.Text.StringBuilder text,uint length);
    sealed class Packet {public IntPtr Header;public GCHandle Data;public int Serial;}
    const int PacketBytes=2640; // 15 ms of stereo PCM at 44.1 kHz.
    readonly object gate=new object();
    readonly AutoResetEvent wake=new AutoResetEvent(false);
    readonly Queue<Packet> queue=new Queue<Packet>();
    static readonly uint size=(uint)Marshal.SizeOf(typeof(Header));
    Thread feeder;IntPtr handle;Clip active;int cursor,serial;bool closed;
    public readonly Stopwatch Clock=new Stopwatch();public double Duration;public long StartedAt;
    public string OutputError {get;private set;}
    public bool Done {get{lock(gate){return active==null;}}}
    static void Check(int rc){if(rc!=0){var text=new System.Text.StringBuilder(256);waveOutGetErrorTextW(rc,text,256);throw new IOException("Audio output: "+text.ToString());}}
    public void Volume(double value){lock(gate){SetLevel(value);}}
    void SetLevel(double value){if(handle!=IntPtr.Zero){uint n=(uint)Math.Round(Math.Max(0,Math.Min(1,value))*65535);waveOutSetVolume(handle,n|(n<<16));}}
    void EnsureOpen(){
        if(handle!=IntPtr.Zero)return;
        var f=new Format{Tag=1,Channels=2,Rate=44100,Speed=176400,Align=4,Bits=16};
        Check(waveOutOpen(out handle,0xffffffff,ref f,wake.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,0x50000));
        feeder=new Thread(Feed){IsBackground=true,Name="beatpicker audio",Priority=ThreadPriority.AboveNormal};feeder.Start();
    }
    void Submit(){
        int length=Math.Min(PacketBytes,active.Bytes.Length-cursor);
        var packet=new Packet{Serial=serial};bool ready=false;
        try{
            packet.Data=GCHandle.Alloc(active.Bytes,GCHandleType.Pinned);packet.Header=Marshal.AllocHGlobal((int)size);
            Marshal.StructureToPtr(new Header{Data=IntPtr.Add(packet.Data.AddrOfPinnedObject(),cursor),Length=(uint)length},packet.Header,false);
            Check(waveOutPrepareHeader(handle,packet.Header,size));ready=true;Check(waveOutWrite(handle,packet.Header,size));
        }catch{if(ready)waveOutUnprepareHeader(handle,packet.Header,size);Free(packet);throw;}
        queue.Enqueue(packet);cursor+=length;
    }
    static void Free(Packet p){if(p.Header!=IntPtr.Zero)Marshal.FreeHGlobal(p.Header);if(p.Data.IsAllocated)p.Data.Free();}
    void Collect(){
        while(queue.Count>0){
            var p=queue.Peek();if((((Header)Marshal.PtrToStructure(p.Header,typeof(Header))).Flags&1)==0)break;
            Check(waveOutUnprepareHeader(handle,p.Header,size));queue.Dequeue();Free(p);Monitor.PulseAll(gate);
        }
    }
    void Feed(){
        while(true){
            lock(gate){
                if(closed)return;
                try{
                    Collect();
                    if(active!=null){
                        while(cursor<active.Bytes.Length&&queue.Count<2)Submit();
                        if(cursor>=active.Bytes.Length && !queue.Any(p=>p.Serial==serial))active=null;
                    }
                }catch(Exception ex){OutputError=ex.Message;active=null;}
            }
            wake.WaitOne(50);
        }
    }
    public void Play(Clip clip,double volume){
        lock(gate){
            EnsureOpen();Collect();active=null;
            // Retire submitted audio naturally. Short packets bound the outgoing tail.
            // A new audition never waits for a synchronous device reset.
            var wait=Stopwatch.StartNew();
            while(queue.Count>=3){Monitor.Wait(gate,15);Collect();if(wait.ElapsedMilliseconds>250)throw new IOException("Audio output did not accept a new buffer.");}
            serial++;active=clip;cursor=0;OutputError=null;SetLevel(volume);
            try{Submit();}catch{active=null;throw;}
            StartedAt=Stopwatch.GetTimestamp();Duration=clip.Seconds;Clock.Restart();wake.Set();
        }
    }
    public void Stop(){lock(gate){serial++;active=null;Clock.Reset();wake.Set();}}
    public void Dispose(){
        lock(gate){closed=true;active=null;Clock.Reset();wake.Set();}
        if(feeder!=null)feeder.Join();
        lock(gate){if(handle!=IntPtr.Zero){waveOutReset(handle);Collect();waveOutClose(handle);handle=IntPtr.Zero;}}
        wake.Dispose();
    }
}
}


