using System;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Shadcn;
using AwAUI.Text.Testing;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;
using WinTask.UI;

namespace WinTask.AotSmoke;

internal static class Program
{
    private static int Main()
    {
        ShadcnTheme.Register();

        var pipeline = new RenderPipeline(new TestTextEngine());
        pipeline.SetViewport(new Size(1240, 800), 1f);
        var root = new UIRoot { Pipeline = pipeline };
        var table = new ProcessTable
        {
            Rows = ProcessViewLogic.BuildView(ProcessRowFactory.CreateSynthetic(1000), null, ProcessSort.Default, ProcessViewMode.List),
            Columns = ProcessRow.DefaultColumns,
            Selected = new HashSet<ProcessKey>(),
        };
        root.Mount(table);
        for (int i = 0; i < 8 && root.NeedsFrame; i++)
        {
            root.RunFrame();
        }

        int realized = CountItems(root.RootElement);
        if (realized is < 1 or > 40)
        {
            throw new InvalidOperationException($"Unexpected realized row count: {realized}");
        }

        table.ScrollController.JumpTo(0, table.ScrollController.MaxOffset.Y);
        root.RunFrame();
        root.RunFrame();
        if (!HasLastRow(root.RootElement, 1000))
        {
            throw new InvalidOperationException("Last row was not realized after scrolling to end.");
        }

        Console.WriteLine($"WinTask AOT smoke passed: realized={realized}, rows=1000, shadcn=registered");
        return 0;
    }

    private static int CountItems(Element root)
    {
        int count = 0;
        var stack = new Stack<Element>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Element e = stack.Pop();
            if (e.GetAttribute("part") == "item")
            {
                count++;
            }

            for (int i = e.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(e.Children[i]);
            }
        }

        return count;
    }

    private static bool HasLastRow(Element root, int position)
    {
        string expected = position.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var stack = new Stack<Element>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Element e = stack.Pop();
            if (e.GetAttribute("part") == "item" && e.GetAttribute("aria-posinset") == expected)
            {
                return true;
            }

            for (int i = e.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(e.Children[i]);
            }
        }

        return false;
    }
}
