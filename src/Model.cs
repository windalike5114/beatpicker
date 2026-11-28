using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Beatpicker {
internal sealed class Features {
    public int Version {get;set;}
    public int Rate {get;set;}
    public int Channels {get;set;}
    public double Duration {get;set;}
    public double Bright {get;set;}
    public double Tail {get;set;}
    public double[] Tone {get;set;}
    public byte[] Peaks {get;set;}
    public const int Revision = 1;
}
internal sealed class Sample {
    public string Id, Path, Hash, Guess, Manual, State, Error;
    public bool Star;
    public Features F;
    public string Name {get{return System.IO.Path.GetFileName(Path);}}
    public string Kind {get{return Manual ?? Guess;}}
    public string Folder {get{return System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path));}}
    public Sample Copy(){return (Sample)MemberwiseClone();}
}
internal enum Collision {Cancel,Rename,Replace}
internal static class Paths {
    public static readonly StringComparer Compare=StringComparer.OrdinalIgnoreCase;
    public static string Clean(string path){
        var full=Path.GetFullPath(path);
        return full.Length>Path.GetPathRoot(full).Length ? full.TrimEnd('\\','/') : full;
    }
    public static bool Inside(string file,string root){
        return file.StartsWith(root.TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    }
    public static string Id(string path){
        using(var h=SHA256.Create())return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(Clean(path).ToUpperInvariant())));
    }
    public static string Hex(byte[] bytes){return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();}
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]static extern bool MoveFileEx(string src,string dst,int flags);
    public static bool ChooseExport(string source,Func<string> choose,Func<string,Collision> confirm){
        string path;
        while((path=choose())!=null){
            bool exists=File.Exists(path);
            if(exists){
                var answer=confirm(path);
                if(answer==Collision.Cancel)return false;
                if(answer==Collision.Rename)continue;
            }
            Export(source,path,exists);return true;
        }
        return false;
    }
    public static void Export(string src,string dest,bool overwrite){
        if(Compare.Equals(Clean(src),Clean(dest)))throw new IOException("Choose a different destination from the original WAV.");
        string temp=Path.Combine(Path.GetDirectoryName(dest),".beatpicker-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.Copy(src,temp,false);
            if(overwrite && File.Exists(dest)){if(!MoveFileEx(temp,dest,9))throw new IOException(new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error()).Message);}
            else File.Move(temp,dest);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
internal sealed class Categories {
    public readonly List<string> Names=new List<string>();
    readonly Dictionary<string,string[]> aliases=new Dictionary<string,string[]>();
    public Categories(string path){
        foreach(var line in File.ReadAllLines(path)){
            if(string.IsNullOrWhiteSpace(line)||line.StartsWith("#"))continue;
            var p=line.Split('\t'); Names.Add(p[0]);
            aliases[p[0]]=p.Length<2? new string[0]:p[1].Split(',').Where(a=>a.Trim().Length>0).Select(a=>" "+Tokens(a)+" ").ToArray();
        }
    }
    static string Tokens(string s){
        s=Regex.Replace(s,@"(?<=[a-z])(?=[A-Z])"," ");
        return Regex.Replace(s.ToLowerInvariant(),@"[\W_\d]+"," ").Trim();
    }
    public string Infer(string file,string root){
        string parent=Path.GetFileName(root.TrimEnd('\\','/'));
        string relative=file.Substring(root.TrimEnd('\\','/').Length).TrimStart('\\','/');
        var parts=(parent+Path.DirectorySeparatorChar+Path.ChangeExtension(relative,null)).Split('\\','/').Select(s=>" "+Tokens(s)+" ").ToArray();
        var hits=Names.Where(n=>aliases[n].Any(a=>parts.Any(p=>p.Contains(a)))).ToArray();
        return hits.Length==1?hits[0]:"Unclassified";
    }
}
internal sealed class Session {
    public string Selected, Playing, Last;
    public readonly string[] Slots=new string[8];
    public readonly List<string> History=new List<string>();
    public int Slot(string id){return id==null?-1:Array.IndexOf(Slots,id);}
    public void Heard(string id){Playing=Last=id;History.Insert(0,id);if(History.Count>20)History.RemoveRange(20,History.Count-20);}
    public int FirstEmpty {get{return Array.IndexOf(Slots,null);}}
}
}


