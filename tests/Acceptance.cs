using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Beatpicker {
internal static class Acceptance {
    static int checks;
    static void Check(bool v,string name){if(!v)throw new Exception("FAILED: "+name);checks++;Console.WriteLine("PASS  "+name);}
    static string workspace;
    static T Field<T>(object o,string name){return (T)o.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(o);}
    static object Call(object o,string name,params object[] args){return o.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(o,args);}
    static void Pump(){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);}
    static void Wait(Func<bool> ok,string why,int ms=10000){var w=Stopwatch.StartNew();while(!ok()&&w.ElapsedMilliseconds<ms){Pump();Thread.Sleep(4);}if(!ok())throw new Exception("Timeout: "+why);}
    static void Push(Desk d,string name){((Button)d.Window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static void Snap(Desk d,string name){d.Window.UpdateLayout();var bmp=new RenderTargetBitmap((int)d.Window.ActualWidth,(int)d.Window.ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render(d.Window);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));using(var f=File.Create(Path.Combine(workspace,name+".png")))enc.Save(f);}
    static void Tone(string file,double hz,double dur,double pad){
        int rate=22050,n=(int)((dur+2*pad)*rate);Directory.CreateDirectory(Path.GetDirectoryName(file));
        using(var b=new BinaryWriter(File.Create(file))){
            Action<string> tag=s=>b.Write(System.Text.Encoding.ASCII.GetBytes(s));
            tag("RIFF");b.Write(36+2*n);tag("WAVE");tag("fmt ");b.Write(16);b.Write((short)1);b.Write((short)1);b.Write(rate);b.Write(rate*2);b.Write((short)2);b.Write((short)16);tag("data");b.Write(n*2);
            for(int i=0;i<n;i++){double t=i/(double)rate-pad;b.Write((short)(t<0||t>=dur?0:22000*Math.Sin(t*2*Math.PI*hz)*Math.Exp(-4*t/dur)));}
        }
    }
    static void Core(){
        var cats=new Categories(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"categories.tsv"));var kit=Path.Combine(workspace,"fixtures");
        string sn=Path.Combine(kit,"Snares"),hits=Path.Combine(kit,"Hits");Directory.CreateDirectory(sn);Directory.CreateDirectory(hits);
        string a=Path.Combine(sn,"007.wav"),b=Path.Combine(sn,"008.wav"),c=Path.Combine(sn,"009.wav"),u=Path.Combine(hits,"007.wav"),conf=Path.Combine(sn,"Kick03.wav");
        Tone(a,230,.45,0);Tone(b,3800,.45,0);Tone(c,230,.11,0);Tone(u,230,.45,.2);Tone(conf,120,.12,0);
        File.WriteAllText(Path.Combine(kit,"Broken.wav"),"broken");
        using(var db=new Database(Path.Combine(workspace,"test.sqlite3"))){
            db.Source(kit);db.Source(sn);var scanner=new Scanner(db,cats);var roots=db.Sources().ToArray();int pending=0;
            Action<Sample> change=s=>{if(s.State=="Analyzing")pending++;};
            var report=scanner.Run(roots,change,s=>{},CancellationToken.None);var all=db.ReadSamples();var d=all.ToDictionary(s=>s.Path);
            Check(all.Count==6&&report.Analyzed==5&&report.Issues==1&&pending>0,"overlapping sources, incremental publication and corrupt WAV isolation");
            Check(d[a].Kind=="Snare"&&d[u].Kind=="Unclassified"&&d[conf].Kind=="Unclassified","folder inference, generic name and conflicting clues");
            Check(Math.Abs(d[a].F.Tail-d[u].F.Tail)<.002&&Math.Abs(d[a].F.Bright-d[u].F.Bright)<.02,"leading and trailing silence excluded from features");
            var map=Layout.Build(all);Check(map.Points[d[a].Id].X<map.Points[d[b].Id].X&&map.Points[d[a].Id].Y<map.Points[d[c].Id].Y,"controlled brightness right and long tail up");
            Check(map.Points.All(p=>Layout.Build(all.AsEnumerable().Reverse()).Points[p.Key]==p.Value),"layout determinism independent of enumeration");
            var triplet=new List<Sample>();
            foreach(var z in new[]{0,.01,1.0})triplet.Add(new Sample{Id=z.ToString(),Guess="Snare",State="Ready",F=new Features{Bright=1,Tail=.1,Tone=Enumerable.Repeat(z,12).ToArray()}});
            var near=Layout.Build(triplet);var ap=near.Points[triplet[0].Id];Check((ap-near.Points[triplet[1].Id]).Length<(ap-near.Points[triplet[2].Id]).Length,"local timbre differences affect placement within one target region");
            db.Classify(new[]{d[a].Id,d[u].Id},"Clap");db.Star(d[a].Id,true);var stamp=File.GetLastWriteTimeUtc(b);
            Tone(b,950,.45,0);File.SetLastWriteTimeUtc(b,stamp);File.Delete(conf);
            report=scanner.Run(roots,change,s=>{},CancellationToken.None);d=db.ReadSamples().ToDictionary(s=>s.Path);
            Check(report.Analyzed==1&&report.Cached==3&&d[conf].State=="File missing","same-size same-timestamp edits reanalyzed, unchanged cached, missing retained");
            Check(d[a].Kind=="Clap"&&d[u].Kind=="Clap"&&d[a].Star,"manual batch override and favorites survive rescan");
            string dest=Path.Combine(workspace,"chosen.wav");Paths.Export(a,dest,false);
            Check(File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(dest)),"export byte identity");
            try{Paths.Export(b,dest,false);throw new Exception("collision was accepted");}catch(IOException){}
            Check(File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(dest)),"unconfirmed collision preserves destination");
            Check(!Paths.ChooseExport(b,()=>null,n=>Collision.Replace)&&!Paths.ChooseExport(b,()=>dest,n=>Collision.Cancel)&&File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(dest)),"cancel file selection or overwrite leaves existing bytes intact");
            var alternate=Path.Combine(workspace,"alternate.wav");var choices=new Queue<string>(new[]{dest,alternate});Check(Paths.ChooseExport(b,choices.Dequeue,n=>Collision.Rename)&&File.ReadAllBytes(b).SequenceEqual(File.ReadAllBytes(alternate))&&File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(dest)),"choose a different output name on collision");
            Paths.Export(b,dest,true);Check(File.ReadAllBytes(b).SequenceEqual(File.ReadAllBytes(dest)),"confirmed overwrite copies the original bytes");
        }
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
    static void AnswerReplace(int id){Task.Run(()=>{var watch=Stopwatch.StartNew();while(watch.ElapsedMilliseconds<4000){var h=FindWindow("#32770","Replace candidate");if(h!=IntPtr.Zero){PostMessage(h,0x111,new IntPtr(id),IntPtr.Zero);return;}Thread.Sleep(8);}});}
    static bool KeyPress(Desk d,UIElement target,Key key){
        target.Focus();Keyboard.Focus(target);var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(d.Window),0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};target.RaiseEvent(e);return e.Handled;
    }
    delegate bool ChildVisitor(IntPtr h,IntPtr l);
    [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr h,ChildVisitor visitor,IntPtr l);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")]static extern int GetDlgCtrlID(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,System.Text.StringBuilder text,int capacity);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SendMessage(IntPtr h,uint msg,IntPtr w,string text);
    static void RealPack(string path){
        var home=Path.Combine(workspace,"external-profile");var d=new Desk(home);
        d.Window.ShowInTaskbar=false;d.Window.ShowActivated=false;d.Window.Show();Pump();
        Call(d,"AddRoot",path,false);var surface=Field<Surface>(d,"surface");var session=Field<Session>(d,"session");
        Wait(()=>!Field<bool>(d,"scanning")&&surface.Visible.Count>=3,"real WAV import");var files=surface.Visible.Where(s=>s.State=="Ready").Take(3).ToArray();
        Check(files.Length==3&&files.All(s=>s.Kind=="Snare"),"real sample folder imports and classifies three 808 snares");
        Push(d,"Wall");foreach(var s in files){
            surface.Click(s,false);Wait(()=>Field<CancellationTokenSource>(d,"request")==null,"real WAV audition");Check(session.Last==s.Id,"actual audio output accepted "+s.Name);Push(d,"Plus");
        }
        var chosen=files[1];Call(d,"SelectSample",chosen);KeyPress(d,surface,Key.D1);Wait(()=>session.Last==files[0].Id,"compare another candidate");
        var output=Path.Combine(workspace,"real-snare-export.wav");
        var dialog=Task.Run(()=>{
            string caption="Use this sound — "+chosen.Name;IntPtr h=IntPtr.Zero;var wait=Stopwatch.StartNew();
            while(h==IntPtr.Zero&&wait.ElapsedMilliseconds<7000){h=FindWindow("#32770",caption);Thread.Sleep(15);}
            if(h==IntPtr.Zero)throw new Exception("Save dialog unavailable.");
            IntPtr edit=IntPtr.Zero,save=IntPtr.Zero;
            while((edit==IntPtr.Zero||save==IntPtr.Zero)&&wait.ElapsedMilliseconds<6500){
                EnumChildWindows(h,(child,l)=>{
                    int control=GetDlgCtrlID(child);var cls=new System.Text.StringBuilder(64);GetClassName(child,cls,64);
                    if(control==1001&&cls.ToString()=="Edit")edit=child;
                    if(control==1&&cls.ToString()=="Button")save=child;
                    return true;
                },IntPtr.Zero);
                Thread.Sleep(20);
            }
            if(edit==IntPtr.Zero||save==IntPtr.Zero){PostMessage(h,0x10,IntPtr.Zero,IntPtr.Zero);throw new Exception("Save controls unavailable.");}
            SendMessage(edit,0x000C,IntPtr.Zero,output);PostMessage(save,0x00F5,IntPtr.Zero,IntPtr.Zero);
            var dismiss=Stopwatch.StartNew();while(IsWindow(h)&&dismiss.ElapsedMilliseconds<6000)Thread.Sleep(40);
            if(IsWindow(h)){PostMessage(h,0x10,IntPtr.Zero,IntPtr.Zero);throw new Exception("Save dialog did not close.");}


        });
        Push(d,"Use");dialog.GetAwaiter().GetResult();
        Check(File.Exists(output)&&File.ReadAllBytes(chosen.Path).SequenceEqual(File.ReadAllBytes(output))&&session.Last!=chosen.Id,"Use this sound exports the selected real WAV byte-for-byte after auditioning another slot");
        d.Window.Close();Pump();
    }


    static void Interface(string external){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());string home=Path.Combine(workspace,"profile");var desk=new Desk(home);desk.Window.ShowActivated=false;desk.Window.ShowInTaskbar=false;desk.Window.Show();Pump();
        Push(desk,"Demo");var surf=Field<Surface>(desk,"surface");var sess=Field<Session>(desk,"session");
        var watch=Stopwatch.StartNew();Wait(()=>!Field<bool>(desk,"scanning")&&surf.Visible.Count==56&&surf.Map.Points.Count==112,"demo import / map",20000);
        Console.WriteLine("Demo extract + scan + map: "+watch.ElapsedMilliseconds+" ms");
        var idx=Field<Dictionary<string,Sample>>(desk,"index");var s=surf.Visible.ToArray();
        Check(idx.Count==112&&surf.Visible.Count==56,"optional generated demo WAVs scanned through normal UI");
        // A real drop event from the map, followed by seven add-button actions in the wave wall.
        var card=(Border)((UniformGrid)desk.Window.FindName("Slots")).Children[0];
        var drop=(DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{new DataObject("Beatpicker.Sample",s[0].Id),DragDropKeyStates.None,DragDropEffects.Copy,card,new Point(5,5)},null);
        drop.RoutedEvent=DragDrop.DropEvent;card.RaiseEvent(drop);Push(desk,"Wall");for(int i=1;i<8;i++){Call(desk,"SelectSample",s[i]);Push(desk,"Plus");}
        Check(sess.Slots.SequenceEqual(s.Take(8).Select(x=>x.Id)),"map drop and wall add fill the same eight fixed slots");
        Call(desk,"Assign",s[0].Id,4);Check(sess.Slots.Distinct().Count()==8&&sess.Slots[0]==s[0].Id,"duplicate add locates the existing slot");
        var old=sess.Slots.ToArray();
        AnswerReplace(2);Call(desk,"Assign",s[8].Id,2);Check(old.SequenceEqual(sess.Slots),"cancel ninth sample preserves all eight slots");
        AnswerReplace(1);Call(desk,"Assign",s[8].Id,2);Check(sess.Slots[2]==s[8].Id&&sess.Slots[3]==old[3],"replace slot 3 preserves the other slot numbers");
        Call(desk,"Remove",1);Check(sess.Slots[1]==null&&sess.Slots[2]==s[8].Id,"empty slot does not renumber later candidates");
        Call(desk,"SelectSample",s[0]);Push(desk,"Star");Call(desk,"Classify","Clap");var chosen=sess.Selected;
        // Use the actual audio endpoint when available. No mocked history entries.
        Call(desk,"Audition",s[1],false);Call(desk,"Audition",s[2],false);Call(desk,"Audition",s[3],false);
        Wait(()=>Field<CancellationTokenSource>(desk,"request")==null,"decode completion");
        if(sess.History.FirstOrDefault()==s[3].Id){
            Check(sess.History.Count==1&&sess.Selected==chosen,"latest request wins; audition does not change export selection");
            surf.Focus();Keyboard.Focus(surf);long keyStart=Stopwatch.GetTimestamp();KeyPress(desk,surf,Key.D3);Wait(()=>sess.Last==s[8].Id,"slot three shortcut");
            Console.WriteLine("Cached 3 key to successful output submission including UI: "+((Field<Device>(desk,"device").StartedAt-keyStart)*1000.0/Stopwatch.Frequency).ToString("0.0")+" ms");
            Check(((TextBlock)desk.Window.FindName("PlayingName")).Text==s[8].Name,"slot 3 and bottom transport agree");
            var search=(TextBox)desk.Window.FindName("Search");bool intercepted=KeyPress(desk,search,Key.D1);search.Text="12";Pump();
            Check(!intercepted&&sess.Last==s[8].Id&&search.Text=="12","numeric shortcuts leave focused search input alone");search.Clear();
            var timings=new List<double>();for(int i=0;i<22;i++){int pos=(i%2==0)?2:3;long start=Stopwatch.GetTimestamp();KeyPress(desk,surf,(Key)((int)Key.D1+pos));Wait(()=>Field<CancellationTokenSource>(desk,"request")==null,"history");timings.Add((Field<Device>(desk,"device").StartedAt-start)*1000.0/Stopwatch.Frequency);}timings.Sort();Console.WriteLine("22 warm switches, event to device submission: median "+timings[11].ToString("0.0")+" ms, p95 "+timings[20].ToString("0.0")+" ms, max "+timings[21].ToString("0.0")+" ms");
            Check(sess.History.Count==20,"20 successful auditions retained");Push(desk,"Prev");Wait(()=>Field<CancellationTokenSource>(desk,"request")==null,"previous");
        }else{
            Console.WriteLine("AUDIO ENDPOINT UNAVAILABLE: "+((TextBlock)desk.Window.FindName("Notice")).Text);
            Check(sess.History.Count==0,"failed output is excluded from audition history");
        }
        Call(desk,"SelectSample",s[8]);Push(desk,"Hex");Pump();Snap(desk,"hex-map");Push(desk,"Wall");Pump();Snap(desk,"wave-wall");
        var before=surf.Map.Points[s[8].Id];var selection=sess.Selected;var last=sess.Last;var searchBox=(TextBox)desk.Window.FindName("Search");searchBox.Text="no matching filename";Push(desk,"Hex");Check(surf.Visible.Count==0&&surf.Map.Points[s[8].Id]==before&&sess.Slots[2]==s[8].Id&&sess.Selected==selection&&sess.Last==last,"filtered view switch preserves map coordinates, selection, transport identity and slots");searchBox.Clear();
        var slots=sess.Slots.ToArray();desk.Window.Close();Pump();var restored=new Desk(home);restored.Window.ShowActivated=false;restored.Window.ShowInTaskbar=false;restored.Window.Show();
        Wait(()=>!Field<bool>(restored,"scanning"),"restart rescan");var rs=Field<Session>(restored,"session");var ri=Field<Dictionary<string,Sample>>(restored,"index");
        Check(rs.Slots.SequenceEqual(slots)&&ri[chosen].Star&&ri[chosen].Kind=="Clap"&&rs.History.SequenceEqual(sess.History),"reopen restores slots, holes, favorites, manual category and history");
        restored.Window.Close();if(external!=null)RealPack(external);app.Shutdown();
    }
    [STAThread]public static int Main(string[] args){try{
        workspace=Path.Combine(Path.GetFullPath(args[0]),"accept-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(workspace);Console.WriteLine(workspace);
        Core();Interface(args.Length>1?Path.GetFullPath(args[1]):null);Console.WriteLine(checks+" checks passed");return 0;
    }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}

}







