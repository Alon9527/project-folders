using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace ProjectFolders
{
    public sealed class TreeSession
    {
        sealed class Snapshot
        {
            public string[] Lines;
            public string Selection;
        }
        readonly Stack<Snapshot> undo = new Stack<Snapshot>();
        readonly Stack<Snapshot> redo = new Stack<Snapshot>();
        readonly TemplateFile file;
        TemplateTree tree;
        string[] saved;
        public string Current { get; set; }
        public string[] Paths { get { return tree.Paths; } }
        public bool Dirty { get { return !saved.SequenceEqual(Paths); } }
        public bool Undoable { get { return undo.Count>0; } }
        public bool Redoable { get { return redo.Count>0; } }
        public static string Parent(string path)
        {
            int pos=path.LastIndexOf('\\');
            return pos<0?"":path.Substring(0,pos);
        }
        public static string Name(string path)
        {
            return path==""?FixedApp.ProjectName:path.Substring(path.LastIndexOf('\\')+1);
        }
        public static bool IsUnder(string path, string source)
        {
            return path.Equals(source,StringComparison.OrdinalIgnoreCase) || path.StartsWith(source+"\\",StringComparison.OrdinalIgnoreCase);
        }
        public string[] Siblings(string path) { return Paths.Where(p=>Parent(p)==Parent(path)).ToArray(); }
        public TreeSession(string path) { file=new TemplateFile(path); Reload(); }
        public void Reload()
        {
            tree=file.Read(); Current="";
            saved=Paths; undo.Clear(); redo.Clear();
        }
        public string SaveConfirmed()
        {
            if(!Dirty) return null;
            string backup=file.SaveConfirmed(tree);
            saved=Paths;
            return backup;
        }
        Snapshot Now() { return new Snapshot{Lines=Paths,Selection=Current}; }
        void Restore(Stack<Snapshot> from,Stack<Snapshot> to)
        {
            if(from.Count==0) return;
            var item=from.Peek();
            var model=new TemplateTree(item.Lines);
            to.Push(Now()); from.Pop();
            tree=model; Current=item.Selection;
        }
        public void Undo() { Restore(undo,redo); }
        public void Redo() { Restore(redo,undo); }
        void Change(Func<string> fn)
        {
            Snapshot before=Now();
            string next=fn();
            if(!before.Lines.SequenceEqual(Paths)) { undo.Push(before); redo.Clear(); }
            Current=next;
        }
        public void Add(string parent,string name) { Change(()=>tree.Add(parent,name)); }
        public void Rename(string name) { Change(()=>tree.Rename(Current,name)); }
        public void Remove()
        {
            Change(()=>{string parent=Parent(Current); tree.Remove(Current);return parent;});
        }
        public void Move(string source,string parent,int index) { Change(()=>tree.Move(source,parent,index)); }
        public void Shift(int step)
        {
            var siblings=Siblings(Current);
            int index=Array.IndexOf(siblings,Current);
            if(index<0 || index+step<0 || index+step>=siblings.Length) return;
            Move(Current,Parent(Current),index+(step<0?-1:2));
        }
        public void MoveRelative(string source,string target,int zone)
        {
            if(target=="" || zone==0){ Move(source,target,-1);return; }
            int pos=Array.IndexOf(Siblings(target),target);
            if(pos<0) throw new IOException("拖动位置已变化，请重试。");
            Move(source,Parent(target),pos+(zone<0?0:1));
        }
    }
}
