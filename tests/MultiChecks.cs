using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using ProjectFolders;
using ShellMenu = ProjectFolders.Menu;

class Checks
{
    static int passed;
    static void Check(bool value, string label)
    {
        if(!value) throw new Exception("failed: "+label);
        passed++;
    }
    static void Reject(Action op,string label)
    {
        try { op(); }
        catch(IOException) { passed++; return; }
        throw new Exception("expected error: "+label);
    }
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();
    [STAThread]
    static int Main()
    {
        try
        {
            SetProcessDPIAware();
            string job = AppDomain.CurrentDomain.BaseDirectory;
            string exe = typeof(Folders).Assembly.Location;
            string root = Path.Combine(job, "check");
            Check(!Directory.Exists(root),"fresh scratch");
            passed+=CoreChecks.Run(root);
            passed+=TreeChecks.Run();
            passed+=CatalogChecks14.Run(Directory.CreateDirectory(Path.Combine(job,"catalog-checks")).FullName);
            Console.WriteLine("Core ready: "+passed);
            string[] sample=FixedApp.Load();
            const string project="[请修改项目名称]";
            string[] previous=Folders.Normalize(File.ReadAllLines(Path.Combine(job,FixedApp.Filename),Encoding.UTF8));
            Check(sample.Length==previous.Length+1,"only one new folder");
            Check(sample[0]==project && sample.Count(p=>!p.Contains("\\"))==1,"one project root with exact name");
            Check(sample.Skip(1).SequenceEqual(previous.Select(x=>project+"\\"+x)), "same full template within placeholder");
            string taken=Directory.CreateDirectory(Path.Combine(job,"conflict")).FullName;
            string takenFile=Path.Combine(taken,project);
            using (var f=File.Open(takenFile, FileMode.CreateNew)) f.WriteByte(83);
            Reject(()=>Folders.Create(taken,sample),"file at project path");
            Check(File.ReadAllBytes(takenFile).SequenceEqual(new byte[]{83}) && !Directory.EnumerateDirectories(taken).Any(),"preserve file");
            string existing=Directory.CreateDirectory(Path.Combine(job,"existing")).FullName;
            string under=Directory.CreateDirectory(Path.Combine(existing,project)).FullName;
            string note=Path.Combine(under,"已有项目.txt");
            using(var f=File.Open(note,FileMode.CreateNew)) f.WriteByte(54);
            Check(Folders.Create(existing,sample)==previous.Length,"fill existing");
            Check(Folders.Create(existing,sample)==0 && File.ReadAllBytes(note).SequenceEqual(new byte[]{54}),"preserve contents on repeat");
            string named=Directory.CreateDirectory(Path.Combine(existing,"已命名项目")).FullName;
            Check(Folders.Create(existing,sample)==0 && !Directory.EnumerateFileSystemEntries(named).Any(),"leave other projects alone");
            string blocked=Directory.CreateDirectory(Path.Combine(job,"nested conflict")).FullName;
            string parent=Directory.CreateDirectory(Path.Combine(blocked,project)).FullName;
            using(File.Open(Path.Combine(parent,"07 交付"), FileMode.CreateNew)){}
            Reject(()=>Folders.Create(blocked,new[]{project+@"\01 项目资料",project+@"\07 交付"}),"late conflict");
            Check(!Directory.EnumerateDirectories(parent).Any(),"no partial creation");
            string lengthTest=Directory.CreateDirectory(Path.Combine(job,"too long")).FullName;
            Reject(()=>Folders.Create(lengthTest,new[]{project+"\\"+new string('x',247-lengthTest.Length-1)}),"wrapper length counts");
            Check(!Directory.EnumerateDirectories(lengthTest).Any(),"no placeholder on length error");
            Reject(()=>ShellMenu.Command(@"C:\%V\test.exe",false),"unsafe executable placeholder");
            
            foreach(bool bg in new[]{false,true})
            {
                string marker=bg ? "%V" : "%1";
                string dir=Path.Combine(job,bg ? "空白处 A [B] & 100% (C) # !":"文件夹's 示例 1+2");
                Directory.CreateDirectory(dir);
                string template=ShellMenu.Command(exe,bg);
                Check(template.Contains(marker) && template.Contains("--create"),"command intact");
                int edits=0;
                Action<string> onEdit=path=>{
                    edits++;
                    Check(path==Path.Combine(dir,project),"only outer folder targeted");
                    Check(sample.All(p=>Directory.Exists(Path.Combine(dir,p))),"all directories before rename");
                    Check(Directory.GetDirectories(path,"*",SearchOption.AllDirectories).Length==previous.Length,"exact hierarchy");
                };
                Check(FixedApp.CreateProject(dir+@"\.",sample,onEdit)==sample.Length,"create new");
                Check(edits==1,"one edit when created");
                Check(FixedApp.CreateProject(dir,sample,onEdit)==0,"repeat");
                Check(edits==1,"repeat does not edit");
                Check(FixedApp.CreateProject(dir,new[]{project,project+@"\补充"},onEdit)==1,"supplement");
                Check(edits==1,"supplement does not edit");
                Check(Directory.GetDirectories(dir).Single()==Path.Combine(dir,project),"only placeholder at top");
            }
            int requested=0;
            Action<string> record=s=>requested++;
            Reject(()=>FixedApp.CreateProject(taken,sample,record),"existing file");
            Reject(()=>FixedApp.CreateProject(blocked,new[]{project,project+@"\07 交付"},record),"late conflict");
            Reject(()=>FixedApp.CreateProject(existing,new[]{"不是占位名"},record),"wrong root");
            Reject(()=>FixedApp.CreateProject(existing,new[]{project,@"外部路径"},record),"sibling denied");
            Reject(()=>FixedApp.CreateProject(existing,new[]{project,project+@"\..\bad"},record),"bad path");
            Check(requested==0,"failed creation never starts edit");
            Check(FixedApp.CreateProject(existing,sample,record)==0 && requested==0,"existing not edited");
            var manual=Directory.CreateDirectory(Path.Combine(job,"手动清单")).FullName;
            string[] custom=Folders.Normalize(new[]{project+@"\镜头\镜头 01",project+@"\素材",project+@"\镜头\镜头 02"});
            Check(FixedApp.CreateProject(manual,custom,record)==5 && requested==1,"custom hierarchy");
            var failedShell=Directory.CreateDirectory(Path.Combine(job,"shell unavailable")).FullName;
            Reject(()=>FixedApp.CreateProject(failedShell,sample,s=>{throw new IOException("unavailable");}),"unavailable shell");
            Check(sample.All(x=>Directory.Exists(Path.Combine(failedShell,x))),"all directories survive shell error");
            Console.WriteLine("PASS: "+passed+" checks");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex.ToString());return 1;}
    }
}
