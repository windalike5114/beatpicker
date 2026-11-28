using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
namespace Beatpicker {
internal sealed class Database:IDisposable {
    const string D="winsqlite3.dll";
    [DllImport(D,CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)]static extern int sqlite3_open16(string name,out IntPtr db);
    [DllImport(D,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_close(IntPtr db);
    [DllImport(D,CallingConvention=CallingConvention.Cdecl)]static extern IntPtr sqlite3_errmsg16(IntPtr db);
    [DllImport(D,CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)]static extern int sqlite3_prepare16_v2(IntPtr db,string sql,int bytes,out IntPtr stmt,IntPtr tail);
    [DllImport(D,CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)]static extern int sqlite3_bind_text16(IntPtr stmt,int pos,string val,int bytes,IntPtr free);
    [DllImport(D,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_bind_null(IntPtr stmt,int pos);
    [DllImport(D,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_step(IntPtr stmt);
    [DllImport(D,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(D,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_column_count(IntPtr stmt);
    [DllImport(D,CallingConvention=CallingConvention.Cdecl)]static extern IntPtr sqlite3_column_text16(IntPtr stmt,int col);
    readonly object gate=new object(); IntPtr db;
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    public Database(string file){
        Check(sqlite3_open16(file,out db));
        Run("pragma busy_timeout=5000");Run("pragma journal_mode=WAL");Run("pragma synchronous=NORMAL");
        Run("create table if not exists sources(path text primary key)");
        Run("create table if not exists samples(id text primary key,path text,guess text,manual text,star integer default 0,hash text,state text,error text,features text)");
        Run("create table if not exists settings(k text primary key,v text)");
    }
    void Check(int rc){if(rc!=0)throw new IOException("Local index: "+Marshal.PtrToStringUni(sqlite3_errmsg16(db)));}
    List<string[]> Run(string sql,params string[] args){
        lock(gate){
            var rows=new List<string[]>();IntPtr s;
            Check(sqlite3_prepare16_v2(db,sql,-1,out s,IntPtr.Zero));
            try{
                for(int i=0;i<args.Length;i++)Check(args[i]==null?sqlite3_bind_null(s,i+1):sqlite3_bind_text16(s,i+1,args[i],-1,new IntPtr(-1)));
                int rc;
                while((rc=sqlite3_step(s))==100){
                    var row=new string[sqlite3_column_count(s)];
                    for(int i=0;i<row.Length;i++)row[i]=Marshal.PtrToStringUni(sqlite3_column_text16(s,i));
                    rows.Add(row);
                }
                if(rc!=101)Check(rc);
            }finally{sqlite3_finalize(s);}
            return rows;
        }
    }
    public string Get(string key){var r=Run("select v from settings where k=?",key);return r.Count>0?r[0][0]:null;}
    public void Set(string key,string value){Run("insert or replace into settings values(?,?)",key,value);}
    public List<string> Sources(){return Run("select path from sources order by path").ConvertAll(r=>r[0]);}
    public void Source(string path){Run("insert or ignore into sources values(?)",path);}
    public List<Sample> ReadSamples(){return Run("select id,path,guess,manual,star,hash,state,error,features from samples").ConvertAll(r=>new Sample{Id=r[0],Path=r[1],Guess=r[2],Manual=r[3],Star=r[4]=="1",Hash=r[5],State=r[6],Error=r[7],F=r[8]==null?null:json.Deserialize<Features>(r[8])});}
    public void SaveScan(Sample s){
        Run("insert into samples(id,path,guess,hash,state,error,features) values(?,?,?,?,?,?,?) on conflict(id) do update set path=excluded.path,guess=excluded.guess,hash=excluded.hash,state=excluded.state,error=excluded.error,features=excluded.features",
            s.Id,s.Path,s.Guess,s.Hash,s.State,s.Error,s.F==null?null:json.Serialize(s.F));
    }
    public void Star(string id,bool value){Run("update samples set star=? where id=?",value?"1":"0",id);}
    public void Classify(IEnumerable<string> ids,string cat){
        lock(gate){Run("begin");try{foreach(var id in ids)Run("update samples set manual=? where id=?",cat,id);Run("commit");}catch{Run("rollback");throw;}}
    }
    public void Dispose(){lock(gate){if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;}}}
}
}
