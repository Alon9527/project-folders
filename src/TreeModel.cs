using System;
using System.Collections.Generic;
using System.IO;

namespace ProjectFolders
{
    // All paths are relative to the immutable project root. No filesystem access.
    public sealed class TemplateTree
    {
        sealed class Node
        {
            internal string Name;
            internal Node Parent;
            internal readonly List<Node> Children = new List<Node>();

            internal Node(Node parent, string name)
            {
                Parent = parent;
                Name = name;
            }

            internal Node Child(string name)
            {
                return Children.Find(n => String.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
            }

            internal string ChildPath(string name)
            {
                var components = new Stack<string>();
                components.Push(name);
                for (Node n = this; n.Parent != null; n = n.Parent) components.Push(n.Name);
                return String.Join("\\", components);
            }
        }

        readonly Node root = new Node(null, String.Empty);

        public TemplateTree(IEnumerable<string> lines)
        {
            if (lines == null) throw new IOException("找不到目录清单。");
            foreach (string line in lines)
            {
                if (String.IsNullOrWhiteSpace(line)) continue;
                Node parent = root;
                foreach (string part in line.Replace('/', '\\').Split('\\'))
                {
                    ValidateName(part);
                    Node child = parent.Child(part);
                    if (child == null)
                    {
                        child = new Node(parent, part);
                        parent.Children.Add(child);
                    }
                    parent = child;
                }
            }
        }

        static void ValidateName(string name)
        {
            Folders.CheckName(name);
            if (name.Trim().Length != name.Length)
                throw new IOException("文件夹名称的开头和结尾不能有空格。");
        }

        Node Find(string path, bool allowRoot)
        {
            if (path == null) throw new IOException("请先选择文件夹。");
            if (path.Length == 0)
            {
                if (allowRoot) return root;
                throw new IOException("项目根目录不能修改。");
            }
            Node n = root;
            foreach (string part in path.Split('\\'))
            {
                n = n.Child(part);
                if (n == null) throw new IOException("目录清单中找不到「" + path + "」。");
            }
            return n;
        }

        static void CheckAvailable(Node parent, string name, Node except)
        {
            ValidateName(name);
            Node existing = parent.Child(name);
            if (existing != null && existing != except)
                throw new IOException("同一层已有「" + existing.Name + "」，请选择其他名称。");
        }

        public string Add(string parent, string name)
        {
            Node p = Find(parent, true);
            CheckAvailable(p, name, null);
            string path = p.ChildPath(name);
            p.Children.Add(new Node(p, name));
            return path;
        }

        public string Rename(string path, string name)
        {
            Node node = Find(path, false);
            CheckAvailable(node.Parent, name, node);
            string result = node.Parent.ChildPath(name);
            node.Name = name;
            return result;
        }

        public void Remove(string path)
        {
            Node node = Find(path, false);
            node.Parent.Children.Remove(node);
        }

        // Index is the gap before the old child at that index, or Count / -1 to append.
        public string Move(string source, string parent, int index)
        {
            Node node = Find(source, false);
            Node target = Find(parent, true);
            for (Node p = target; p != null; p = p.Parent)
                if (p == node) throw new IOException("不能将文件夹移入自身或其子目录。");
            CheckAvailable(target, node.Name, node);
            if (index == -1) index = target.Children.Count;
            if (index < 0 || index > target.Children.Count) throw new IOException("目标位置无效。");
            string result = target.ChildPath(node.Name);
            Node old = node.Parent;
            int from = old.Children.IndexOf(node);
            if (old == target)
            {
                if (from < index) index--;
                if (from == index) return result;
                old.Children.RemoveAt(from);
                old.Children.Insert(index, node);
            }
            else
            {
                // Allocate the new slot before releasing the old one.
                target.Children.Insert(index, node);
                old.Children.RemoveAt(from);
                node.Parent = target;
            }
            return result;
        }

        string[] Traverse(bool leavesOnly)
        {
            var result = new List<string>();
            var stack = new Stack<Node>();
            stack.Push(root);
            while (stack.Count != 0)
            {
                Node node = stack.Pop();
                if (node != root && (!leavesOnly || node.Children.Count == 0))
                    result.Add(node.Parent.ChildPath(node.Name));
                for (int i = node.Children.Count - 1; i >= 0; i--)
                    stack.Push(node.Children[i]);
            }
            return result.ToArray();
        }

        public string[] Paths { get { return Traverse(false); } }

        public string[] Export()
        {
            if (root.Children.Count == 0) throw new IOException("请至少添加一个文件夹再保存。");
            return Traverse(true);
        }
    }
}
