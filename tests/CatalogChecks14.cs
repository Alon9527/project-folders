using System;
using System.IO;
using System.Linq;
using System.Text;

namespace ProjectFolders
{
    public static class CatalogChecks14
    {
        // The caller supplies a new, empty directory. No real user files are changed.
        static void NewBytes(string path, byte[] bytes)
        {
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                output.Write(bytes, 0, bytes.Length);
        }

        public static int Run(string root)
        {
            root = Folders.ExistingRoot(root);
            if (Directory.EnumerateFileSystemEntries(root).Any())
                throw new IOException("Catalog tests require a fresh empty folder.");
            int checks = 0;
            Action<bool, string> check = (ok, label) =>
            {
                if (!ok) throw new InvalidOperationException("Catalog check failed: " + label);
                checks++;
            };
            Action<Action, string> reject = (op, label) =>
            {
                try { op(); }
                catch (IOException) { checks++; return; }
                throw new InvalidOperationException("Catalog expected rejection: " + label);
            };
            string main = Path.Combine(root, "目录结构.txt");
            string index = Path.Combine(root, "模板索引.txt");
            const string a = "1234567890abcdef1234567890abcdef";
            const string b = "abcdefabcdefabcdefabcdefabcdef01";
            const string c = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            var catalog = new Catalog(main);
            var stale = new Catalog(main);
            check(catalog.Cascade && catalog.DefaultId == "base", "default cascade and id");
            check(catalog.Items.Count == 1 && catalog.Find("base").Name == "产品视觉", "legacy entry");
            check(catalog.FileFor("base") == main, "legacy path unchanged");
            check(catalog.FileFor(a) == Path.Combine(root, "模板", a + ".txt"), "stable path for unsaved template");
            check(!Directory.EnumerateFileSystemEntries(root).Any(), "reading has no side effects");
            reject(() => catalog.Remove("base"), "must retain one");
            reject(() => catalog.Find(a), "unknown id");
            reject(() => catalog.Rename(a, "样板"), "unknown rename");
            reject(() => catalog.Remove(a), "unknown removal");
            reject(() => catalog.Add("base", "新样板"), "legacy id already in use");
            foreach (string id in new[] { null, "", "BASE", a.ToUpperInvariant(), a + "0", a.Substring(1),
                                          "x" + a.Substring(1), "../test", @"..\test", @"C:\test", a + "\n" })
            {
                check(!Catalog.ValidId(id), "invalid id");
                reject(() => catalog.FileFor(id), "unsafe path");
                reject(() => catalog.Add(id, "无效"), "bad identifier");
            }
            foreach (string invalid in new[] { null, "", " ", "\t", "a\tb", "a\0b", "a\nb", "a\rb",
                                               " 首空格", "尾空格 ", "行\u2028间", "段\u2029落",
                                               new string('A', 41), "\ud800" })
            {
                reject(() => catalog.Add(a, invalid), "bad label");
                reject(() => catalog.Rename("base", invalid), "bad renamed label");
                check(catalog.Items.Count == 1 && catalog.Find("base").Name == "产品视觉", "rejected changes are atomic");
            }
            catalog.Add(a, "Video & 设计 [100%]");
            catalog.Add(b, new string('A', 40));
            reject(() => catalog.Add(c, "VIDEO & 设计 [100%]"), "duplicate label");
            reject(() => catalog.Rename(b, "video & 设计 [100%]"), "renamed duplicate");
            reject(() => catalog.Add(a, "other"), "duplicate id");
            catalog.Rename(b, "渲染");
            catalog.DefaultId = a;
            catalog.Cascade = false;
            check(new Catalog(main).Items.Count == 1 && !File.Exists(index), "unsaved changes are private");
            catalog.EnsureFolder();
            catalog.EnsureFolder();
            NewBytes(main, Encoding.UTF8.GetBytes("01 原模板"));
            NewBytes(catalog.FileFor(a), Encoding.UTF8.GetBytes(@"01 剪辑\代理"));
            NewBytes(catalog.FileFor(b), Encoding.UTF8.GetBytes("渲染输出"));
            catalog.SaveConfirmed();
            catalog.CheckCurrent();
            reject(stale.CheckCurrent, "index appeared in another session");
            var read = new Catalog(main);
            check(!read.Cascade && read.DefaultId == a, "remember disabled mode and chosen default");
            check(read.Items.Select(p => p.Id).SequenceEqual(new[] { "base", a, b }), "stable item order");
            check(read.Find(a).Name == "Video & 设计 [100%]" && read.Find(b).Name == "渲染", "labels round trip");
            check(File.ReadAllText(read.FileFor(a)) == @"01 剪辑\代理", "independent template");
            read.Rename(a, "短片");
            check(read.FileFor(a) == catalog.FileFor(a), "rename preserves template location");
            read.Remove("base");
            check(read.DefaultId == a && File.ReadAllText(main) == "01 原模板", "retire legacy entry, keep original");
            read.Remove(a);
            check(read.DefaultId == b && read.Items.Count == 1, "fallback after default removed");
            check(File.Exists(read.FileFor(a)), "removed file remains available");
            reject(() => read.Remove(b), "last custom entry");
            read.Cascade = true;
            var disk = new Catalog(main);
            check(!disk.Cascade && disk.Items.Count == 3 && disk.DefaultId == a, "unsaved edits do not leak");
            string plain = Directory.CreateDirectory(Path.Combine(root, "无签名")).FullName;
            string header = "ProjectFolders/1\n1\n" + b + "\n";
            NewBytes(Path.Combine(plain, "模板索引.txt"), Encoding.UTF8.GetBytes(header + b + "\t图片"));
            var plainRead = new Catalog(Path.Combine(plain, "目录结构.txt"));
            check(plainRead.Cascade && plainRead.DefaultId == b && plainRead.Items.Count == 1, "UTF8 without BOM, LF, no base");
            int seq = 0;
            foreach (string bad in new[] {
                "", "ProjectFolders/2\n1\nbase\nbase\t产品视觉", "ProjectFolders/1\nX\nbase\nbase\t样例",
                header, header + a + "\tMissing default", header + b + "\tOne\n" + b + "\tTwo",
                header + b + "\tAbc\n" + a + "\taBc", header + b + "\tUnsafe\tName", header + "../path\tBad",
                header + "invalid record"
            })
            {
                string dir = Directory.CreateDirectory(Path.Combine(root, "bad-" + (++seq))).FullName;
                NewBytes(Path.Combine(dir, "模板索引.txt"), Encoding.UTF8.GetBytes(bad));
                reject(() => new Catalog(Path.Combine(dir, "目录结构.txt")), "malformed index " + seq);
            }
            string broken = Directory.CreateDirectory(Path.Combine(root, "bad-utf8")).FullName;
            NewBytes(Path.Combine(broken, "模板索引.txt"), new byte[] { 0xc3, 0x28 });
            reject(() => new Catalog(Path.Combine(broken, "目录结构.txt")), "invalid UTF-8");
            string blocked = Directory.CreateDirectory(Path.Combine(root, "blocked")).FullName;
            NewBytes(Path.Combine(blocked, "模板"), new byte[0]);
            var conflict = new Catalog(Path.Combine(blocked, "目录结构.txt"));
            reject(conflict.EnsureFolder, "directory path occupied by file");
            reject(() => conflict.FileFor(a), "blocked file lookup");
            return checks;
        }
    }
}
