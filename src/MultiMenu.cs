using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ProjectFolders
{
    public static class Menu
    {
        const string Caption="创建项目文件夹", Verb="ProjectFolders.288b69b1";
        static readonly string[] Keys={
            @"Software\Classes\Directory\shell\"+Verb,
            @"Software\Classes\Directory\Background\shell\"+Verb
        };
        [DllImport("shell32.dll")] static extern void SHChangeNotify(uint evt,uint flags,IntPtr p,IntPtr q);
        public static string Command(string exe,bool background)
        {
            if(exe.IndexOf('%')>=0 || exe.IndexOf('"')>=0)throw new IOException("请将程序放在不含百分号或引号的路径。");
            return "\""+exe+"\" --create \""+(background?"%V":"%1")+"\\.\"";
        }
        public static string Command(string exe,bool background,string id)
        {
            if(!Catalog.ValidId(id))throw new IOException("模板编号无效。");
            return Command(exe,background)+" --template "+id;
        }
        sealed class Entry
        {
            public Dictionary<string,string> Values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string,Entry> Children=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
            public Entry Child(string name){Entry e=new Entry();Children.Add(name,e);return e;}
            public bool Same(Entry b)
            {
                return b!=null && Values.Count==b.Values.Count && Children.Count==b.Children.Count &&
                    Values.All(v=>b.Values.ContainsKey(v.Key) && b.Values[v.Key]==v.Value) &&
                    Children.All(c=>b.Children.ContainsKey(c.Key) && c.Value.Same(b.Children[c.Key]));
            }
        }
        static bool Equal(Entry a,Entry b){return a==null?b==null:a.Same(b);}
        static Entry Build(string exe,int i,IEnumerable<Preset> items)
        {
            var root=new Entry();
            string icon="\""+exe+"\",0";
            root.Values["Icon"]=icon;
            if(i==0)root.Values["MultiSelectModel"]="Single";
            if(items==null)
            {
                root.Values[""]=Caption;
                root.Child("command").Values[""]=Command(exe,i==1);
            }
            else
            {
                root.Values["MUIVerb"]=Caption;
                root.Values["SubCommands"]="";
                Entry shell=root.Child("shell"); int n=0;
                foreach(Preset item in items)
                {
                    string key=Verb+"."+(++n).ToString("D4",System.Globalization.CultureInfo.InvariantCulture)+"."+item.Id;
                    Entry child=shell.Child(key);
                    child.Values["MUIVerb"]=item.Name.Replace("&","&&");
                    child.Values["Icon"]=icon;
                    child.Child("command").Values[""]=Command(exe,i==1,item.Id);
                }
                if(n==0)throw new IOException("至少保留一套模板。");
            }
            return root;
        }
        static Entry Read(RegistryKey key,int depth)
        {
            if(key==null)return null;
            if(depth>3)throw new InvalidDataException("右键菜单含未知子项。");
            var node=new Entry();
            foreach(string n in key.GetValueNames())
            {
                if(key.GetValueKind(n)!=RegistryValueKind.String)throw new InvalidDataException("菜单值类型与程序不符。");
                node.Values.Add(n,(string)key.GetValue(n,null,RegistryValueOptions.DoNotExpandEnvironmentNames));
            }
            foreach(string n in key.GetSubKeyNames())
                using(var sub=key.OpenSubKey(n))
                {
                    if(sub==null)throw new IOException("菜单已变化，请重试。");
                    node.Children.Add(n,Read(sub,depth+1));
                }
            return node;
        }
        static Entry Current(int i){using(var key=Registry.CurrentUser.OpenSubKey(Keys[i]))return Read(key,0);}
        static bool Owned(Entry root,string exe,int index)
        {
            if(root==null || root.Same(Build(exe,index,null)))return true;
            Entry shell;
            if(!root.Children.TryGetValue("shell",out shell)||shell.Children.Count==0)return false;
            var presets=new List<Preset>();
            foreach(var child in shell.Children.OrderBy(e=>e.Key,StringComparer.Ordinal))
            {
                string key=child.Key;
                if(!key.StartsWith(Verb+".",StringComparison.Ordinal))return false;
                string id=key.Substring(key.LastIndexOf('.')+1),name;
                if(!Catalog.ValidId(id)||!child.Value.Values.TryGetValue("MUIVerb",out name)||String.IsNullOrEmpty(name))return false;
                presets.Add(new Preset{Id=id,Name=name.Replace("&&","&")});
            }
            return root.Same(Build(exe,index,presets));
        }
        public static int Status(string exe)
        {
            try{
                int count=0;
                for(int i=0;i<Keys.Length;i++){Entry root=Current(i);if(!Owned(root,exe,i))return -1;if(root!=null)count++;}
                return count;
            }catch(InvalidDataException){return -1;}
        }
        public static bool Matches(string exe,Catalog cat)
        {
            for(int i=0;i<Keys.Length;i++)
                if(!Build(exe,i,cat.Cascade?cat.Items:null).Same(Current(i)))return false;
            return true;
        }
        // Diff only the two verified verbs. No global command store or other shell keys.
        static void Write(RegistryKey parent,string name,Entry before,Entry after)
        {
            if(Equal(before,after))return;
            using(RegistryKey key=before==null?parent.CreateSubKey(name):parent.OpenSubKey(name,true))
            {
                if(key==null)throw new IOException("无法更新右键入口。");
                Entry old=before??new Entry(), target=after??new Entry();
                if(!old.Same(Read(key,0)))throw new IOException("保存期间菜单已发生变化。");
                foreach(string child in old.Children.Keys.Union(target.Children.Keys,StringComparer.OrdinalIgnoreCase))
                {
                    Entry prior,next;
                    old.Children.TryGetValue(child,out prior); target.Children.TryGetValue(child,out next);
                    Write(key,child,prior,next);
                }
                foreach(string n in old.Values.Keys)if(!target.Values.ContainsKey(n))key.DeleteValue(n);
                foreach(var pair in target.Values)
                    if(!old.Values.ContainsKey(pair.Key)||old.Values[pair.Key]!=pair.Value)
                        key.SetValue(pair.Key,pair.Value,RegistryValueKind.String);
            }
            if(after==null)parent.DeleteSubKey(name,false);
        }
        static void Commit(string exe,Catalog cat,bool uninstall,Action persist)
        {
            Entry[] before=new Entry[2],after=new Entry[2];
            for(int i=0;i<2;i++)
            {
                before[i]=Current(i);
                if(!Owned(before[i],exe,i))throw new IOException("已有其他位置或不同内容的同名菜单，未覆盖。");
                after[i]=uninstall?null:Build(exe,i,cat.Cascade?cat.Items:null);
            }
            int written=0;
            try
            {
                for(int i=0;i<2;i++)
                {
                    Write(Registry.CurrentUser,Keys[i],before[i],after[i]);
                    written++;
                    if(!Equal(Current(i),after[i]))throw new IOException("菜单保存后核对失败。");
                }
                if(persist!=null)persist();
            }
            catch(Exception ex)
            {
                for(int j=written-1;j>=0;j--)
                    if(Equal(Current(j),after[j]))Write(Registry.CurrentUser,Keys[j],after[j],before[j]);
                throw new IOException("不能完成菜单更新。"+ex.Message,ex);
            }
            finally { SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero); }
        }
        public static void Install(string exe,Catalog cat){cat.CheckCurrent();Commit(exe,cat,false,null);}
        public static void UpdateAndSave(string exe,Catalog cat)
        {
            cat.CheckCurrent();
            int status=Status(exe);
            if(status>0)Commit(exe,cat,false,cat.SaveConfirmed);
            else cat.SaveConfirmed();
        }
        public static void RemoveConfirmed(string exe){Commit(exe,null,true,null);}
    }
}
