using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ProjectFolders
{
    public static class Folders
    {
        static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;
        static readonly HashSet<string> Reserved = new HashSet<string>(
            new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$" }
            .Concat("0123456789¹²³".SelectMany(n => new[] { "COM"+n, "LPT"+n })), IgnoreCase);

        public static string CheckName(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Length > 255 ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name.EndsWith(".") || name.EndsWith(" ") ||
                Reserved.Contains(name.Split('.')[0].TrimEnd(' ')))
                throw new IOException("文件夹名无效或是 Windows 保留名称「" + name + "」。");
            return name;
        }

        public static string[] Normalize(IEnumerable<string> lines)
        {
            var seen = new HashSet<string>(IgnoreCase);
            var result = new List<string>();
            foreach (string line in lines)
            {
                if (String.IsNullOrWhiteSpace(line)) continue;
                string rel = null;
                foreach (string part in line.Replace('/', '\\').Split('\\'))
                {
                    CheckName(part);
                    rel = rel == null ? part : rel + "\\" + part;
                    if (seen.Add(rel)) result.Add(rel);
                }
            }
            if (result.Count == 0) throw new IOException("还没有目录。请至少填写一个文件夹名。");
            return result.ToArray();
        }

        public static string FullRoot(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || path.StartsWith(@"\\?\") || path.StartsWith(@"\\.\") ||
                !(path.StartsWith(@"\\") || (path.Length >= 3 && Char.IsLetter(path[0]) && path[1] == ':' && path[2] == '\\')))
                throw new IOException("请选择资源管理器中的实际文件夹。");
            string full = Path.GetFullPath(path);
            string root = Path.GetPathRoot(full);
            return full.Length > root.Length ? full.TrimEnd('\\') : full;
        }

        static bool IsDirectory(string path)
        {
            FileAttributes flags;
            try { flags = File.GetAttributes(path); }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            if ((flags & FileAttributes.ReparsePoint) != 0)
                throw new IOException("为避免跳转到其他路径，已停止。检测到链接目录或重解析点\r\n" + path);
            if ((flags & FileAttributes.Directory) == 0)
                throw new IOException("已有同名文件，无法创建文件夹\r\n" + path);
            return true;
        }

        public static string ExistingRoot(string path)
        {
            string full = FullRoot(path);
            var chain = new Stack<string>();
            for (DirectoryInfo p = new DirectoryInfo(full); p != null; p = p.Parent) chain.Push(p.FullName);
            foreach (string part in chain)
                if (!IsDirectory(part)) throw new DirectoryNotFoundException("找不到目标目录\r\n" + part);
            return full;
        }

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true, ExactSpelling=true)]
        static extern bool CreateDirectoryW(string name, IntPtr security);

        public static int Create(string path, IEnumerable<string> lines)
        {
            bool firstCreated;
            return Create(path,lines,out firstCreated);
        }

        public static int Create(string path, IEnumerable<string> lines, out bool firstCreated)
        {
            firstCreated = false;
            string root = ExistingRoot(path);
            var plan = Normalize(lines).Select(x => Path.Combine(root, x)).ToArray();
            foreach (string item in plan)
            {
                if (item.Length > 247) throw new PathTooLongException("目录路径超过 247 个字符，请缩短名称或选择较浅的目录。\r\n" + item);
                IsDirectory(item);
            }
            int count = 0;
            try
            {
                foreach (string item in plan)
                {
                    ExistingRoot(Path.GetDirectoryName(item));
                    if (IsDirectory(item)) continue;
                    if (CreateDirectoryW(item, IntPtr.Zero))
                    {
                        if (item == plan[0]) firstCreated = true;
                        count++;
                        continue;
                    }
                    int error = Marshal.GetLastWin32Error();
                    if (error == 183 && IsDirectory(item)) continue;
                    throw new IOException(new Win32Exception(error).Message + "\r\n" + item);
                }
            }
            catch (Exception ex)
            {
                throw new IOException("已新建 " + count + " 个目录后停止，已建内容保留。解决问题后可以重试。\r\n" + ex.Message, ex);
            }
            return count;
        }
    }
}
