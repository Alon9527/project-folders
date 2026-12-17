using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ProjectFolders
{
    public static class TreeChecks
    {
        private sealed class Suite
        {
            public int Count;

            public void Expect(bool ok, string label)
            {
                if (!ok) throw new InvalidOperationException("Tree check failed: " + label);
                Count++;
            }

            public void Paths(TemplateTree tree, params string[] expected)
            {
                Expect(tree.Paths.SequenceEqual(expected), "expected [" +
                    String.Join(", ", expected) + "] but got [" + String.Join(", ", tree.Paths) + "]");
            }

            public void RoundTrip(TemplateTree tree)
            {
                string[] before = tree.Paths.ToArray();
                var reloaded = new TemplateTree(tree.Export());
                Expect(before.SequenceEqual(reloaded.Paths), "export and reload preserve the entire tree");
                Expect(before.SequenceEqual(tree.Paths), "export does not change the tree");
            }

            public void Reject(TemplateTree tree, Action action, string label)
            {
                string[] before = tree.Paths.ToArray();
                bool rejected = false;
                try { action(); }
                catch (IOException) { rejected = true; }
                catch (ArgumentException) { rejected = true; }
                catch (InvalidOperationException) { rejected = true; }
                catch (KeyNotFoundException) { rejected = true; }
                Expect(rejected, "expected rejection of " + label);
                Expect(tree.Paths.SequenceEqual(before), "failed operation changed tree: " + label);
            }
        }

        public static int Run()
        {
            var test = new Suite();
            var empty = new TemplateTree(new string[0]);
            test.Paths(empty);
            test.Reject(empty, () => empty.Export(), "empty template");
            test.Expect(empty.Add("", "01 资料") == "01 资料", "add first root folder");
            test.Expect(empty.Add("01 资料", "样品 [A] & 50%") == @"01 资料\样品 [A] & 50%", "special characters");
            test.Expect(empty.Add("", "02 工程") == "02 工程", "add empty folder");
            test.Paths(empty, "01 资料", @"01 资料\样品 [A] & 50%", "02 工程");
            test.Expect(empty.Export().SequenceEqual(new[] { @"01 资料\样品 [A] & 50%", "02 工程" }),
                "leaf-only export includes empty folders");
            test.RoundTrip(empty);

            var tree = new TemplateTree(new[] { @"A\Raw\原始", @"A\Edit", @"B\Raw", "C" });
            test.Paths(tree, "A", @"A\Raw", @"A\Raw\原始", @"A\Edit", "B", @"B\Raw", "C");
            test.Reject(tree, () => tree.Add("", "a"), "case-insensitive root duplicate");
            test.Reject(tree, () => tree.Add("A", "RAW"), "sibling duplicate");
            test.Reject(tree, () => tree.Rename(@"A\Edit", "raw"), "rename collision");
            test.Reject(tree, () => tree.Move(@"A\Raw", "B", -1), "destination collision");
            test.Reject(tree, () => tree.Move("A", "A", 0), "self drop");
            test.Reject(tree, () => tree.Move("A", @"A\Raw\原始", -1), "descendant drop");
            test.Reject(tree, () => tree.Move(@"A\Raw", @"A\Raw\原始", 0), "nested cycle");
            test.Reject(tree, () => tree.Remove(""), "delete root");
            test.Reject(tree, () => tree.Rename("", "Root"), "rename root");
            test.Reject(tree, () => tree.Move("", "C", 0), "move root");
            test.Reject(tree, () => tree.Add("missing", "new"), "missing parent");
            test.Reject(tree, () => tree.Move("C", "missing", 0), "missing destination");
            test.Reject(tree, () => tree.Move("A", "B", 2), "index beyond child count");
            test.Reject(tree, () => tree.Move("A", "B", -2), "negative index other than append");
            foreach (string invalid in new[] { "", "  ", ".", "..", @"a\b", "a/b", "c:", "a?", "end.",
                                                "end ", "CON", "nul.txt", "LPT1", new string('x', 256) })
            {
                test.Reject(tree, () => tree.Add("A", invalid), "invalid add: " + invalid);
                test.Reject(tree, () => tree.Rename("A", invalid), "invalid rename: " + invalid);
            }
            test.RoundTrip(tree);

            test.Expect(tree.Rename(@"A\Raw", "源素材") == @"A\源素材", "rename branch");
            test.Paths(tree, "A", @"A\源素材", @"A\源素材\原始", @"A\Edit", "B", @"B\Raw", "C");
            test.Expect(tree.Move(@"A\源素材", "B", 0) == @"B\源素材", "move branch before first child");
            test.Paths(tree, "A", @"A\Edit", "B", @"B\源素材", @"B\源素材\原始", @"B\Raw", "C");
            test.Expect(tree.Move("A", "B", -1) == @"B\A", "append root below another branch");
            test.Paths(tree, "B", @"B\源素材", @"B\源素材\原始", @"B\Raw", @"B\A", @"B\A\Edit", "C");
            test.Expect(tree.Move(@"B\A", "", 1) == "A", "promote between root folders");
            test.Paths(tree, "B", @"B\源素材", @"B\源素材\原始", @"B\Raw", "A", @"A\Edit", "C");
            test.RoundTrip(tree);
            tree.Remove(@"B\源素材");
            test.Paths(tree, "B", @"B\Raw", "A", @"A\Edit", "C");
            tree.Remove(@"B\Raw");
            test.Expect(tree.Export().SequenceEqual(new[] { "B", @"A\Edit", "C" }), "former parent becomes leaf");
            tree.Remove("A");
            test.Paths(tree, "B", "C");
            test.RoundTrip(tree);
            tree.Remove("B");
            tree.Remove("C");
            test.Paths(tree);
            test.Reject(tree, () => tree.Export(), "empty after last deletion");

            // Test all before/after slots in the original sibling list, including adjacent no-ops.
            string[] names = { "one", "two", "three", "four" };
            for (int source = 0; source < names.Length; source++)
            for (int slot = -1; slot <= names.Length; slot++)
            {
                var ordered = new TemplateTree(names.Select(n => @"P\" + n + @"\child"));
                string moved = @"P\" + names[source];
                test.Expect(ordered.Move(moved, "P", slot) == moved, "same-parent move path");
                int cut = slot == -1 ? names.Length : slot;
                var expected = names.Take(cut).Where(n => n != names[source])
                    .Concat(new[] { names[source] }).Concat(names.Skip(cut).Where(n => n != names[source]));
                test.Expect(ordered.Export().SequenceEqual(expected.Select(n => @"P\" + n + @"\child")),
                    "ordering with subtree at source " + source + " and slot " + slot);
                test.RoundTrip(ordered);
            }
            return test.Count;
        }
    }
}
