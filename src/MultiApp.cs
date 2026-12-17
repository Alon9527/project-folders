using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("项目文件夹")]
[assembly: AssemblyProduct("项目文件夹 · 多模板目录编辑器")]
[assembly: AssemblyVersion("1.4.0.0")]

namespace ProjectFolders
{
    public static class FixedApp
    {
        public const string ProjectName="[请修改项目名称]";
        public const string Filename="目录结构.txt";
        const string Title="项目文件夹";
        static string Exe { get { return typeof(FixedApp).Assembly.Location; } }
        static string Config { get { return Path.Combine(Path.GetDirectoryName(Exe),Filename); } }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        public static string[] Load(){return Plan(Config,null);}
        public static string[] Plan(string config,string id)
        {
            var catalog=new Catalog(config);
            var chosen=catalog.Find(id??catalog.DefaultId);
            var path=catalog.FileFor(chosen.Id);
            if(!File.Exists(path))throw new IOException("找不到模板「"+chosen.Name+"」的清单。请从项目文件夹程序中检查该模板。");
            string[] children=Folders.Normalize(File.ReadAllLines(path,new UTF8Encoding(false,true)));
            return Folders.Normalize(Array.ConvertAll(children,child=>Path.Combine(ProjectName,child)));
        }
        public static int CreateProject(string target, string[] plan, Action<string> beginEdit)
        {
            string parent=Folders.ExistingRoot(target);
            if(plan==null || plan.Length==0 || plan[0]!=ProjectName ||
               Array.Exists(plan,x=>x!=ProjectName && (x==null || !x.StartsWith(ProjectName+"\\",StringComparison.Ordinal))))
                throw new IOException("项目清单缺少正确的外层文件夹。");
            bool createdRoot;
            int count=Folders.Create(parent,plan,out createdRoot);
            if(createdRoot)
            {
                string path=Path.Combine(parent,ProjectName);
                try { beginEdit(path); }
                catch(Exception ex)
                {
                    throw new IOException("项目已建好，但未能开始重命名。可选中该文件夹并按 F2。\r\n"+path+"\r\n"+ex.Message,ex);
                }
            }
            return count;
        }
        static void Error(Exception ex)
        {
            MessageBox.Show(ex.Message,Title,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        static void Manage()
        {
            var app = new System.Windows.Application();
            var editor = new OutlineEditor(Config,Exe,false);
            app.Run(editor.View);
        }
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if((args.Length==2 || (args.Length==4 && args[2]=="--template")) && args[0]=="--create")
                {
                    CreateProject(args[1],Plan(Config,args.Length==4?args[3]:null),ExplorerRename.Begin);
                    return 0;
                }
                if(args.Length!=0) throw new IOException("无法识别目标，请在文件夹中右键选择「创建项目文件夹」。");
                SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Manage();
                return 0;
            }
            catch(Exception ex){ Error(ex); return 1; }
        }
    }
}
