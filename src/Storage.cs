using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace NetScope
{
    sealed class Storage : IDisposable
    {
        // Use the SQLite engine shipped with Windows. Strings are always bound as UTF-16.
        const string Lib = "winsqlite3.dll";
        [DllImport(Lib,CharSet=CharSet.Unicode)] static extern int sqlite3_open16(string name,out IntPtr db);
        [DllImport(Lib)] static extern int sqlite3_close(IntPtr db);
        [DllImport(Lib)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
        [DllImport(Lib,CharSet=CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr db,string sql,int length,out IntPtr stmt,IntPtr tail);
        [DllImport(Lib,CharSet=CharSet.Unicode)] static extern int sqlite3_bind_text16(IntPtr stmt,int number,string text,int size,IntPtr destructor);
        [DllImport(Lib)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Lib)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Lib)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int col);
        IntPtr db;
        public Storage(string path)
        {
            Check(sqlite3_open16(path,out db));
            Query("PRAGMA journal_mode=WAL",null);
            Query("CREATE TABLE IF NOT EXISTS links(id TEXT PRIMARY KEY,name TEXT,kind TEXT)",null);
            Query("CREATE TABLE IF NOT EXISTS rules(id TEXT PRIMARY KEY,config TEXT)",null);
        }
        void Check(int code)
        {
            if (code != 0) throw new InvalidOperationException(Marshal.PtrToStringUni(sqlite3_errmsg16(db)));
        }
        void Query(string sql,Action<IntPtr> row,params string[] values)
        {
            IntPtr stmt;
            Check(sqlite3_prepare16_v2(db,sql,-1,out stmt,IntPtr.Zero));
            try
            {
                for (int i=0;i<values.Length;i++)
                {
                    Check(sqlite3_bind_text16(stmt,i+1,values[i],-1,new IntPtr(-1)));
                }
                int code;
                while ((code = sqlite3_step(stmt)) == 100) if (row != null) row(stmt);
                if (code != 101) Check(code);
            }
            finally { sqlite3_finalize(stmt); }
        }
        static string Text(IntPtr stmt,int i) { return Marshal.PtrToStringUni(sqlite3_column_text16(stmt,i)); }
        public List<Rule> LoadRules()
        {
            var rules=new List<Rule>();
            Query("SELECT config FROM rules",s=>rules.Add(Json.Decode<Rule>(Text(s,0))));
            return rules;
        }
        public List<Link> EarlierProfiles()
        {
            var links=new List<Link>();
            Query("SELECT id,name,kind FROM links",s=>links.Add(new Link { Id=Text(s,0),Name=Text(s,1),Type=Text(s,2) }));
            return links;
        }
        public void SaveRule(Rule rule) { Query("INSERT OR REPLACE INTO rules VALUES(?,?)",null,rule.Id,Json.Encode(rule)); }
        public void Delete(string id) { Query("DELETE FROM rules WHERE id=?",null,id); }
        public void Dispose() { sqlite3_close(db); }
    }
}
