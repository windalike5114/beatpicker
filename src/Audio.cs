using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Beatpicker {
internal sealed class Wav {
    public int Rate,Channels,Frames; public float[][] Pcm;
    public static Wav Read(Stream stream,CancellationToken cancel){
        var r=new BinaryReader(stream,Encoding.ASCII,true);stream.Position=0;
        if(Tag(r)!="RIFF")throw new InvalidDataException("Expected a RIFF WAV file.");
        r.ReadUInt32();if(Tag(r)!="WAVE")throw new InvalidDataException("Missing WAVE header.");
        int format=0,channels=0,rate=0,bits=0,align=0;long start=-1,len=0;
        while(stream.Position+8<=stream.Length){
            string tag=Tag(r);long size=r.ReadUInt32(),pos=stream.Position;
            if(size>stream.Length-pos)throw new InvalidDataException("Truncated WAV chunk.");
            if(tag=="fmt " && size>=16){
                format=r.ReadUInt16();channels=r.ReadUInt16();rate=r.ReadInt32();r.ReadUInt32();align=r.ReadUInt16();bits=r.ReadUInt16();
                if(format==65534 && size>=40){
                    r.ReadUInt16();r.ReadUInt16();r.ReadUInt32();
                    var guid=new Guid(r.ReadBytes(16)).ToString();
                    format=guid=="00000001-0000-0010-8000-00aa00389b71"?1:guid=="00000003-0000-0010-8000-00aa00389b71"?3:0;
                }
            }else if(tag=="data" && start<0){start=pos;len=size;}
            stream.Position=pos+size+(size%2);
            if(start>=0 && format!=0)break;
        }
        if(start<0 || channels<1 || channels>32 || rate<1000 || rate>768000 || align!=channels*(bits/8) || align==0 ||
            !(format==1&&(bits==8||bits==16||bits==24||bits==32) || format==3&&(bits==32||bits==64)))
            throw new InvalidDataException("Unsupported WAV encoding. Use PCM or IEEE float WAV.");
        long count=len/align;
        if(count<1||len%align!=0||count*channels>32000000)throw new InvalidDataException("Invalid or oversized one-shot WAV (32 million channel samples maximum).");
        var w=new Wav{Rate=rate,Channels=channels,Frames=(int)count,Pcm=new float[channels][]};
        for(int c=0;c<channels;c++)w.Pcm[c]=new float[count];
        stream.Position=start;byte[] block=new byte[align*2048];
        for(int offset=0;offset<count;offset+=2048){
            cancel.ThrowIfCancellationRequested();int n=Math.Min(2048,(int)count-offset),pos=0;
            int needed=n*align,got=0;while(got<needed){int k=stream.Read(block,got,needed-got);if(k==0)throw new EndOfStreamException();got+=k;}
            for(int i=0;i<n;i++)for(int c=0;c<channels;c++,pos+=bits/8){
                double x;
                if(format==3)x=bits==32?BitConverter.ToSingle(block,pos):BitConverter.ToDouble(block,pos);
                else if(bits==8)x=(block[pos]-128)/128.0;
                else if(bits==16)x=BitConverter.ToInt16(block,pos)/32768.0;
                else if(bits==24)x=((block[pos]<<8)|(block[pos+1]<<16)|(block[pos+2]<<24))/2147483648.0;
                else x=BitConverter.ToInt32(block,pos)/2147483648.0;
                w.Pcm[c][offset+i]=(float)(double.IsNaN(x)||double.IsInfinity(x)?0:Math.Max(-1,Math.Min(1,x)));
            }
        }
        return w;
    }
    static string Tag(BinaryReader r){return Encoding.ASCII.GetString(r.ReadBytes(4));}
    public Features Analyze(CancellationToken cancel){
        var energy=new float[Frames];double max=0;
        var peaks=new byte[384];
        for(int i=0;i<Frames;i++){
            if((i&16383)==0)cancel.ThrowIfCancellationRequested();
            float a=0;for(int c=0;c<Channels;c++)a=Math.Max(a,Math.Abs(Pcm[c][i]));
            energy[i]=a;max=Math.Max(max,a);int k=(int)((long)i*peaks.Length/Frames);peaks[k]=Math.Max(peaks[k],(byte)Math.Round(a*255));
        }
        int begin=0,end=Frames-1;double threshold=Math.Max(1e-7,max*.009);
        while(begin<Frames-1 && energy[begin]<threshold)begin++;
        while(end>begin && energy[end]<threshold)end--;
        int peak=begin;for(int i=begin+1;i<=end;i++)if(energy[i]>energy[peak])peak=i;
        int span=end-begin+1;
        double[] tone=new double[12];double sum=1e-20,centroid=0;
        const int size=512;int windows=Math.Max(1,Math.Min(64,1+span/256));
        for(int j=0;j<windows;j++){
            cancel.ThrowIfCancellationRequested();
            int first=begin+(int)((long)Math.Max(0,span-size)*j/Math.Max(1,windows-1));
            int best=0;double top=-1;
            for(int c=0;c<Channels;c++){double power=0;for(int k=first;k<Math.Min(end+1,first+size);k++)power+=Pcm[c][k]*Pcm[c][k];if(power>top){top=power;best=c;}}
            var re=new double[size];var im=new double[size];
            for(int k=0;k<size&&first+k<=end;k++)re[k]=Pcm[best][first+k]*(.5-.5*Math.Cos(2*Math.PI*(k+.5)/size));
            Fft(re,im);
            for(int k=1;k<=size/2;k++){
                double hz=(double)k*Rate/size,p=re[k]*re[k]+im[k]*im[k];sum+=p;centroid+=p*hz;
                int b=hz<120?0:hz<350?1:hz<1000?2:hz<3000?3:hz<8000?4:5;tone[b]+=p;
            }
        }
        for(int k=0;k<6;k++)tone[k]=Math.Sqrt(tone[k]/sum);
        tone[6]=Math.Min(1,Math.Log(1+(peak-begin)*1000.0/Rate)/5);
        for(int k=0;k<5;k++){
            int a=begin+(int)((long)span*k/5),b=begin+(int)((long)span*(k+1)/5);double power=0;
            for(int i=a;i<b;i++)power+=energy[i]*energy[i];
            tone[7+k]=Math.Sqrt(power/Math.Max(1,b-a))/Math.Max(max,1e-9);
        }
        return new Features{Version=Features.Revision,Rate=Rate,Channels=Channels,Duration=(double)Frames/Rate,
            Tail=max>1e-7?(end-peak)/(double)Rate:0,Bright=Math.Log(1+centroid/sum),Tone=tone,Peaks=peaks};
    }
    static void Fft(double[] re,double[] im){
        int n=re.Length,j=0;
        for(int i=1;i<n;i++){
            int bit=n>>1;while((j&bit)!=0){j^=bit;bit>>=1;}j^=bit;
            if(i<j){double tmp=re[i];re[i]=re[j];re[j]=tmp;}
        }
        for(int len=2;len<=n;len*=2){
            double angle=-2*Math.PI/len,wr=Math.Cos(angle),wi=Math.Sin(angle);
            for(int first=0;first<n;first+=len){
                double x=1,y=0;
                for(int k=0;k<len/2;k++){
                    int a=first+k,b=a+len/2;double tr=x*re[b]-y*im[b],ti=x*im[b]+y*re[b];
                    re[b]=re[a]-tr;im[b]=im[a]-ti;re[a]+=tr;im[a]+=ti;
                    double next=x*wr-y*wi;y=x*wi+y*wr;x=next;
                }
            }
        }
    }
}
}
