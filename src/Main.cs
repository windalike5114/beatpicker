using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using System.IO.Compression;
using Forms=System.Windows.Forms;
namespace Beatpicker {
internal static class Program {
    [STAThread]static void Main(){
        bool owner;using(var mutex=new Mutex(true,@"Local\BeatpickerStudioV1",out owner)){
            if(!owner){MessageBox.Show("Beatpicker is already open.","beatpicker");return;}
            try{var app=new Application();var desk=new Desk(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"beatpicker","Library"));
                app.Run(desk.Window);}
            catch(Exception ex){MessageBox.Show(ex.Message,"beatpicker",MessageBoxButton.OK,MessageBoxImage.Error);}
        }
    }
}
internal sealed partial class Desk {
    public readonly Window Window;readonly Database db;readonly Categories cats;readonly string home;
    readonly Dictionary<string,Sample> index=new Dictionary<string,Sample>();
    readonly Session session=new Session();readonly Surface surface=new Surface{Focusable=true};readonly Strip strip=new Strip();
    readonly CancellationTokenSource life=new CancellationTokenSource();
    readonly ClipCache cache=new ClipCache();readonly Device device=new Device();
    readonly ConcurrentQueue<Sample> changes=new ConcurrentQueue<Sample>();
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly DispatcherTimer timer=new DispatcherTimer();List<string> roots;string source,category="All",query="",scanStatus,summary;
    bool favorites,scanning,requested,closed,mapDirty=true,mapBusy,viewDirty=true,syncScroll;
    long mapRevision;DateTime nextMap=DateTime.MinValue;Task scanTask;CancellationTokenSource request;
    int generation;List<string> previous;int previousIndex,flash=-1;DateTime flashUntil;
    T N<T>(string name)where T:FrameworkElement{return (T)Window.FindName(name);}
    void On(string name,Action act){N<Button>(name).Click+=(o,e)=>act();}
    Button Button(string text,Action act,string tip=null,bool bare=false){
        var b=new Button{Content=text,ToolTip=tip};if(bare)b.Style=(Style)Window.FindResource("bare");if(act!=null)b.Click+=(o,e)=>act();return b;
    }
    void Msg(string s){N<TextBlock>("Notice").Text=s;N<TextBlock>("Notice").ToolTip=s;}
    Sample Find(string id){Sample s;return id!=null && index.TryGetValue(id,out s)?s:null;}
    void Accent(Button b,bool on){b.Background=Ink.B(on?"#3C2B20":"#252627");b.Foreground=Ink.B(on?"#FFB780":"#D1CFC9");b.BorderBrush=Ink.B(on?"#835435":"#393A3A");}
    static string Leaf(string root){var name=Path.GetFileName(root.TrimEnd('\\','/'));return string.IsNullOrEmpty(name)?root:name;}
    string SourceOf(Sample s){var r=roots.Where(p=>Paths.Inside(s.Path,p)).OrderByDescending(p=>p.Length).FirstOrDefault();if(r==null)return s.Folder;var folder=Path.GetDirectoryName(s.Path);return Leaf(r)+(folder.Length>r.Length?"  /  "+folder.Substring(r.Length).TrimStart(Path.DirectorySeparatorChar):"");}
    public Desk(string home){
        this.home=home;Directory.CreateDirectory(home);db=new Database(Path.Combine(home,"samples.sqlite3"));
        cats=new Categories(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"categories.tsv"));
        using(var x=Assembly.GetExecutingAssembly().GetManifestResourceStream("Beatpicker.Main.xaml"))Window=(Window)XamlReader.Load(x);
        foreach(var s in db.ReadSamples())index[s.Id]=s;roots=db.Sources();
        var saved=db.Get("slots");if(saved!=null){string[] slots=json.Deserialize<string[]>(saved);Array.Copy(slots,session.Slots,Math.Min(8,slots.Length));}
        saved=db.Get("history");if(saved!=null)session.History.AddRange(json.Deserialize<string[]>(saved).Take(20));
        cache.Prefer(session.Slots);session.Last=session.History.FirstOrDefault();session.Selected=db.Get("selected");
        surface.Hex=db.Get("view")!="wall";category=db.Get("category")??"All";if(category!="All"&&!cats.Names.Contains(category))category="All";
        surface.Session=session;surface.Kind=category;N<Border>("SurfaceHost").Child=surface;N<Border>("PlayerWave").Child=strip;
        surface.Changed=SyncScroll;surface.Click=Pick;surface.Menu=s=>{if(!surface.Batch.Contains(s.Id))SelectSample(s);Actions(surface);};
        N<ScrollBar>("WallScroll").ValueChanged+=(o,e)=>{if(!syncScroll){surface.Scroll=e.NewValue;surface.InvalidateVisual();}};
        On("AddFolder",Add);On("FirstFolder",Add);On("Demo",Demo);On("Rescan",StartScan);
        On("History",()=>ShowHistory(N<Button>("History")));On("Hex",()=>SetView(true));On("Wall",()=>SetView(false));
        On("ZoomIn",()=>surface.Magnify(1.2,null));On("ZoomOut",()=>surface.Magnify(1/1.2,null));On("Fit",surface.Reset);
        On("Plus",()=>Assign(session.Selected,-1));On("Star",ToggleStar);On("More",()=>Actions(N<Button>("More")));On("Use",Export);
        On("Play",TogglePlay);On("Prev",Previous);
        N<TextBox>("Search").TextChanged+=(o,e)=>{query=N<TextBox>("Search").Text.Trim();N<TextBlock>("SearchHint").Visibility=query.Length==0?Visibility.Visible:Visibility.Hidden;surface.Scroll=0;UpdateView();};
        double vol;if(double.TryParse(db.Get("volume"),NumberStyles.Float,CultureInfo.InvariantCulture,out vol))N<Slider>("Volume").Value=vol;
        VolumeLabel();N<Slider>("Volume").ValueChanged+=(o,e)=>{device.Volume(e.NewValue);VolumeLabel();};
        Window.SizeChanged+=(o,e)=>{((ColumnDefinition)Window.FindName("LibraryColumn")).Width=new GridLength(e.NewSize.Width<1080?135:168);((ColumnDefinition)Window.FindName("CandidateColumn")).Width=new GridLength(e.NewSize.Width<1080?200:233);};Window.PreviewKeyDown+=Keys;Window.Closed+=(o,e)=>Close();
        Window.Loaded+=(o,e)=>{if(roots.Count>0)StartScan();WarmSlots();};
        var screen=SystemParameters.WorkArea;Window.Width=Math.Min(Window.Width,screen.Width);Window.Height=Math.Min(Window.Height,screen.Height);
        DrawNav();DrawCategories();RenderSelection();RenderSlots();RenderHistory();RenderPlayer();UpdateView();
        timer.Interval=TimeSpan.FromMilliseconds(45);timer.Tick+=(o,e)=>Tick();timer.Start();
    }
    void VolumeLabel(){double value=N<Slider>("Volume").Value;N<TextBlock>("VolText").Text=value==0?"Mute":(20*Math.Log10(value)).ToString("0.0")+" dB";}
    void Add(){using(var dialog=new Forms.FolderBrowserDialog{Description="Choose a percussion sample folder",ShowNewFolderButton=false}){
        if(dialog.ShowDialog(new Owner(Window))==Forms.DialogResult.OK)AddRoot(dialog.SelectedPath,false);}}
    sealed class Owner:Forms.IWin32Window {public IntPtr Handle{get;private set;}public Owner(Window w){Handle=new System.Windows.Interop.WindowInteropHelper(w).Handle;}}
    async void Demo(){
        var b=N<Button>("Demo");b.IsEnabled=false;
        try{
            var kit=Path.Combine(home,"Studio demo kit");
            if(!Directory.Exists(kit)){
                var temp=Path.Combine(home,"demo-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Beatpicker.Kit.zip"))
                using(var archive=new ZipArchive(stream,ZipArchiveMode.Read)){
                    await Task.Run(()=>{foreach(var entry in archive.Entries){string target=Path.Combine(temp,entry.FullName);Directory.CreateDirectory(Path.GetDirectoryName(target));using(var f=File.Create(target))using(var input=entry.Open())input.CopyTo(f);}Directory.Move(temp,kit);});
                }
            }
            if(!closed)AddRoot(kit,true);
        }catch(Exception ex){Msg(ex.Message);}finally{b.IsEnabled=true;}
    }
    void AddRoot(string path,bool demo){string root=Paths.Clean(path);if(!roots.Contains(root,Paths.Compare)){db.Source(root);roots.Add(root);}
        source=root;favorites=false;category=demo?"Snare":"All";N<TextBox>("Search").Clear();surface.Kind=category;surface.Reset();surface.PrepareMap();
        DrawCategories();DrawNav();UpdateView();StartScan();}
    async void StartScan(){
        if(roots.Count==0){Add();return;}if(scanning){requested=true;return;}
        scanning=true;N<Button>("Rescan").IsEnabled=false;string[] snapshot=roots.ToArray();var watch=Stopwatch.StartNew();
        try{
            var scan=new Scanner(db,cats);var task=Task.Run(()=>scan.Run(snapshot,s=>changes.Enqueue(s),s=>Volatile.Write(ref scanStatus,s),life.Token));scanTask=task;var r=await task;
            if(closed)return;summary=string.Format("Scan complete  ·  {0} WAVs  ·  {1} cached  ·  {2:0.00} s",r.Found,r.Cached,watch.Elapsed.TotalSeconds);
            if(r.Issues+r.SkippedFolders>0)summary+="  ·  "+r.Issues+" file issues / "+r.SkippedFolders+" folders unavailable";
        }catch(OperationCanceledException){}catch(Exception ex){summary="Scan interrupted  ·  "+ex.Message;}
        finally{scanning=false;scanStatus=null;if(!closed){Drain();Msg(summary);N<Button>("Rescan").IsEnabled=true;if(requested){requested=false;StartScan();}}}
    }
    void Drain(){Sample s;bool any=false;while(changes.TryDequeue(out s)){
        Sample old;if(index.TryGetValue(s.Id,out old)){s.Manual=old.Manual;s.Star=old.Star;}
        index[s.Id]=s;any=true;
    }if(any){DirtyMap();viewDirty=true;RenderSelection();RenderSlots();RenderPlayer();}}
    void DirtyMap(){mapDirty=true;mapRevision++;}
    async void RebuildMap(){
        mapBusy=true;mapDirty=false;var samples=index.Values.Select(s=>s.Copy()).ToList();long rev=mapRevision;
        try{var map=await Task.Run(()=>Layout.Build(samples));if(!closed&&(rev==mapRevision||scanning)){surface.Map=map;surface.PrepareMap();UpdateView();}}
        finally{mapBusy=false;nextMap=DateTime.UtcNow.AddMilliseconds(scanning?450:50);}
    }
    void Tick(){
        Drain();if(viewDirty)UpdateView();if(mapDirty&&!mapBusy&&DateTime.UtcNow>=nextMap)RebuildMap();
        if(scanning&&scanStatus!=null)Msg(scanStatus);
        if(flash>=0&&DateTime.UtcNow>flashUntil){flash=-1;RenderSlots();}
        if(session.Playing!=null){if(device.Done){device.Stop();if(device.OutputError!=null)Msg(device.OutputError);session.Playing=null;RenderPlayer();RenderSlots();surface.InvalidateVisual();}
            else{strip.Progress=device.Clock.Elapsed.TotalSeconds/Math.Max(device.Duration,.001);strip.InvalidateVisual();}}
    }
    void Close(){
        closed=true;timer.Stop();life.Cancel();if(request!=null)request.Cancel();device.Dispose();
        db.Set("volume",N<Slider>("Volume").Value.ToString(CultureInfo.InvariantCulture));
        if(scanTask==null||scanTask.IsCompleted)db.Dispose();else scanTask.ContinueWith(t=>db.Dispose(),TaskScheduler.Default);
    }
    void Keys(object sender,KeyEventArgs e){
        if(Keyboard.FocusedElement is TextBoxBase || Keyboard.FocusedElement is ComboBox || Keyboard.Modifiers!=ModifierKeys.None || e.IsRepeat)return;
        int n=(int)e.Key-(int)Key.D1;if(n<0||n>7)n=(int)e.Key-(int)Key.NumPad1;
        if(n>=0&&n<8){if(session.Slots[n]!=null)Audition(Find(session.Slots[n]),false);e.Handled=true;}
        else if(e.Key==Key.Space){TogglePlay();e.Handled=true;}
    }
    void SyncScroll(){
        var bar=N<ScrollBar>("WallScroll");syncScroll=true;try{bar.Visibility=!surface.Hex&&surface.MaxScroll>0?Visibility.Visible:Visibility.Collapsed;
        bar.Maximum=surface.MaxScroll;bar.ViewportSize=surface.ViewHeight;bar.LargeChange=surface.ViewHeight;bar.Value=surface.Scroll;}finally{syncScroll=false;}
    }
    void SetView(bool hex){surface.Hex=hex;db.Set("view",hex?"hex":"wall");surface.Reset();UpdateView();}
    void UpdateView(){
        viewDirty=false;surface.Kind=category;
        var group=index.Values.Where(s=>category=="All"||s.Kind==category);
        var visible=group.Where(s=>(source==null||Paths.Inside(s.Path,source))&&(!favorites||s.Star)&&s.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).OrderBy(s=>s.Name,Paths.Compare).ThenBy(s=>s.Path,Paths.Compare).ToList();
        surface.Visible=visible;surface.WallSeconds=Math.Max(.01,group.Where(s=>s.F!=null).Select(s=>s.F.Duration).DefaultIfEmpty(1).Max());
        int mapped=visible.Count(s=>s.State=="Ready"&&surface.Map.Points.ContainsKey(s.Id));bool empty=surface.Hex?mapped==0:visible.Count==0;
        N<StackPanel>("Empty").Visibility=empty?Visibility.Visible:Visibility.Collapsed;bool first=roots.Count==0;
        N<StackPanel>("StartActions").Visibility=first?Visibility.Visible:Visibility.Collapsed;
        N<TextBlock>("EmptyTitle").Text=first?"Open your sample library":scanning?"Scanning your sounds…":visible.Count>0?"No mapped samples":"No matching WAVs";
        N<TextBlock>("EmptyBody").Text=first?"Choose a folder of one-shot WAVs to start auditioning.":visible.Count>0?"Open Wave wall to see analysis and file status.":"Change your filters or add a sample folder.";
        N<TextBlock>("Title").Text=favorites?"Favorites":source==null?"Sample browser":Leaf(source);
        N<TextBlock>("Count").Text=visible.Count+" sample"+(visible.Count==1?"":"s")+"   /   "+(category=="All"?"All drums":category)+(surface.Hex&&visible.Count>mapped?"   ·   "+(visible.Count-mapped)+" off map":"");
        N<TextBlock>("ViewInfo").Text=surface.Hex?"Dark → bright     ·     Short ↑ long     ·     Drag empty space to pan":"Waveforms   ·   0–"+surface.WallSeconds.ToString("0.00")+" s per tile   ·   Ctrl+click to select several";
        Accent(N<Button>("Hex"),surface.Hex);Accent(N<Button>("Wall"),!surface.Hex);surface.InvalidateVisual();
    }
}
}



