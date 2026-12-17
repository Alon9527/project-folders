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
    static void Run()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        string bin=AppDomain.CurrentDomain.BaseDirectory;
        string main=Path.Combine(bin,FixedApp.Filename);
        var saved=new Catalog(main);
        editor=new OutlineEditor(main,typeof(FixedApp).Assembly.Location,true);
        w=editor.View;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Opacity=0;w.Left=-15000;w.Top=-15000;
        w.ShowActivated=false;w.ShowInTaskbar=false;list=(ListBox)w.FindName("Outline");w.Show();Pulse();
        var picker=(ComboBox)w.FindName("PresetPicker");
        Check(picker.Items.Count==3 && picker.SelectedIndex==0,"picker");
        Check(((CheckBox)w.FindName("Cascade")).IsChecked==true,"switch");
        foreach(int index in new[]{1,2,0,2,1,0})
        {
            picker.SelectedIndex=index;Pulse();
            string id=saved.Items[index].Id;
            Check((string)Field("active")==id && picker.SelectedIndex==index,"active "+index);
            Check(Items().Skip(1).SequenceEqual(new TreeSession(saved.FileFor(id)).Paths),"outline "+index);
            Check(((Button)w.FindName("MakeDefault")).IsEnabled==(index!=0),"set default state");
            Check(new Catalog(main).DefaultId=="base","select does not overwrite default");
        }
        Click("Reload");Check(picker.Items.Count==3,"reload");
        w.Close();
        string scratch=Path.Combine(bin,"template-test-"+Guid.NewGuid().ToString("N").Substring(0,8));
        Directory.CreateDirectory(scratch);
        string file=Path.Combine(scratch,FixedApp.Filename);
        File.Copy(main,file,false);
        editor=new OutlineEditor(file,typeof(FixedApp).Assembly.Location,true);
        w=editor.View;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Opacity=0;w.Left=-15000;w.Top=-15000;
        w.ShowActivated=false;w.ShowInTaskbar=false;list=(ListBox)w.FindName("Outline");w.Show();Pulse();
        picker=(ComboBox)w.FindName("PresetPicker");
        NamePrompt("AddPeer","新目录");
        NamePrompt("CopyPreset","短片 A&B");
        Check(picker.Items.Count==2 && picker.SelectedIndex==1,"save as");
        var cat=new Catalog(file);
        Check(cat.Items[1].Name=="短片 A&B","persist name");
        var copy=FixedApp.Plan(file,cat.Items[1].Id);
        Check(copy.Last()==FixedApp.ProjectName+@"\新目录","copied draft");
        Check(copy.Length==20 && FixedApp.Plan(file,null).Length==19,"source independent");
        Check(File.ReadAllBytes(main).SequenceEqual(File.ReadAllBytes(file)),"base copy byte preservation");
        picker.SelectedIndex=0;Pulse();Check(list.Items.Count==19,"source tree");
        picker.SelectedIndex=1;Pulse();Check(list.Items.Count==20,"saved tree");
        NamePrompt("NewPreset","空白模板");
        Check(list.Items.Count==1 && (string)Field("draftName")=="空白模板","draft");
        Check(new Catalog(file).Items.Count==2,"no blank pending command");
        NamePrompt("RenamePreset","空白模板2");
        Check((string)Field("draftName")=="空白模板2","rename draft");
        NamePrompt("AddPeer","镜头");
        Check(Items().SequenceEqual(new[]{"","镜头"}),"add to blank tree");
        // Test teardown, discard the isolated transient draft without using external windows.
        typeof(OutlineEditor).GetMethod("OpenPreset",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(editor,new object[]{"base"});
        w.Close();app.Shutdown();
        Console.WriteLine("PASS multi-template controls: "+count);
    }
    [STAThread]static int Main(){try{Run();return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
}
