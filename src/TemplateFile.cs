using System;
using System.IO;
using System.Linq;
using System.Text;

namespace ProjectFolders
{
    public sealed class TemplateFile
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(true, true);
        readonly string file;
        readonly string directory;
        byte[] snapshot;
        bool loaded;

        public TemplateFile(string file)
        {
            if (String.IsNullOrWhiteSpace(file)) throw new IOException("请指定模板文件。");
            Folders.CheckName(Path.GetFileName(file));
            this.file = Path.GetFullPath(file);
            directory = Path.GetDirectoryName(this.file);
        }

        static bool Exists(string path)
        {
            FileAttributes attrs;
            try { attrs = File.GetAttributes(path); }
            catch (FileNotFoundException) { return false; }
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                throw new IOException("模板和备份不能使用链接或重解析点。\r\n" + path);
            return true;
        }

        static byte[] ReadBytes(string path)
        {
            Folders.ExistingRoot(Path.GetDirectoryName(path));
            if (!Exists(path)) return null;
            if ((File.GetAttributes(path) & FileAttributes.Directory) != 0)
                throw new IOException("模板路径被同名文件夹占用。\r\n" + path);
            return File.ReadAllBytes(path);
        }

        static TemplateTree Decode(byte[] bytes)
        {
            if (bytes == null) return new TemplateTree(new string[0]);
            string text;
            try { text = Utf8.GetString(bytes); }
            catch (DecoderFallbackException ex)
            {
                throw new IOException("模板编码无效，请用记事本将清单保存为 UTF-8。", ex);
            }
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            if (text.IndexOfAny(new[] { '\0', '\uFFFD', '\uFEFF' }) >= 0)
                throw new IOException("模板包含无法识别的字符，请检查名称并用 UTF-8 保存。");
            return new TemplateTree(text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        }

        public TemplateTree Read()
        {
            loaded = false;
            try
            {
                byte[] current = ReadBytes(file);
                TemplateTree tree = Decode(current);
                snapshot = current;
                loaded = true;
                return tree;
            }
            catch (Exception ex) { throw new IOException("读取目录模板失败。\r\n" + ex.Message, ex); }
        }

        void CheckSnapshot()
        {
            byte[] current = ReadBytes(file);
            if (snapshot == null ? current != null : current == null || !snapshot.SequenceEqual(current))
                throw new IOException("模板在编辑期间已被其他程序修改。请重新加载后再保存。");
        }

        static byte[] Encode(TemplateTree tree)
        {
            if (tree == null) throw new IOException("请先加载目录模板。");
            string[] lines = tree.Export();
            // Even at a drive root the project name and separator consume part of the path limit.
            foreach (string line in lines)
                if (@"D:\[请修改项目名称]\".Length + line.Length > 247)
                    throw new IOException("目录层级或名称过长，请缩短后再保存。\r\n" + line);
            byte[] body;
            try { body = Utf8.GetBytes(String.Join("\r\n", lines) + "\r\n"); }
            catch (EncoderFallbackException ex) { throw new IOException("文件夹名称包含无效字符。", ex); }
            byte[] bytes = Utf8.GetPreamble().Concat(body).ToArray();
            if (!Decode(bytes).Paths.SequenceEqual(tree.Paths, StringComparer.Ordinal))
                throw new IOException("目录层级或顺序校验失败，请检查文件夹名称。");
            return bytes;
        }

        // The caller obtains explicit confirmation in the editor before entering this method.
        public string SaveConfirmed(TemplateTree tree)
        {
            if (!loaded) throw new IOException("请先读取目录模板。");
            string pending = null;
            try
            {
                byte[] bytes = Encode(tree);
                CheckSnapshot();
                string id = Guid.NewGuid().ToString("N");
                string backup = null;
                if (snapshot != null)
                {
                    string folder = Path.Combine(directory, "模板备份");
                    if (!Exists(folder)) Directory.CreateDirectory(folder);
                    Folders.ExistingRoot(folder);
                    backup = Path.Combine(folder, "目录结构-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + id + ".txt");
                    if (Exists(backup)) throw new IOException("备份名称已存在，请重试。");
                }
                string temp = Path.Combine(directory, "模板-" + id + ".tmp");
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    pending = temp;
                    output.Write(bytes, 0, bytes.Length);
                    output.Flush(true);
                }
                byte[] staged = ReadBytes(temp);
                if (staged == null || !bytes.SequenceEqual(staged) ||
                    !Decode(staged).Paths.SequenceEqual(tree.Paths, StringComparer.Ordinal))
                    throw new IOException("写入后的目录校验失败。");
                if (backup != null)
                {
                    Folders.ExistingRoot(Path.GetDirectoryName(backup));
                    if (Exists(backup)) throw new IOException("备份名称已存在，请重试。");
                }
                CheckSnapshot();
                if (backup == null) File.Move(temp, file);
                else File.Replace(temp, file, backup);
                snapshot = bytes;
                return backup;
            }
            catch (Exception ex)
            {
                string extra = pending == null ? "" : "\r\n临时文件路径\r\n" + pending;
                throw new IOException("保存目录模板失败。\r\n" + ex.Message + extra, ex);
            }
        }
    }
}
