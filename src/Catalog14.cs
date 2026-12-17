using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ProjectFolders
{
    public class Preset
    {
        public string Id;
        public string Name;
    }

    // UTF-8 text: version, cascade flag, default ID, then ID<TAB>name in menu order.
    // Only IDs are used in file paths. Removing an entry never deletes a template.
    public sealed class Catalog
    {
        const string Header = "ProjectFolders/1";
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(true, true);
        static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        readonly string main, root, folder, index;
        readonly List<Preset> items = new List<Preset>();
        byte[] snapshot;

        public List<Preset> Items { get { return items; } }
        public string DefaultId { get; set; }
        public bool Cascade { get; set; }

        public Catalog(string mainFile)
        {
            Folders.CheckName(Path.GetFileName(mainFile));
            main = Folders.FullRoot(mainFile);
            root = Folders.ExistingRoot(Path.GetDirectoryName(main));
            folder = Path.Combine(root, "模板");
            index = Path.Combine(root, "模板索引.txt");
            if (Names.Equals(main, index) || Names.Equals(main, folder))
                throw new IOException("原模板路径与索引或模板目录冲突。");
            snapshot = ReadIndex();
            if (snapshot == null)
            {
                Add("base", "产品视觉");
                DefaultId = "base";
                Cascade = true;
                return;
            }
            try
            {
                string text = Utf8.GetString(snapshot);
                if (text.Length != 0 && text[0] == '\uFEFF') text = text.Substring(1);
                using (var input = new StringReader(text))
                {
                    if (input.ReadLine() != Header) throw new IOException("无法识别索引版本。");
                    string flag = input.ReadLine();
                    if (flag != "1" && flag != "0") throw new IOException("菜单开关值无效。");
                    Cascade = flag == "1";
                    DefaultId = input.ReadLine();
                    string line;
                    while ((line = input.ReadLine()) != null)
                    {
                        int tab = line.IndexOf('\t');
                        if (tab <= 0) throw new IOException("模板记录格式有误。");
                        Add(line.Substring(0, tab), line.Substring(tab + 1));
                    }
                    Find(DefaultId);
                }
            }
            catch (DecoderFallbackException ex) { throw new IOException("模板索引需要使用 UTF-8 编码。", ex); }
            catch (IOException ex) { throw new IOException("读取模板索引失败。\r\n" + ex.Message, ex); }
        }

        public static bool ValidId(string id)
        {
            return id == "base" || (id != null && id.Length == 32 &&
                id.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')));
        }

        static void RequireId(string id)
        {
            if (!ValidId(id)) throw new IOException("模板标识无效。");
        }

        static void RequireName(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Length > 40 || name.Trim() != name ||
                name.Any(c => Char.IsControl(c) || c == '\u2028' || c == '\u2029' || c == '\uFEFF'))
                throw new IOException("模板名限 1 至 40 个字符，首尾不能有空格，不能包含换行、制表符等控制字符。");
            try { Utf8.GetByteCount(name); }
            catch (EncoderFallbackException ex) { throw new IOException("模板名包含无效字符。", ex); }
        }

        public Preset Find(string id)
        {
            RequireId(id);
            Preset item = items.Find(p => p != null && p.Id == id);
            if (item == null) throw new IOException("模板已被移除或不存在，请重新选择。");
            return item;
        }

        public void Add(string id, string name)
        {
            RequireId(id);
            RequireName(name);
            if (items.Exists(p => p.Id == id)) throw new IOException("已存在相同标识的模板。");
            if (items.Exists(p => Names.Equals(p.Name, name))) throw new IOException("已有同名模板，请换一个名称。");
            items.Add(new Preset { Id = id, Name = name });
        }

        public void Rename(string id, string name)
        {
            Preset item = Find(id);
            RequireName(name);
            if (items.Exists(p => p != item && Names.Equals(p.Name, name)))
                throw new IOException("已有同名模板，请换一个名称。");
            item.Name = name;
        }

        public void Remove(string id)
        {
            Preset item = Find(id);
            if (items.Count == 1) throw new IOException("请至少保留一套模板。");
            items.Remove(item);
            if (DefaultId == id) DefaultId = items[0].Id;
        }

        static bool Exists(string path, bool isDirectory)
        {
            FileAttributes attrs;
            try { attrs = File.GetAttributes(path); }
            catch (FileNotFoundException) { return false; }
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                throw new IOException("模板和索引路径不能包含链接或重解析点。\r\n" + path);
            if (((attrs & FileAttributes.Directory) != 0) != isDirectory)
                throw new IOException("模板文件与目录重名，请检查路径。\r\n" + path);
            return true;
        }

        public string FileFor(string id)
        {
            RequireId(id);
            Folders.ExistingRoot(root);
            if (id == "base")
            {
                Exists(main, false);
                return main;
            }
            string path = Path.Combine(folder, id + ".txt");
            if (Exists(folder, true)) Exists(path, false);
            return path;
        }

        public void EnsureFolder()
        {
            Folders.ExistingRoot(root);
            if (!Exists(folder, true)) Directory.CreateDirectory(folder);
            Folders.ExistingRoot(folder);
        }

        byte[] ReadIndex()
        {
            Folders.ExistingRoot(root);
            return Exists(index, false) ? File.ReadAllBytes(index) : null;
        }

        public void CheckCurrent()
        {
            byte[] current = ReadIndex();
            if (snapshot == null ? current != null : current == null || !snapshot.SequenceEqual(current))
                throw new IOException("模板列表已被其他窗口修改。请重新载入后再操作。");
        }

        byte[] Encode()
        {
            Find(DefaultId);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var labels = new HashSet<string>(Names);
            var data = new StringBuilder(Header).Append("\r\n").Append(Cascade ? "1" : "0")
                .Append("\r\n").Append(DefaultId).Append("\r\n");
            foreach (Preset item in items)
            {
                if (item == null) throw new IOException("存在无效的模板记录。");
                RequireId(item.Id);
                RequireName(item.Name);
                if (!ids.Add(item.Id) || !labels.Add(item.Name)) throw new IOException("模板标识或名称重复。");
                data.Append(item.Id).Append('\t').Append(item.Name).Append("\r\n");
            }
            return Utf8.GetPreamble().Concat(Utf8.GetBytes(data.ToString())).ToArray();
        }

        // Only call after confirmation. Serialize independent editor windows and
        // recheck the original bytes before atomically publishing on the same volume.
        public void SaveConfirmed()
        {
            byte[] data = Encode();
            string lockId;
            using (var sha = SHA256.Create())
                lockId = BitConverter.ToString(sha.ComputeHash(Utf8.GetBytes(index.ToUpperInvariant()))).Replace("-", "");
            using (var gate = new Mutex(false, @"Local\ProjectFolders.Catalog." + lockId))
            {
                bool acquired = false;
                try
                {
                    try { acquired = gate.WaitOne(3000); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException("其他窗口正在保存模板，请稍后再试。");
                    CheckCurrent();
                    if (snapshot != null && snapshot.SequenceEqual(data)) return;
                    string temp = Path.Combine(root, "索引-" + Guid.NewGuid().ToString("N") + ".tmp");
                    using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(data, 0, data.Length);
                        stream.Flush(true);
                    }
                    if (!Exists(temp, false) || !data.SequenceEqual(File.ReadAllBytes(temp)))
                        throw new IOException("模板索引写入校验失败，原索引已保留。");
                    CheckCurrent();
                    if (snapshot == null) File.Move(temp, index);
                    else File.Replace(temp, index, null);
                    snapshot = data;
                }
                finally { if (acquired) gate.ReleaseMutex(); }
            }
        }
    }
}
