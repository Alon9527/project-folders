using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using ProjectFolders;
using System.Collections.Generic;
using System.Text;
using System.Runtime.InteropServices;

class VisualChecks
{
    static Window w;
    static OutlineEditor editor;
    static ListBox list;
    static int count;
    static void Check(bool b,string label)
    {
        if(!b)throw new Exception("Failed: "+label);
        count++;
    }
    static void Fails(Action op,string label)
    {
        try {op();}catch(IOException){count++;return;}
        throw new Exception("Expected rejection: "+label);
    }
    static string[] Items(){return list.Items.Cast<ListBoxItem>().Select(i=>(string)i.Tag).ToArray();}
    static object Field(string n){return typeof(OutlineEditor).GetField(n,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(editor);}
    static void Pulse(){w.UpdateLayout();w.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);}
    static ListBoxItem Item(string p){return list.Items.Cast<ListBoxItem>().Single(x=>(string)x.Tag==p);}
    static void Click(string id)
    {
        var b=(Button)w.FindName(id);
        Check(b.IsEnabled,id+" enabled");
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pulse();
    }
    static void NamePrompt(string id,string text)
    {
        bool done=false;
        w.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>{
            var dialog=Application.Current.Windows.Cast<Window>().Single(s=>s.Owner==w);
            var panel=(StackPanel)dialog.Content;
            var entry=panel.Children.OfType<TextBox>().Single();
            var submit=panel.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Single(x=>x.IsDefault);
            entry.Text=text;submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            done=dialog.DialogResult==true;
            if(!done)dialog.Close();
        }));
        Click(id);
        Check(done,id+" completed");
    }
    static bool Drag(string src,string dst,double pos)
    {
        list.SelectedItem=Item(src);Pulse();
        var target=Item(dst);
        var end=target.TranslatePoint(new Point(105,target.ActualHeight*pos),list);
        var obj=new DataObject();
        obj.SetData((string)Field("dragId"),src,false);
        foreach(var ev in new RoutedEvent[]{UIElement.DragOverEvent,UIElement.DropEvent})
        {
            var e=(DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),BindingFlags.Instance|BindingFlags.NonPublic,null,
                new object[]{obj,DragDropKeyStates.LeftMouseButton,DragDropEffects.Move,list,end},null);
            e.RoutedEvent=ev;
            list.RaiseEvent(e);
            if(e.Effects!=DragDropEffects.Move)return false;
        }
        Pulse();return true;
    }

    static void Run()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        string bin=AppDomain.CurrentDomain.BaseDirectory;
        var scratch=Path.Combine(bin,"editor-fixture-"+Guid.NewGuid().ToString("N").Substring(0,8));
        Directory.CreateDirectory(scratch);
        string file=Path.Combine(scratch,FixedApp.Filename);
        editor=new OutlineEditor(file,typeof(FixedApp).Assembly.Location,true);
        w=editor.View;w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.Opacity=0;w.Left=-15000;w.Top=-15000;w.ShowActivated=false;w.ShowInTaskbar=false;
        list=(ListBox)w.FindName("Outline");
        var doc=(TreeSession)Field("session");
        w.Show();Pulse();
        Check(list.Items.Count==1 && !doc.Dirty,"initial");
        NamePrompt("AddPeer","01 工程");
        NamePrompt("AddChild","草稿");
        NamePrompt("Rename","草图");
        NamePrompt("AddChild","初版");
        list.SelectedItem=Item("01 工程"); Pulse();
        NamePrompt("AddPeer","02 交付");
        Check(Items().SequenceEqual(new[]{"","01 工程",@"01 工程\草图",@"01 工程\草图\初版","02 交付"}),"creation and rename");
        Check(Drag(@"01 工程\草图","02 交付",.5),"drag center");
        Check(Items().Contains(@"02 交付\草图\初版"),"branch moved");
        Check(!Drag("02 交付",@"02 交付\草图",.5),"reject cycle");
        Check(Drag("02 交付","01 工程",.1) && Items()[1]=="02 交付","drag before");
        Check(Drag("02 交付","01 工程",.9) && Items()[1]=="01 工程","drag after");
        Check(Drag(@"02 交付\草图","",.5) && Items().Contains(@"草图\初版"),"drag back to root");
        Click("Undo");Check(Items().Contains(@"02 交付\草图\初版"),"undo");
        Click("Redo");Check(Items().Contains(@"草图\初版"),"redo");
        list.SelectedItem=Item("草图");Pulse();
        var parents=(ComboBox)w.FindName("Parents");
        Check(!parents.Items.Cast<ComboBoxItem>().Any(i=>((string)i.Tag).Contains("初版")),"exclude descendants");
        parents.SelectedItem=parents.Items.Cast<ComboBoxItem>().Single(i=>(string)i.Tag=="01 工程");
        Click("Move");Check(Items().Contains(@"01 工程\草图\初版"),"move drop-down");
        list.SelectedItem=Item("02 交付");Pulse();
        Click("Up");Check(Items()[1]=="02 交付","up");
        Click("Down");Check(Items()[1]=="01 工程","down");
        Click("Toggle");Check(list.Items.Count==3,"collapse");
        Click("Toggle");Check(list.Items.Count==5,"expand");
        Check(!File.Exists(file),"no auto writes");
        doc.Current="01 工程"; doc.Remove();Check(doc.Paths.SequenceEqual(new[]{"02 交付"}),"remove");
        doc.Undo();Check(doc.Paths.Length==4,"undo delete");
        Check(doc.SaveConfirmed()==null,"initial save");
        Check(!doc.Dirty && File.Exists(file),"saved");
        var initial=File.ReadAllBytes(file);
        var other=new TreeSession(file);
        Check(other.Paths.SequenceEqual(doc.Paths),"read saved");
        other.Add("","新目录");other.Reload();Check(!other.Dirty && other.Paths.SequenceEqual(doc.Paths),"reload");
        string longName=new string('Q',240);
        other.Add("",longName);Fails(()=>other.SaveConfirmed(),"too long, no changes");
        Check(initial.SequenceEqual(File.ReadAllBytes(file)),"existing data preserved");
        string concurrent=Path.Combine(scratch,"concurrent.txt");
        var later=new TreeSession(concurrent);later.Add("","ours");
        using(var sw=new StreamWriter(File.Open(concurrent,FileMode.CreateNew)))sw.WriteLine("theirs");
        Fails(()=>later.SaveConfirmed(),"external changes");
        Check(File.ReadAllText(concurrent).Trim()=="theirs","conflict no writes");
        string project=Directory.CreateDirectory(Path.Combine(scratch,"new-project")).FullName;
        string[] complete=Folders.Normalize(otherSafe(file));
        string request=null;
        Check(FixedApp.CreateProject(project,complete,x=>request=x)==5 && request==Path.Combine(project,FixedApp.ProjectName) &&
            Directory.Exists(Path.Combine(request,@"01 工程\草图\初版")),"created from saved hierarchy");
        Check(!Directory.Exists(Path.Combine(request,"草图")),"no stray siblings");
        w.Close();app.Shutdown();
        Console.WriteLine("UI + template IO: PASS "+count);
    }
    static string[] otherSafe(string file){return File.ReadAllLines(file,Encoding.UTF8).Select(x=>FixedApp.ProjectName+"\\"+x).ToArray();}
    [STAThread] static int Main()
    {
        try {Run();return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
