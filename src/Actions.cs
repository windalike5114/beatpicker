using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
namespace Beatpicker {
internal sealed partial class Desk {
    void Nav(StackPanel host,string label,bool active,Action action,string tip){
        var b=Button(label,action,tip);b.HorizontalContentAlignment=HorizontalAlignment.Left;b.Content=new TextBlock{Text=label,TextTrimming=TextTrimming.CharacterEllipsis};
        b.Padding=new Thickness(8,6,4,6);Accent(b,active);host.Children.Add(b);
    }
    void Filter(string folder,bool stars){source=folder;favorites=stars;surface.Scroll=0;DrawNav();UpdateView();}
    void DrawNav(){
        var n=N<StackPanel>("LibraryNav");n.Children.Clear();Nav(n,"▤   All samples",source==null&&!favorites,()=>Filter(null,false),"Show all sources");Nav(n,"☆   Favorites",favorites,()=>Filter(null,true),"Show starred samples");
        var p=N<StackPanel>("Sources");p.Children.Clear();foreach(var r in roots){string folder=r;Nav(p,"▱   "+Leaf(r),source==r&&!favorites,()=>Filter(folder,false),r);}
        if(roots.Count==0)p.Children.Add(new TextBlock{Text="No folders added",Foreground=Ink.B("#92918D"),Margin=new Thickness(6,2,0,0)});
    }
    void DrawCategories(){var p=N<WrapPanel>("CategoryBar");p.Children.Clear();foreach(var c in new[]{"All"}.Concat(cats.Names)){
        string key=c;var b=Button(c,()=>{category=key;db.Set("category",key);surface.Kind=category;surface.Reset();surface.PrepareMap();DrawCategories();UpdateView();},c);
        b.Padding=new Thickness(8,3,8,3);b.FontSize=11.5;Accent(b,category==c);p.Children.Add(b);}}
    void Pick(Sample s,bool multi){
        if(!multi){SelectSample(s);Audition(s,false);return;}
        if(surface.Batch.Count==0 && session.Selected!=null)surface.Batch.Add(session.Selected);
        if(!surface.Batch.Add(s.Id))surface.Batch.Remove(s.Id);
        session.Selected=surface.Batch.Contains(s.Id)?s.Id:surface.Batch.FirstOrDefault();db.Set("selected",session.Selected);
        RenderSelection();surface.InvalidateVisual();RenderSlots();
    }
    void SelectSample(Sample s){if(s==null)return;surface.Batch.Clear();session.Selected=s.Id;db.Set("selected",s.Id);RenderSelection();RenderSlots();surface.InvalidateVisual();}
    void RenderSelection(){
        var s=Find(session.Selected);bool batch=surface.Batch.Count>1;
        N<TextBlock>("SelectionTag").Text=batch?"BATCH SELECTION":"SELECTED SAMPLE";
        N<TextBlock>("SelectionName").Text=batch?surface.Batch.Count+" selected  ·  change category in ···":s==null?"Choose a sample":s.Name;
        N<TextBlock>("SelectionName").ToolTip=s==null?null:s.Path;
        foreach(var name in new[]{"Star","Plus","Use"})N<Button>(name).IsEnabled=s!=null&&!batch&&(name!="Use"||s.State!="File missing");
        N<Button>("More").IsEnabled=s!=null;N<Button>("Star").Content=s!=null&&s.Star?"★":"☆";
    }
    void ToggleStar(){var s=Find(session.Selected);if(s==null)return;db.Star(s.Id,!s.Star);s.Star=!s.Star;RenderSelection();UpdateView();}
    MenuItem Item(string text,Action action){var item=new MenuItem{Header=text};if(action!=null)item.Click+=(o,e)=>action();return item;}
    void OpenMenu(ContextMenu m,FrameworkElement anchor){m.PlacementTarget=anchor;m.Placement=anchor==surface?PlacementMode.MousePoint:PlacementMode.Bottom;m.IsOpen=true;}
    void Actions(FrameworkElement anchor){
        var s=Find(session.Selected);if(s==null)return;var menu=new ContextMenu();
        var classMenu=Item("Set drum category"+(surface.Batch.Count>1?" ("+surface.Batch.Count+" samples)":""),null);
        classMenu.Items.Add(Item("Use name detection",()=>Classify(null)));
        foreach(var cat in cats.Names){var c=cat;var mi=Item(c,()=>Classify(c));mi.IsChecked=s.Manual==c;classMenu.Items.Add(mi);}menu.Items.Add(classMenu);
        if(surface.Batch.Count<=1){menu.Items.Add(Item(s.Star?"Remove favorite":"Add to favorites",ToggleStar));menu.Items.Add(Item("Add to candidates",()=>Assign(s.Id,-1)));menu.Items.Add(Item("Show original in Explorer",()=>Reveal(s)));}
        OpenMenu(menu,anchor);
    }
    void Classify(string kind){var ids=surface.Batch.Count>0?surface.Batch.ToArray():new[]{session.Selected};db.Classify(ids,kind);foreach(var id in ids)index[id].Manual=kind;
        DirtyMap();UpdateView();RenderSelection();Msg(ids.Length+" sample"+(ids.Length==1?"":"s")+" updated.");}
    void Reveal(Sample s){
        if(!File.Exists(s.Path)){Msg("File missing  ·  "+s.Path);return;}
        try{Process.Start("explorer.exe","/select,\""+s.Path+"\"");}catch(Exception ex){Msg(ex.Message);}
    }
    void Export(){
        var s=Find(session.Selected);if(s==null)return;
        var dlg=new SaveFileDialog{Title="Use this sound — "+s.Name,Filter="Original WAV (*.wav)|*.wav",FileName=s.Name,DefaultExt=".wav",AddExtension=true,OverwritePrompt=false};
        try{
            bool copied=Paths.ChooseExport(s.Path,()=>dlg.ShowDialog(Window)==true?dlg.FileName:null,dest=>{
                var answer=MessageBox.Show(Window,"Replace the existing file?\n\n"+dest+"\n\nYes replaces it. No lets you choose another name.","Export "+s.Name,MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Cancel);
                return answer==MessageBoxResult.Yes?Collision.Replace:answer==MessageBoxResult.No?Collision.Rename:Collision.Cancel;
            });
            if(copied)Msg("Exported original  ·  "+s.Name);
        }catch(Exception ex){MessageBox.Show(Window,ex.Message,"Export WAV",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    void ShowHistory(FrameworkElement anchor){
        var menu=new ContextMenu();int i=0;foreach(string id in session.History){var s=Find(id);if(s==null)continue;var item=Item((++i).ToString("00")+"   "+s.Name,()=>Audition(s,false));item.ToolTip=s.Path;menu.Items.Add(item);}
        if(i==0)menu.Items.Add(new MenuItem{Header="No successful auditions yet",IsEnabled=false});OpenMenu(menu,anchor);
    }
    void RenderHistory(){
        var p=N<StackPanel>("Recent");p.Children.Clear();foreach(var id in session.History.Distinct().Take(3)){var s=Find(id);if(s==null)continue;
            var b=Button("",()=>Audition(s,false),s.Path,true);b.Content=new TextBlock{Text="›   "+s.Name,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=11.5};b.HorizontalContentAlignment=HorizontalAlignment.Left;b.Margin=new Thickness(0);b.Padding=new Thickness(6,3,3,3);p.Children.Add(b);}
        N<Button>("History").IsEnabled=session.History.Count>0;N<Button>("Prev").IsEnabled=session.History.Count>1;
    }
    void TogglePlay(){if(session.Playing!=null||request!=null){Stop();RenderPlayer();RenderSlots();surface.InvalidateVisual();return;}
        Audition(Find(session.Last??session.Selected),false);}
    void Previous(){
        if(previous==null){previous=session.History.ToList();previousIndex=1;}
        if(previousIndex<previous.Count)Audition(Find(previous[previousIndex++]),true);else Msg("Beginning of audition history.");
    }
    void Stop(){generation++;if(request!=null){request.Cancel();request=null;}device.Stop();session.Playing=null;}
    async void Audition(Sample s,bool back){
        if(s==null)return;if(!back)previous=null;Stop();int ticket=generation;var cancel=CancellationTokenSource.CreateLinkedTokenSource(life.Token);request=cancel;
        RenderPlayer();RenderSlots();surface.InvalidateVisual();
        try{
            var clip=await Task.Run(()=>cache.Get(s,cancel.Token));if(ticket!=generation||closed||cancel.IsCancellationRequested)return;
            device.Play(clip,N<Slider>("Volume").Value);session.Heard(s.Id);
            db.Set("history",json.Serialize(session.History));RenderHistory();RenderPlayer();RenderSlots();surface.InvalidateVisual();
        }catch(OperationCanceledException){}catch(Exception ex){if(ticket==generation&&!closed){
            if(!File.Exists(s.Path)){s.State="File missing";s.Error="Original WAV unavailable.";DirtyMap();UpdateView();RenderSelection();RenderSlots();}
            Msg("Could not audition "+s.Name+"  ·  "+ex.Message);
        }}finally{if(request==cancel)request=null;cancel.Dispose();}
    }
    async void WarmSlots(string only=null){
        var samples=(only==null?session.Slots:new[]{only}).Select(Find).Where(s=>s!=null).Select(s=>s.Copy()).ToArray();
        await Task.Run(()=>{foreach(var s in samples){if(life.IsCancellationRequested)return;try{cache.Get(s,life.Token);}catch(IOException){}catch(InvalidDataException){}catch(UnauthorizedAccessException){}catch(OperationCanceledException){return;}}});
    }
    void RenderPlayer(){
        var s=Find(session.Playing??session.Last);int slot=s==null?-1:session.Slot(s.Id);
        N<TextBlock>("PlayingTag").Text=(session.Playing!=null?"▶  NOW PLAYING":s==null?"AUDITION":"LAST AUDITION")+(slot<0?"":"   /   #"+(slot+1));
        N<TextBlock>("PlayingName").Text=s==null?"No audition yet":s.Name;N<TextBlock>("PlayingName").ToolTip=s==null?null:s.Path;
        N<TextBlock>("PlayingSource").Text=s==null?"":SourceOf(s)+"  ·  "+s.Kind;strip.F=s==null?null:s.F;strip.Progress=session.Playing==null?-1:0;strip.InvalidateVisual();
        N<Button>("Play").Content=session.Playing!=null?"■":"▶";N<Button>("Play").IsEnabled=s!=null||session.Selected!=null;
    }
    void Assign(string id,int slot){
        var s=Find(id);if(s==null)return;int prev=session.Slot(id);
        if(prev>=0){Highlight(prev);Msg(s.Name+" is already in slot "+(prev+1)+".");return;}
        if(slot<0)slot=session.FirstEmpty;
        if(slot<0){var menu=new ContextMenu();menu.Items.Add(new MenuItem{Header="Replace a candidate with "+s.Name,IsEnabled=false});for(int i=0;i<8;i++){int pos=i;var old=Find(session.Slots[i]);menu.Items.Add(Item("#"+(i+1)+"   "+(old==null?"Empty":old.Name),()=>Assign(id,pos)));}OpenMenu(menu,N<Button>("Plus"));return;}
        var current=Find(session.Slots[slot]);if(current!=null&&MessageBox.Show(Window,"Replace slot "+(slot+1)+"?\n\nCurrent    "+current.Name+"\nNew          "+s.Name,"Replace candidate",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        session.Slots[slot]=id;SaveSlots();Highlight(slot);WarmSlots(id);
    }
    void Highlight(int i){flash=i;flashUntil=DateTime.UtcNow.AddSeconds(1.4);RenderSlots();}
    void Remove(int i){session.Slots[i]=null;SaveSlots();}
    void SaveSlots(){cache.Prefer(session.Slots);db.Set("slots",json.Serialize(session.Slots));RenderSlots();RenderPlayer();surface.InvalidateVisual();}
    readonly string[] cardKeys=new string[8];
    void RenderSlots(){
        var host=N<UniformGrid>("Slots");N<TextBlock>("SlotCount").Text=session.Slots.Count(s=>s!=null)+" / 8";
        for(int i=0;i<8;i++){int pos=i;var s=Find(session.Slots[i]);bool playing=s!=null&&s.Id==session.Playing,selected=s!=null&&s.Id==session.Selected;
            string edge=pos==flash||playing?"#F8AC70":selected?"#855D40":"#373736";
            string key=string.Join("|",s==null?"":s.Id,s==null?"":s.Hash,s==null?"":s.State,playing,selected,pos==flash);
            if(cardKeys[i]==key)continue;cardKeys[i]=key;
            var card=new Border{Background=Ink.B(playing?"#352419":s==null?"#1C1D1E":"#252321"),BorderBrush=Ink.B(edge),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(5),Margin=new Thickness(0,2,0,2),Padding=new Thickness(6,1,4,1),AllowDrop=true};
            var grid=new Grid();card.Child=grid;grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(24)});grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var num=new TextBlock{Text=(pos+1).ToString("00"),FontFamily=new FontFamily("Consolas"),FontSize=12,Foreground=Ink.B(s==null?"#7B7975":"#FFB77F"),VerticalAlignment=VerticalAlignment.Center};grid.Children.Add(num);
            if(s==null){var label=new TextBlock{Text="Drop a sample",FontSize=12,Foreground=Ink.B("#A19D97"),Margin=new Thickness(5,0,0,0)};Grid.SetColumn(label,1);grid.Children.Add(label);}
            else{
                var body=new Grid{Margin=new Thickness(3,2,1,2)};body.RowDefinitions.Add(new RowDefinition());body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                body.Children.Add(new Strip{F=s.F,MaxHeight=27});var name=new TextBlock{Text=(playing?"▶ ":"")+(s.State=="File missing"?"Missing · ":"")+s.Name,FontSize=11.5,TextTrimming=TextTrimming.CharacterEllipsis};Grid.SetRow(name,1);body.Children.Add(name);Grid.SetColumn(body,1);grid.Children.Add(body);
                var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
                var choose=Button(selected?"✓":"Select",()=>SelectSample(s),"Select "+s.Name+" for export",true);choose.FontSize=10;choose.Padding=new Thickness(3,3,3,3);choose.Margin=new Thickness(0);actions.Children.Add(choose);
                var del=Button("×",()=>Remove(pos),"Remove from slot "+(pos+1),true);del.Padding=new Thickness(3,3,3,3);del.Margin=new Thickness(0);actions.Children.Add(del);
                Grid.SetColumn(actions,2);grid.Children.Add(actions);card.ToolTip="Audition "+s.Name+"  ·  "+s.Path;card.Cursor=Cursors.Hand;
                card.MouseLeftButtonUp+=(o,e)=>{if(!e.Handled){Audition(s,false);e.Handled=true;}};
                card.ContextMenu=new ContextMenu();card.ContextMenu.Items.Add(Item("Select for export",()=>SelectSample(s)));card.ContextMenu.Items.Add(Item("Show original in Explorer",()=>Reveal(s)));card.ContextMenu.Items.Add(Item("Clear slot "+(pos+1),()=>Remove(pos)));
            }
            card.DragOver+=(o,e)=>{bool ok=e.Data.GetDataPresent("Beatpicker.Sample");e.Effects=ok?DragDropEffects.Copy:DragDropEffects.None;if(ok)card.BorderBrush=Ink.B("#FFB675");e.Handled=true;};
            card.DragLeave+=(o,e)=>card.BorderBrush=Ink.B(edge);
            card.Drop+=(o,e)=>{card.BorderBrush=Ink.B(edge);var id=e.Data.GetData("Beatpicker.Sample") as string;if(id!=null)Assign(id,pos);e.Handled=true;};if(i<host.Children.Count)host.Children.RemoveAt(i);host.Children.Insert(i,card);
        }
    }
}
}


