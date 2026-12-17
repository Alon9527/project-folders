using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Automation;
using Path=System.IO.Path;
using Shape=System.Windows.Shapes.Path;

namespace ProjectFolders
{
    public sealed class OutlineEditor
    {
        public readonly Window View;
        readonly string exe;
        TreeSession session;
        readonly HashSet<string> folded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly ListBox list;
        readonly ComboBox parents;
        readonly string dragId="ProjectTree-"+Guid.NewGuid().ToString("N");
        readonly Brush blue=Paint("#1B60D7"), gray=Paint("#63758F");
        readonly Dictionary<string,ListBoxItem> rows=new Dictionary<string,ListBoxItem>();
        string[] paths;
        bool rendering;
        Point press;
        string source;
        Border highlight;
        DateTime lastScroll;
        string hover;
        DateTime hoverSince;
        static Brush Paint(string hex) { var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);brush.Freeze();return brush; }
        T Get<T>(string name) where T:class {return (T)View.FindName(name);}
        Button B(string name){return Get<Button>(name);}
        TextBlock T(string name){return Get<TextBlock>(name);}
        void Bind(string name,Action action){B(name).Click+=(s,e)=>Guard(action);}
        void Guard(Action action){try{action();}catch(Exception ex){MessageBox.Show(View,ex.Message,"项目文件夹",MessageBoxButton.OK,MessageBoxImage.Warning);}}
        bool Confirm(string text){return MessageBox.Show(View,text,"项目文件夹",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;}
        void Info(string text, bool accent=false)
        {
            var box=T("Status"); box.Text=text; box.ToolTip=text; box.Foreground=accent?blue:gray;
        }
        public OutlineEditor(string config,string program,bool preview)
        {
            exe=program;
            using(var stream=typeof(OutlineEditor).Assembly.GetManifestResourceStream("Outline.xaml"))
                View=(Window)System.Windows.Markup.XamlReader.Load(stream);
            var work=SystemParameters.WorkArea;
            View.MinHeight=Math.Min(View.MinHeight,work.Height);
            View.MinWidth=Math.Min(View.MinWidth,work.Width);
            View.Width=Math.Min(View.Width,work.Width);
            View.Height=Math.Min(View.Height,Math.Max(View.MinHeight,work.Height-32));
            list=Get<ListBox>("Outline"); parents=Get<ComboBox>("Parents");
            mainFile=config;isolated=preview;InitProfiles(config,preview);
            Bind("Integration",Integration);
            Bind("AddPeer",()=>Prompt(false,false)); Bind("AddChild",()=>Prompt(true,false));
            Bind("Rename",()=>Prompt(false,true)); Bind("Remove",Remove);
            Bind("Undo",()=>Edit(session.Undo)); Bind("Redo",()=>Edit(session.Redo));
            Bind("Up",()=>Edit(()=>session.Shift(-1))); Bind("Down",()=>Edit(()=>session.Shift(1)));
            Bind("Toggle",ToggleAll);
            Bind("Move",()=>{
                var pick=parents.SelectedItem as ComboBoxItem;
                if(pick!=null) Edit(()=>session.Move(session.Current,(string)pick.Tag,-1));
            });
            Bind("Save",()=>Save());
            Bind("Reload",ReloadProfiles);
            parents.SelectionChanged+=(s,e)=>B("Move").IsEnabled=parents.SelectedItem!=null && session.Current!="" &&
                   (string)((ComboBoxItem)parents.SelectedItem).Tag!=TreeSession.Parent(session.Current);
            list.SelectionChanged+=(s,e)=>{
                if(rendering || list.SelectedItem==null)return;
                session.Current=(string)((ListBoxItem)list.SelectedItem).Tag;
                Inspector();
            };
            list.PreviewMouseLeftButtonDown+=MouseStart;
            list.PreviewMouseMove+=Drag;
            list.PreviewMouseLeftButtonUp+=(s,e)=>source=null;
            list.DragOver+=Over;
            list.DragLeave+=(s,e)=>ClearDrop();
            list.Drop+=Drop;
            list.PreviewMouseRightButtonDown+=Popup;
            list.PreviewKeyDown+=TreeKeys;
            View.PreviewKeyDown+=Shortcut;
            View.Closing+=(s,e)=>{
                if(!Changed)return;
                var answer=MessageBox.Show(View,"目录结构还有未保存的修改，要保存后退出吗？\n\n选择“否”会放弃这些修改。","项目文件夹",
                    MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Cancel);
                if(answer==MessageBoxResult.Cancel)e.Cancel=true;
                if(answer==MessageBoxResult.Yes){ e.Cancel=true;Guard(()=>{if(Save()) e.Cancel=false;}); }
            };
            View.Loaded+=(s,e)=>{ list.Focus(); };
            RefreshInstallation();
            Draw(false);
        }
        void ShowIntegration(int state)
        {
            T("MenuState").Text=state==2?"右键菜单已安装":state<0?"已安装其他副本":state==1?"右键菜单不完整":"右键菜单未安装";
            Get<System.Windows.Shapes.Ellipse>("Dot").Fill=Paint(state==2?"#139467":"#DC9225");
            B("Integration").Content=state==2?"移除菜单":state<0?"查看说明":"安装右键菜单";
            B("Integration").Background=state==2?Brushes.White:blue;
            B("Integration").Foreground=state==2?Paint("#2D425F"):Brushes.White;
        }
        readonly string mainFile;
        readonly bool isolated;
        Catalog catalog;
        ComboBox picker;
        CheckBox cascade;
        string active;
        string draftName;
        bool filling;
        bool stagedFile;
        bool Changed {get{return session.Dirty || draftName!=null;}}
        void InitProfiles(string file,bool preview)
        {
            catalog=new Catalog(file);
            active=catalog.DefaultId;
            picker=Get<ComboBox>("PresetPicker");
            cascade=Get<CheckBox>("Cascade");
            session=new TreeSession(catalog.FileFor(active));
            picker.SelectionChanged+=(s,e)=>{
                if(filling)return;
                var item=picker.SelectedItem as ComboBoxItem;
                if(item==null || (string)item.Tag==active)return;
                string id=(string)item.Tag;
                try
                {
                    if(Leave())OpenPreset(id);
                }
                catch(Exception ex){MessageBox.Show(View,ex.Message,"无法打开模板");}
                finally{FillProfiles();}
            };
            cascade.Click+=(s,e)=>{
                bool requested=cascade.IsChecked==true;
                try{Guard(()=>ToggleCascade(requested));}finally{FillProfiles();}
            };
            Bind("NewPreset",()=>NewPreset(false));
            Bind("CopyPreset",()=>NewPreset(true));
            Bind("MakeDefault",MakeDefault);
            Bind("RemovePreset",RemovePreset);
            Bind("RenamePreset",RenamePreset);
            FillProfiles();
        }
        void FillProfiles()
        {
            filling=true;
            try
            {
                picker.Items.Clear();
                foreach(Preset p in catalog.Items)
                {
                    string label=p.Name+(p.Id==catalog.DefaultId?"   ·   默认":"");
                    var option=new ComboBoxItem{Tag=p.Id,Content=label,ToolTip=label};
                    picker.Items.Add(option);
                    if(p.Id==active)picker.SelectedItem=option;
                }
                if(draftName!=null)
                {
                    var option=new ComboBoxItem{Tag=active,Content=draftName+"   ·   草稿"};
                    picker.Items.Add(option);picker.SelectedItem=option;
                }
                string def=catalog.Find(catalog.DefaultId).Name;
                cascade.IsChecked=catalog.Cascade;
                cascade.ToolTip="开启后，悬停「创建项目文件夹」选择模板。\n关闭后，单击直接使用「"+def+"」。";
                B("MakeDefault").IsEnabled=draftName==null && active!=catalog.DefaultId;
                B("MakeDefault").Content=active==catalog.DefaultId?"当前默认":"设为默认";
                B("MakeDefault").ToolTip="关闭二级菜单后，单击使用「"+def+"」。";
                B("RemovePreset").IsEnabled=draftName!=null || catalog.Items.Count>1;
                B("RemovePreset").Content=draftName!=null?"放弃草稿":"移除";
            }
            finally{filling=false;}
        }
        void OpenPreset(string id)
        {
            catalog.Find(id);
            var next=new TreeSession(catalog.FileFor(id));
            session=next; active=id;draftName=null;stagedFile=false;
            folded.Clear();FillProfiles();Draw(false);
        }
        bool Leave()
        {
            if(!Changed)return true;
            var result=MessageBox.Show(View,"当前模板有未保存的修改。切换前要保存吗？\n\n选择“否”会放弃这些修改。","切换模板",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Cancel);
            return result==MessageBoxResult.No || (result==MessageBoxResult.Yes && Save());
        }
        void ReloadProfiles()
        {
            if(Changed && !Confirm("放弃未保存的修改，重新读取已保存的模板？"))return;
            var next=new Catalog(mainFile);
            string id=next.Items.Any(p=>p.Id==active)?active:next.DefaultId;
            var doc=new TreeSession(next.FileFor(id));
            catalog=next;session=doc;active=id;draftName=null;stagedFile=false;
            folded.Clear();FillProfiles();Draw(false);RefreshInstallation();
            Info("已重新载入模板列表和目录结构。");
        }
        Catalog Modify()
        {
            catalog.CheckCurrent();
            var next=new Catalog(mainFile);
            catalog.CheckCurrent();
            return next;
        }
        void Publish(Catalog next)
        {
            if(isolated)next.SaveConfirmed();
            else Menu.UpdateAndSave(exe,next);
            catalog=next;
        }
        void RefreshInstallation()
        {
            int status=isolated?2:Menu.Status(exe);
            ShowIntegration(status);
            if(status==2 && !isolated && !Menu.Matches(exe,catalog))
            {
                T("MenuState").Text="菜单待同步";
                B("Integration").Content="同步菜单";
            }
        }
        void Integration()
        {
            if(isolated)return;
            int status=Menu.Status(exe);
            if(status<0)throw new IOException("发现另一份程序的同名菜单。请先从原位置移除旧菜单。");
            catalog.CheckCurrent();
            if(status==2 && Menu.Matches(exe,catalog))
            {
                if(!Confirm("移除当前用户的两个右键入口？所有模板和项目会保留。"))return;
                Menu.RemoveConfirmed(exe);
            }
            else
            {
                if(Changed && !Save())return;
                foreach(var preset in catalog.Items)FixedApp.Plan(mainFile,preset.Id);
                if(!Confirm("为当前用户安装或同步「创建项目文件夹」？\n\n"+(catalog.Cascade?"悬停可选择 "+catalog.Items.Count+" 套模板。":"单击直接使用「"+catalog.Find(catalog.DefaultId).Name+"」。")+"\n请保留程序、模板和索引的当前位置。"))return;
                Menu.Install(exe,catalog);
            }
            RefreshInstallation();
        }
        void ToggleCascade(bool enabled)
        {
            if(enabled==catalog.Cascade)return;
            string question=enabled?"开启二级菜单？悬停「创建项目文件夹」就能选择已保存的模板。":
                "关闭二级菜单？以后单击「创建项目文件夹」会直接使用「"+catalog.Find(catalog.DefaultId).Name+"」。";
            if(!Confirm(question+"\n\n将更新本机设置及已安装的右键入口。"))return;
            var next=Modify();next.Cascade=enabled;
            Publish(next);RefreshInstallation();
            Info(enabled?"二级菜单已开启。重新打开右键菜单即可选择模板。":"已切换到一键创建，默认使用「"+catalog.Find(catalog.DefaultId).Name+"」。",true);
        }
        bool Save()
        {
            if(!Changed)return true;
            if(session.Paths.Length==0)throw new IOException("请先新建至少一个文件夹。");
            catalog.CheckCurrent();
            if(draftName!=null)
            {
                var next=Modify();
                next.Add(active,draftName);
                if(!Confirm("保存新模板「"+draftName+"」并同步已安装的右键菜单？"))return false;
                if(!stagedFile || session.Dirty){session.SaveConfirmed();stagedFile=true;}
                Publish(next);draftName=null;stagedFile=false;
                FillProfiles();Toolbar();RefreshInstallation();
                Info("模板已保存。可以在上方列表切换，或设为默认。",true);
                return true;
            }
            if(!Confirm("更新「"+catalog.Find(active).Name+"」的 "+session.Paths.Length+" 个文件夹？\n\n保存前会备份原清单，已有项目保持原样。"))return false;
            string backup=session.SaveConfirmed();
            Toolbar();
            Info(backup==null?"模板已保存，下次创建生效。":"已保存。旧清单保存在对应的「模板备份」文件夹。",true);
            return true;
        }
        string AskName(string title,string initial,string hint,string skip)
        {
            var dialog=new Window{Title=title,Owner=View,WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=436,
                SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,FontFamily=View.FontFamily,FontSize=14,Foreground=View.Foreground,Background=Brushes.White};
            var panel=new StackPanel{Margin=new Thickness(22,18,22,19)};
            dialog.Content=panel;
            panel.Children.Add(new TextBlock{Text=hint,Foreground=gray,TextWrapping=TextWrapping.Wrap,FontSize=13,LineHeight=21});
            var text=new TextBox{Text=initial,MaxLength=40,Padding=new Thickness(8,7,8,7),Margin=new Thickness(0,12,0,7)};
            AutomationProperties.SetName(text,"模板名称");panel.Children.Add(text);
            var warn=new TextBlock{MinHeight=20,TextWrapping=TextWrapping.Wrap,Foreground=Paint("#B63037"),FontSize=12};panel.Children.Add(warn);
            var bar=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,9,0,0)};
            var cancel=new Button{Content="取消",IsCancel=true,Width=80,Style=(Style)View.FindResource(typeof(Button))};
            var ok=new Button{Content="确定",IsDefault=true,Width=86,Margin=new Thickness(9,0,0,0),Background=blue,Foreground=Brushes.White,Style=(Style)View.FindResource(typeof(Button))};
            bar.Children.Add(cancel);bar.Children.Add(ok);panel.Children.Add(bar);
            ok.Click+=(s,e)=>{
                try
                {
                    string name=text.Text.Trim();
                    var check=Modify();
                    if(skip==null)check.Add(Guid.NewGuid().ToString("N"),name);else check.Rename(skip,name);
                    if(name.StartsWith("@"))throw new IOException("模板名请不要以 @ 开头。");
                    dialog.DialogResult=true;
                }catch(Exception err){warn.Text=err.Message;text.Focus();text.SelectAll();}
            };
            dialog.Loaded+=(s,e)=>{text.Focus();text.SelectAll();};
            return dialog.ShowDialog()==true?text.Text.Trim():null;
        }
        void NewPreset(bool copy)
        {
            if(copy && session.Paths.Length==0)throw new IOException("请先添加至少一个文件夹。");
            if(!copy && !Leave())return;
            string initial=copy?(draftName??catalog.Find(active).Name)+" 副本":"";
            if(initial.Length>40)initial="";
            string name=AskName(copy?"另存为新模板":"新建模板",initial,
                copy?"复制当前目录树（含未保存的修改），同步模板列表及已安装的菜单。原模板不变。":"输入模板名称，然后在空白目录树添加文件夹。点击「保存模板」后才会出现在菜单中。",null);
            if(name==null)return;
            string id=Guid.NewGuid().ToString("N");
            var next=Modify();next.Add(id,name);next.EnsureFolder();
            var file=next.FileFor(id);
            if(File.Exists(file))throw new IOException("该模板的保存位置已被使用，请重试。");
            if(copy)
            {
                var template=new TemplateFile(file);
                if(template.Read().Paths.Length!=0 || File.Exists(file))throw new IOException("新清单位置已被占用。");
                template.SaveConfirmed(new TemplateTree(session.Paths));
                Publish(next);OpenPreset(id);RefreshInstallation();Info("已另存为「"+name+"」。原模板保持不变。",true);
            }
            else
            {
                var blank=new TreeSession(file);
                session=blank;draftName=name;active=id;stagedFile=false;folded.Clear();
                FillProfiles();Draw(false);Info("先点「新建一级」添加目录，再保存新模板。",true);
            }
        }
        void RenamePreset()
        {
            var name=AskName("模板改名",draftName??catalog.Find(active).Name,
                draftName==null?"更改列表和已安装菜单里的名称。已有项目不会改名。":"修改未保存的模板名称。",draftName==null?active:null);
            if(name==null)return;
            if(draftName!=null)draftName=name;
            else{var next=Modify();next.Rename(active,name);Publish(next);RefreshInstallation();}
            FillProfiles();Toolbar();
        }
        void MakeDefault()
        {
            if(draftName!=null || active==catalog.DefaultId)return;
            if(!Confirm("将「"+catalog.Find(active).Name+"」设为默认模板？\n关闭二级菜单后，单击右键选项会直接创建这套结构。"))return;
            if(session.Dirty && !Save())return;
            FixedApp.Plan(mainFile,active);
            var next=Modify();next.DefaultId=active;Publish(next);
            FillProfiles();RefreshInstallation();Info("默认模板已更新。",true);
        }
        void RemovePreset()
        {
            if(draftName!=null)
            {
                if(Confirm("放弃当前未保存的模板？"))OpenPreset(catalog.DefaultId);
                return;
            }
            var next=Modify();next.Remove(active);
            string change=active==catalog.DefaultId?"\n默认模板将改为「"+next.Find(next.DefaultId).Name+"」。":"";
            if(!Confirm("从列表和已安装的菜单移除「"+catalog.Find(active).Name+"」？"+change+
                (session.Dirty?"\n未保存的修改将丢失。":"")+"\n原清单和已有项目都将保留。"))return;
            var dest=new TreeSession(next.FileFor(next.DefaultId));
            Publish(next);active=catalog.DefaultId;session=dest;folded.Clear();
            FillProfiles();Draw(false);RefreshInstallation();Info("已移除模板，原清单保留在本机。");
        }
        void Prompt(bool child,bool rename)
        {
            string current=session.Current;
            if(rename && current=="")return;
            string parent=child?current:TreeSession.Parent(current);
            string action=rename?"重命名":"新建文件夹";
            var dialog=new Window{Title=action,Owner=View,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=426,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
                FontFamily=View.FontFamily,FontSize=14,Foreground=View.Foreground,Background=Brushes.White};
            var stack=new StackPanel{Margin=new Thickness(22,18,22,19)};
            dialog.Content=stack;
            string place=parent==""?"项目根目录":parent.Replace("\\","  /  ");
            stack.Children.Add(new TextBlock{Text="所在位置   "+place,ToolTip=place,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=gray,FontSize=12});
            var text=new TextBox{Text=rename?TreeSession.Name(current):"新建文件夹",Margin=new Thickness(0,12,0,7),Padding=new Thickness(8,7,8,7),MaxLength=255};
            AutomationProperties.SetName(text,"文件夹名称");stack.Children.Add(text);
            var warning=new TextBlock{TextWrapping=TextWrapping.Wrap,MinHeight=21,Foreground=Paint("#B63037"),FontSize=12};
            stack.Children.Add(warning);
            var bar=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,9,0,0)};
            var cancel=new Button{Content="取消",IsCancel=true,Width=80,Style=(Style)View.FindResource(typeof(Button))};
            var ok=new Button{Content=rename?"确定":"新建",IsDefault=true,Width=86,Margin=new Thickness(9,0,0,0),Background=blue,Foreground=Brushes.White,Style=(Style)View.FindResource(typeof(Button))};
            bar.Children.Add(cancel);bar.Children.Add(ok);stack.Children.Add(bar);
            ok.Click+=(s,e)=>{
                try{
                    if(rename) session.Rename(text.Text);
                    else session.Add(parent,text.Text);
                    dialog.DialogResult=true;
                }catch(Exception err){warning.Text=err.Message;text.Focus();text.SelectAll();}
            };
            dialog.Loaded+=(s,e)=>{text.Focus();text.SelectAll();};
            if(dialog.ShowDialog()==true) Draw(true);
        }
        void Remove()
        {
            string item=session.Current;
            if(item=="") return;
            int count=paths.Count(p=>TreeSession.IsUnder(p,item))-1;
            if(!Confirm("从模板删除「"+TreeSession.Name(item)+"」"+(count>0?"和它的 "+count+" 个子文件夹":"")+"？\n\n不会删除电脑上的文件夹。可以撤销。"))return;
            Edit(session.Remove);
        }
        void Edit(Action edit) {edit(); Draw(true);}
        void Toolbar()
        {
            bool dirty=Changed;
            B("Undo").IsEnabled=session.Undoable;B("Redo").IsEnabled=session.Redoable;
            B("Save").IsEnabled=dirty && paths.Length!=0;
            View.Title="项目文件夹   ·   1.4"+(dirty?"   ·   未保存":"");
            T("Count").Text=paths.Count(p=>TreeSession.Parent(p)=="")+" 个一级文件夹    /    共 "+paths.Length+" 个文件夹";
            Info(dirty?(paths.Length==0?"至少添加一个文件夹才能保存。":"有未保存的修改。保存后用于下次新建项目。"):catalog.Cascade?"二级菜单已开启   ·   右键可选择 "+catalog.Items.Count+" 套模板":"一键创建   ·   默认使用「"+catalog.Find(catalog.DefaultId).Name+"」",dirty);
        }
        void Inspector()
        {
            string current=session.Current;
            bool root=current=="";
            B("AddPeer").Content=root?"＋ 新建一级":"＋ 新建同级";
            B("Rename").IsEnabled=B("Remove").IsEnabled=B("AddChild").IsEnabled=!root;
            var siblings=session.Siblings(current);
            int idx=Array.IndexOf(siblings,current);
            B("Up").IsEnabled=idx>0; B("Down").IsEnabled=!root && idx>=0 && idx<siblings.Length-1;
            T("SelectedName").Text=root?"项目根目录":TreeSession.Name(current);
            T("SelectedName").ToolTip=T("SelectedName").Text;
            int children=paths.Count(p=>TreeSession.Parent(p)==current);
            T("Breadcrumb").Text=root?"新建后可直接输入项目名称。":
                (TreeSession.Parent(current)==""?"项目根目录":TreeSession.Parent(current).Replace("\\","  /  "))+
                (children==0?"":"   ·   "+children+" 个子文件夹");
            T("Breadcrumb").ToolTip=T("Breadcrumb").Text;
            parents.Items.Clear();
            parents.IsEnabled=!root;
            if(!root)
            {
                foreach(string path in new[]{""}.Concat(paths))
                {
                    if(TreeSession.IsUnder(path,current))continue;
                    string title=path==""?"项目根目录":path.Replace("\\"," / ");
                    var option=new ComboBoxItem{Tag=path,Content=title,ToolTip=title};
                    parents.Items.Add(option);
                    if(path==TreeSession.Parent(current))parents.SelectedItem=option;
                }
            }
            B("Move").IsEnabled=false;
        }

        Shape Graphic(string data,string fill,double width,double height)
        {
            return new Shape{Data=Geometry.Parse(data),Fill=Paint(fill),Width=width,Height=height,Stretch=Stretch.Fill,VerticalAlignment=VerticalAlignment.Center};
        }
        ListBoxItem Row(string path,int count,int depth)
        {
            bool root=path=="";
            bool closed=folded.Contains(path);
            var item=new ListBoxItem{Tag=path,Height=root?36:28};
            AutomationProperties.SetName(item,TreeSession.Name(path));
            var pad=new Border{Background=Brushes.Transparent,BorderThickness=new Thickness(0,2,0,2),BorderBrush=Brushes.Transparent,CornerRadius=new CornerRadius(5)};
            var line=new DockPanel{Margin=new Thickness(5+depth*21,0,13,0),LastChildFill=true};
            pad.Child=line; item.Content=pad;
            var expander=new Border{Width=24,Background=Brushes.Transparent};
            if(!root && count>0)
            {
                expander.Child=Graphic(closed?"M0,0 L5,4 L0,8 Z":"M0,0 L8,0 L4,5 Z","#72839B",closed?5:8,closed?8:5);
                expander.Cursor=Cursors.Hand;
                expander.PreviewMouseLeftButtonDown+=(s,e)=>{e.Handled=true; Collapse(path);};
            }
            line.Children.Add(expander);
            var glyph=new Grid{Width=18,Height=17,Margin=new Thickness(0,0,9,0)};
            var tab=Graphic("M0,2 Q0,0 2,0 L7,0 10,3 16,3 Q18,3 18,5 V14 Q18,16 16,16 L2,16 Q0,16 0,14 Z",root?"#1E52B5":"#DA9227",18,15);
            glyph.Children.Add(tab);
            var body=Graphic("M0,2 Q0,0 2,0 L16,0 Q18,0 18,2 L18,9 Q18,11 16,11 H2 Q0,11 0,9 Z",root?"#508AF0":"#FFCA58",18,11);
            body.VerticalAlignment=VerticalAlignment.Bottom;body.Margin=new Thickness(0,0,0,1);glyph.Children.Add(body);
            line.Children.Add(glyph);
            if(root || count>0)
            {
                var badge=new TextBlock{Text=root?"项目根目录":count.ToString(),Foreground=gray,FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,0,0)};
                DockPanel.SetDock(badge,Dock.Right);line.Children.Add(badge);
            }
            var name=new TextBlock{Text=TreeSession.Name(path),FontWeight=(root||depth==1)?FontWeights.SemiBold:FontWeights.Normal,
                TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,FontSize=13};
            line.Children.Add(name);
            item.ToolTip=root?"自动生成的外层项目文件夹":path;
            return item;
        }
        void Draw(bool focus)
        {
            double scroll=Scroll()==null?0:Scroll().VerticalOffset;
            rendering=true;
            paths=session.Paths;
            var all=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);
            if(!all.Contains(session.Current)) session.Current="";
            folded.RemoveWhere(p=>!all.Contains(p));
            for(string p=TreeSession.Parent(session.Current);p!="";p=TreeSession.Parent(p))folded.Remove(p);
            var groups=paths.ToLookup(TreeSession.Parent);
            rows.Clear();list.Items.Clear();
            var hidden=new HashSet<string>();
            foreach(string p in new[]{""}.Concat(paths))
            {
                string parent=TreeSession.Parent(p);
                if(p!="" && (hidden.Contains(parent)||folded.Contains(parent))){hidden.Add(p);continue;}
                int depth=p.Length==0?0:p.Count(c=>c=='\\')+1;
                var row=Row(p,groups[p].Count(),depth);
                rows[p]=row; list.Items.Add(row);
            }
            list.SelectedItem=rows[session.Current];
            rendering=false;
            Inspector();Toolbar();
            bool mayFold=paths.Any(p=>groups.Contains(p));
            B("Toggle").IsEnabled=mayFold;
            B("Toggle").Content=folded.Count>0?"全部展开":"全部折叠";
            if(focus)
            {
                var viewer=Scroll();
                if(viewer!=null)viewer.ScrollToVerticalOffset(scroll);
                var item=rows[session.Current];
                item.Focus();list.ScrollIntoView(item);
            }
        }
        void Collapse(string path)
        {
            if(path=="" || !paths.Any(p=>TreeSession.Parent(p)==path))return;
            if(!folded.Remove(path))folded.Add(path);
            session.Current=path;Draw(true);
        }
        void ToggleAll()
        {
            if(folded.Count>0)folded.Clear();
            else
            {
                foreach(string path in paths.Select(TreeSession.Parent))if(path!="")folded.Add(path);
                session.Current=session.Current.Split('\\')[0];
            }
            Draw(true);
        }
        void Shortcut(object sender,KeyEventArgs e)
        {
            var mods=Keyboard.Modifiers;
            if(mods!=ModifierKeys.Control)return;
            switch(e.Key)
            {
                case Key.S: Guard(()=>Save());break;
                case Key.Z: if(session.Undoable)Guard(()=>Edit(session.Undo));break;
                case Key.Y: if(session.Redoable)Guard(()=>Edit(session.Redo));break;
                case Key.N: Guard(()=>Prompt(false,false));break;
                default:return;
            }
            e.Handled=true;
        }
        void TreeKeys(object sender,KeyEventArgs e)
        {
            Key key=e.Key==Key.System?e.SystemKey:e.Key;
            if(Keyboard.Modifiers==ModifierKeys.Alt && (key==Key.Up||key==Key.Down))
            {
                e.Handled=true;if(session.Current!="") Guard(()=>Edit(()=>session.Shift(key==Key.Up?-1:1)));return;
            }
            if(Keyboard.Modifiers!=ModifierKeys.None)return;
            string p=session.Current;
            switch(key)
            {
                case Key.Insert:Guard(()=>Prompt(true,false));break;
                case Key.F2:Guard(()=>Prompt(false,true));break;
                case Key.Delete:Guard(Remove);break;
                case Key.Left:
                    if(p!="" && !folded.Contains(p) && paths.Any(c=>TreeSession.Parent(c)==p))Collapse(p);
                    else Select(TreeSession.Parent(p));
                    break;
                case Key.Right:
                    if(folded.Contains(p))Collapse(p);
                    else Select(paths.FirstOrDefault(c=>TreeSession.Parent(c)==p));
                    break;
                default:return;
            }
            e.Handled=true;
        }
        void Select(string path)
        {
            if(path==null || !rows.ContainsKey(path))return;
            var item=rows[path];item.IsSelected=true;item.Focus();list.ScrollIntoView(item);
        }
        ListBoxItem Hit(Point pt)
        {
            var hit=list.InputHitTest(pt) as DependencyObject;
            return hit==null?null:ItemsControl.ContainerFromElement(list,hit) as ListBoxItem;
        }
        void Popup(object sender,MouseButtonEventArgs e)
        {
            var row=Hit(e.GetPosition(list));if(row==null)return;
            e.Handled=true;
            Select((string)row.Tag);
            bool root=session.Current=="";
            var menu=new ContextMenu{FontFamily=View.FontFamily,FontSize=13};
            Action<string,string,Action> entry=(title,shortcut,run)=>{
                var m=new MenuItem{Header=title,InputGestureText=shortcut};
                m.Click+=(a,b)=>Guard(run);
                menu.Items.Add(m);
            };
            entry(root?"新建一级文件夹":"新建同级文件夹","Ctrl+N",()=>Prompt(false,false));
            if(!root)
            {
                entry("新建子文件夹","Insert",()=>Prompt(true,false));
                entry("重命名","F2",()=>Prompt(false,true));
                if(TreeSession.Parent(session.Current)!="")
                    entry("移回一级","",()=>Edit(()=>session.Move(session.Current,"",-1)));
                menu.Items.Add(new Separator());
                entry("从模板删除","Delete",Remove);
            }
            menu.PlacementTarget=row;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint;menu.IsOpen=true;
        }
        void MouseStart(object sender,MouseButtonEventArgs e)
        {
            press=e.GetPosition(list);
            var row=Hit(press); source=null;
            if(row==null || press.X<2)return;
            if(e.OriginalSource is DependencyObject)
            {
                var origin=e.OriginalSource as DependencyObject;
                var header=((DockPanel)((Border)row.Content).Child).Children[0] as Border;
                if(header.Child!=null && (origin==header || (origin is Visual && header.IsAncestorOf(origin))))return;
            }
            if(e.ClickCount==2)
            {
                e.Handled=true;Select((string)row.Tag);
                if(session.Current!="")Guard(()=>Prompt(false,true));
                return;
            }
            if((string)row.Tag!="")source=(string)row.Tag;
        }
        void Drag(object sender,MouseEventArgs e)
        {
            if(source==null || e.LeftButton!=MouseButtonState.Pressed)return;
            Point now=e.GetPosition(list);
            if(Math.Abs(now.X-press.X)<SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(now.Y-press.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            string from=source;source=null;
            if(!rows.ContainsKey(from))return;
            Select(from);
            var data=new DataObject();data.SetData(dragId,from,false);
            try{DragDrop.DoDragDrop(list,data,DragDropEffects.Move);}
            catch(System.Runtime.InteropServices.COMException){MessageBox.Show(View,"拖动未完成，请使用右侧的移动按钮。","项目文件夹");}
            finally{ClearDrop();hover=null;Toolbar();}
        }
        ScrollViewer Scroll()
        {
            if(list.Template==null)return null;
            return FindChild<ScrollViewer>(list);
        }
        static U FindChild<U>(DependencyObject obj) where U:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++)
            {
                DependencyObject child=VisualTreeHelper.GetChild(obj,i);
                U result=child as U ?? FindChild<U>(child);
                if(result!=null)return result;
            }
            return null;
        }
        void ClearDrop()
        {
            if(highlight!=null)
            {
                highlight.BorderBrush=Brushes.Transparent;
                highlight.BorderThickness=new Thickness(0,2,0,2);highlight.Background=Brushes.Transparent;highlight=null;
            }
        }
        bool Locate(DragEventArgs e,out string from,out string to,out int zone)
        {
            from=null; to="";zone=0;
            if(!e.Data.GetDataPresent(dragId,false))return false;
            from=e.Data.GetData(dragId,false) as string;
            if(String.IsNullOrEmpty(from)||!rows.ContainsKey(from))return false;
            var pt=e.GetPosition(list);
            var row=Hit(pt);
            if(row==null)return false;
            to=(string)row.Tag;
            if(TreeSession.IsUnder(to,from))return false;
            double y=e.GetPosition(row).Y;
            if(to!="") zone=y<row.ActualHeight*0.24?-1:y>row.ActualHeight*0.76?1:0;
            highlight=(Border)row.Content;
            if(zone==0)highlight.Background=Paint("#CCE0FF");
            else
            {
                highlight.BorderBrush=blue;
                highlight.BorderThickness=zone<0?new Thickness(0,2,0,0):new Thickness(0,0,0,2);
            }
            return true;
        }
        void Over(object sender,DragEventArgs e)
        {
            e.Handled=true;e.Effects=DragDropEffects.None;ClearDrop();
            if(!e.Data.GetDataPresent(dragId,false))return;
            Point pt=e.GetPosition(list);
            if((DateTime.UtcNow-lastScroll).TotalMilliseconds>100)
            {
                var sc=Scroll();
                if(sc!=null && (pt.Y<18 || pt.Y>list.ActualHeight-18))
                {
                    sc.ScrollToVerticalOffset(sc.VerticalOffset+(pt.Y<18?-30:30));
                    lastScroll=DateTime.UtcNow;
                }
            }
            string from,to;int zone;
            if(!Locate(e,out from,out to,out zone)) {Info("请拖到其他文件夹或行间位置。");return;}
            e.Effects=DragDropEffects.Move;
            Info((zone==0?"移入  ":zone<0?"插到前面  ":"插到后面  ")+(to==""?"项目根目录":to),true);
            if(hover!=to || zone!=0){hover=to;hoverSince=DateTime.UtcNow;}
            else if(folded.Contains(to) && (DateTime.UtcNow-hoverSince).TotalMilliseconds>720)
            {
                ClearDrop();folded.Remove(to);Draw(false);hover=null;
            }
        }
        void Drop(object sender,DragEventArgs e)
        {
            e.Handled=true;e.Effects=DragDropEffects.None; ClearDrop();
            string from,to;int zone;
            if(!Locate(e,out from,out to,out zone))return;
            ClearDrop();
            try { Edit(()=>session.MoveRelative(from,to,zone));e.Effects=DragDropEffects.Move; }
            catch(Exception ex){string reason=ex.Message;View.Dispatcher.BeginInvoke(new Action(()=>MessageBox.Show(View,reason,"无法移动",MessageBoxButton.OK,MessageBoxImage.Information)));}
        }
    }
}
