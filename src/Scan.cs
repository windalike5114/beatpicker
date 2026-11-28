using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
namespace Beatpicker {
internal sealed class ScanResult {public int Found,Analyzed,Cached,Issues,SkippedFolders;}
internal sealed class Scanner {
    readonly Database db;readonly Categories categories;
    public Scanner(Database db,Categories categories){this.db=db;this.categories=categories;}
    public ScanResult Run(string[] roots,Action<Sample> changed,Action<string> status,CancellationToken token){
        var result=new ScanResult();
        var known=db.ReadSamples().ToDictionary(s=>s.Id);
        var visited=new HashSet<string>(Paths.Compare);
        var found=new HashSet<string>(Paths.Compare);
        var queue=new Queue<string>(roots.OrderBy(p=>p.Length));
        while(queue.Count>0){
            token.ThrowIfCancellationRequested();var folder=queue.Dequeue();if(!visited.Add(folder))continue;
            string[] entries;
            try{entries=Directory.GetFileSystemEntries(folder);}
            catch(IOException){result.SkippedFolders++;continue;}catch(UnauthorizedAccessException){result.SkippedFolders++;continue;}
            foreach(var entry in entries){
                token.ThrowIfCancellationRequested();
                FileAttributes attr;
                try{attr=File.GetAttributes(entry);}catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
                if((attr&FileAttributes.Directory)!=0){if((attr&FileAttributes.ReparsePoint)==0)queue.Enqueue(entry);continue;}
                if(!Path.GetExtension(entry).Equals(".wav",StringComparison.OrdinalIgnoreCase)||!found.Add(entry))continue;
                var root=roots.Where(r=>Paths.Inside(entry,r)).OrderBy(r=>r.Length).First();
                string id=Paths.Id(entry),guess=categories.Infer(entry,root);Sample s;
                bool existed=known.TryGetValue(id,out s);
                if(!existed)s=new Sample{Id=id,Path=entry,Guess=guess,State="Analyzing"};
                string prevGuess=s.Guess;s.Guess=guess;result.Found++;
                if(!existed){db.SaveScan(s);changed(s.Copy());}
                status("Scanning  ·  "+result.Found+" WAVs  ·  "+s.Name);
                try{
                    using(var file=new FileStream(entry,FileMode.Open,FileAccess.Read,FileShare.Read)){
                        string hash;using(var sha=SHA256.Create())hash=Paths.Hex(sha.ComputeHash(file));
                        bool cached=s.State=="Ready" && s.Hash==hash && s.F!=null && s.F.Version==Features.Revision;
                        s.Hash=hash;
                        if(cached){
                            result.Cached++;
                            if(prevGuess==guess)continue;
                        }else{
                            s.State="Analyzing";s.Error=null;s.F=null;if(existed)changed(s.Copy());
                            s.F=Wav.Read(file,token).Analyze(token);s.State="Ready";result.Analyzed++;
                        }
                    }
                }catch(OperationCanceledException){throw;}catch(Exception ex){ if(!(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is OverflowException))throw;
                    s.State=File.Exists(entry)?"Unreadable":"File missing";s.Error=ex.Message;s.F=null;result.Issues++;
                }
                db.SaveScan(s);changed(s.Copy());
            }
        }
        foreach(var s in known.Values){
            token.ThrowIfCancellationRequested();
            if(found.Contains(s.Path))continue;
            try{File.GetAttributes(s.Path);continue;}
            catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
            catch(UnauthorizedAccessException){continue;}catch(IOException){continue;}
            if(s.State=="File missing")continue;s.State="File missing";s.Error="The original WAV is no longer at this path.";db.SaveScan(s);changed(s.Copy());result.Issues++;
        }
        return result;
    }
}
}
