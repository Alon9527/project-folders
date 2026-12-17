using System;
using System.IO;
using System.Linq;
using System.Text;

namespace ProjectFolders
{
    public static class CoreChecks
    {
        public static int Run(string emptyTestRoot)
        {
            string root = Folders.FullRoot(emptyTestRoot);
            if (!Directory.Exists(root))
            {
                Folders.ExistingRoot(Path.GetDirectoryName(root));
                Directory.CreateDirectory(root);
            }
            root = Folders.ExistingRoot(root);
            if (Directory.EnumerateFileSystemEntries(root).Any())
                throw new InvalidOperationException("Test folder must be empty.");

            int count = 0;
            Action<bool, string> check = (ok, label) =>
            {
                if (!ok) throw new InvalidOperationException("Check failed: " + label);
                count++;
            };
            Action<Action, string> reject = (action, label) =>
            {
                try { action(); }
                catch (IOException) { count++; return; }
                throw new InvalidOperationException("Expected rejection: " + label);
            };

            string drive = Path.GetPathRoot(root);
            check(Folders.FullRoot(drive) == drive, "preserve drive root");
            check(Folders.FullRoot(drive + @"\.") == drive, "Explorer drive argument");
            check(Folders.FullRoot(root + @"\.") == root, "Explorer folder argument");
            check(Folders.FullRoot(root + @"\") == root, "trailing separator");
            foreach (string badRoot in new[] { "", ".", "relative", @"\folder", "C:relative", @"\\?\C:\", @"\\.\C:\" })
                reject(() => Folders.FullRoot(badRoot), "bad target " + badRoot);

            reject(() => Folders.Normalize(new[] { "", "   ", null }), "empty template");
            foreach (string bad in new[] {
                ".", "..", @"one\..\two", "a/./b", @"\absolute", @"C:\absolute", "C:relative",
                @"\\server\share", "a//b", "a/", "end.", "end ", "a:b", "a|b", "*", "a?b", "x\"y",
                "x<y", "a>b", "a\0b", "a\nb", new string('a', 256), "con", "prn", "Aux",
                "a/NUL.txt", "COM1.mov", "Lpt9", "CONIN$", "CONOUT$", "NUL .txt", "com¹", "LPT³"
            })
                reject(() => Folders.Normalize(new[] { "valid", bad }), "bad name " + bad);

            string[] paths = { "01 素材/Raw", @"01 素材\RAW", "01 素材", " ", @"01 素材\修图", "02 交付" };
            check(Folders.Normalize(paths).SequenceEqual(new[] { "01 素材", @"01 素材\Raw", @"01 素材\修图", "02 交付" }),
                "parent first, separator handling and case-insensitive duplicate removal");
            string target = Path.Combine(root, "中文 (样板) & 100% [A] ' #! $");
            Directory.CreateDirectory(target);
            check(Folders.Create(target + @"\.", paths) == 4, "create under special-character path");
            foreach (string part in new[] { @"01 素材\Raw", @"01 素材\修图", "02 交付" })
                check(Directory.Exists(Path.Combine(target, part)), "expected folder " + part);
            check(Directory.GetDirectories(target, "*", SearchOption.AllDirectories).Length == 4, "exact directory count");

            string marker = Path.Combine(target, @"01 素材\Raw\keep.txt");
            byte[] bytes = Encoding.UTF8.GetBytes("保留原始内容\r\n& 100%");
            using (FileStream stream = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(bytes, 0, bytes.Length);
            DateTime time = File.GetLastWriteTimeUtc(marker);
            check(Folders.Create(target, paths) == 0, "second invocation");
            check(Folders.Create(target, new[] { @"01 素材\Raw\补充", "02 交付" }) == 1, "add missing folder only");
            check(Directory.Exists(Path.Combine(target, @"01 素材\Raw\补充")), "missing folder now present");

            string early = Path.Combine(target, "early");
            reject(() => Folders.Create(target, new[] { "early/child", @"01 素材\Raw\keep.txt\child" }), "nested file conflict");
            check(!Directory.Exists(early), "conflict preflight");
            reject(() => Folders.Create(target, new[] { "early", "bad/NUL" }), "invalid final name");
            check(!Directory.Exists(early), "invalid name preflight");
            reject(() => Folders.Create(target, new[] { "early", new string('x', 248) }), "path length");
            check(!Directory.Exists(early), "length preflight");
            string missing = Path.Combine(target, "missing");
            reject(() => Folders.Create(missing, paths), "missing root");
            check(!Directory.Exists(missing), "do not create missing root");
            reject(() => Folders.Create(marker, paths), "file as root");
            check(File.ReadAllBytes(marker).SequenceEqual(bytes), "file unchanged");
            check(File.GetLastWriteTimeUtc(marker) == time, "file timestamp unchanged");
            check(Directory.GetDirectories(target, "*", SearchOption.AllDirectories).Length == 5, "no unexpected folders");
            return count;
        }
    }
}
