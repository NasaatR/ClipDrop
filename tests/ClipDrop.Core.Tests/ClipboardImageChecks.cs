using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClipDrop.Core;

internal static class ClipboardImageChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var owner = new IntPtr(12);
        var other = new IntPtr(34);
        var initial = new ClipboardImageStamp(100, owner, 5);
        check(!initial.MayRead(initial, true), "An existing Figma PNG does not satisfy a new click");
        var announced = new ClipboardImageStamp(100, owner, 6);
        check(announced.MayRead(initial, true) && !announced.Accepts(initial, announced, true),
              "A clipboard update lets the request read delayed PNG without accepting the previous sequence");
        var rendered = announced with { Sequence = 101 };
        check(rendered.Accepts(initial, announced, true),
              "A PNG whose sequence advances during rendering satisfies the request");
        var helper = new ClipboardImageStamp(101, other, 6);
        check(helper.MayRead(initial, true) && helper.Accepts(initial, helper, true),
              "A fresh image attributed to another Figma process can complete the request");
        check(!helper.MayRead(initial, false) && !helper.Accepts(initial, announced, true),
              "Another app's update or owner replacement does not satisfy the request");
        check(!default(ClipboardImageStamp).Accepts(initial, default, true),
              "Clipboard access denied cannot satisfy the request");

        var assets = new AssetStore(Path.Combine(root, "figma-assets"));
        var first = new byte[] { 2, 3, 5, 7 };
        var paths = new string[6];
        Parallel.For(0, paths.Length, index => { paths[index] = assets.WriteFigmaPng(first); });
        var second = assets.WriteFigmaPng(new byte[] { 2, 3, 5, 11 });
        check(paths.Distinct().Count() == 1 && paths[0] != second && File.ReadAllBytes(paths[0]).SequenceEqual(first) &&
              Directory.EnumerateFiles(assets.Root).Count() == 2,
              "Concurrent saves of identical Figma bytes reuse one atomic asset and different bytes remain separate");
    }
}
