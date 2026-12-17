using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ProjectFolders
{
    // Hand the exact new folder to the shell. Do not synthesize keyboard input.
    public static class ExplorerRename
    {
        const uint OFASI_EDIT = 1;
        const uint OFASI_OPENDESKTOP = 2;
        const uint SHCNE_MKDIR = 0x00000008;
        const uint SHCNF_IDLIST_FLUSH = 0x00001000;

        [DllImport("ole32.dll")] static extern int OleInitialize(IntPtr reserved);
        [DllImport("ole32.dll")] static extern void OleUninitialize();
        [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int SHParseDisplayName(string path, IntPtr ctx, out IntPtr pidl, uint attrIn, IntPtr attrOut);
        [DllImport("shell32.dll", ExactSpelling=true)]
        static extern int SHOpenFolderAndSelectItems(IntPtr item, uint count, IntPtr children, uint flags);
        [DllImport("shell32.dll", ExactSpelling=true)]
        static extern void SHChangeNotify(uint evt, uint flags, IntPtr first, IntPtr second);

        public static void Begin(string folder)
        {
            if (!String.Equals(Path.GetFileName(folder), FixedApp.ProjectName, StringComparison.Ordinal) ||
                !Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint)!=0)
                throw new IOException("新目录已被移动或改名。");

            Marshal.ThrowExceptionForHR(OleInitialize(IntPtr.Zero));
            IntPtr item=IntPtr.Zero;
            try
            {
                Marshal.ThrowExceptionForHR(SHParseDisplayName(folder,IntPtr.Zero,out item,0,IntPtr.Zero));
                if(item==IntPtr.Zero) throw new IOException("资源管理器未识别新文件夹。");
                SHChangeNotify(SHCNE_MKDIR,SHCNF_IDLIST_FLUSH,item,IntPtr.Zero);
                uint flags=OFASI_EDIT;
                if (String.Equals(Path.GetDirectoryName(folder), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify), StringComparison.OrdinalIgnoreCase))
                    flags|=OFASI_OPENDESKTOP;
                // A zero child count means the absolute PIDL identifies the item itself.
                Marshal.ThrowExceptionForHR(SHOpenFolderAndSelectItems(item,0,IntPtr.Zero,flags));
            }
            finally
            {
                if (item!=IntPtr.Zero) Marshal.FreeCoTaskMem(item);
                OleUninitialize();
            }
        }
    }
}
