using System;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.Shadcn;
using AwAUI.Text.Testing;
using AwAUI.UI;
using WinTask.Engine;
using Xunit;

namespace WinTask.UI.HeadlessTests;

public sealed class ProcessTableHeadlessTests
{
    private sealed class UiHost
    {
        public RenderPipeline Pipeline { get; }
        public UIRoot Root { get; }

        public UiHost(Node root, float width = 1240, float height = 800)
        {
            Pipeline = new RenderPipeline(new TestTextEngine());
            Pipeline.SetViewport(new Size(width, height), 1f);
            Root = new UIRoot { Pipeline = Pipeline };
            Root.Mount(root);
            for (int i = 0; i < 8 && Root.NeedsFrame; i++)
            {
                Root.RunFrame();
            }
        }

        public List<Element> FindAll(Func<Element, bool> predicate)
        {
            var result = new List<Element>();
            var stack = new Stack<Element>();
            stack.Push(Root.RootElement);
            while (stack.Count > 0)
            {
                Element e = stack.Pop();
                if (predicate(e))
                {
                    result.Add(e);
                }

                for (int i = e.Children.Count - 1; i >= 0; i--)
                {
                    stack.Push(e.Children[i]);
                }
            }

            return result;
        }
    }

    [Fact]
    public void ProcessTable_realizes_only_visible_rows_for_1000_rows()
    {
        var table = new ProcessTable { Rows = ProcessRowFactory.CreateSynthetic(1000) };
        var host = new UiHost(table);

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        Element extent = Assert.Single(host.FindAll(e => e.GetAttribute("part") == "extent"));

        Assert.InRange(items.Count, 1, 40);
        Assert.Equal(32_000, extent.GetBoundingClientRect().Height, 1);
        Assert.Contains("Blender", host.Root.RootElement.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcessTable_scrolling_to_end_realizes_last_row()
    {
        var table = new ProcessTable { Rows = ProcessRowFactory.CreateSynthetic(1000) };
        var host = new UiHost(table);

        table.ScrollController.JumpTo(0, table.ScrollController.MaxOffset.Y);
        host.Root.RunFrame();
        host.Root.RunFrame();

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        Assert.Contains(items, e => e.GetAttribute("aria-posinset") == "1000");
        Assert.InRange(items.Count, 1, 40);
    }

    [Fact]
    public void ProcessTable_search_reduces_realized_range()
    {
        var table = new ProcessTable
        {
            Rows = ProcessRowFactory.CreateSynthetic(1000),
            Search = "Blender #0001",
        };
        var host = new UiHost(table);

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        Assert.Single(items);
        Assert.Contains("Blender #0001", host.Root.RootElement.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ShellPage_renders_with_shadcn_and_virtualized_table()
    {
        ShadcnTheme.Register();
        var host = new UiHost(new ShellPage(), 1240, 800);

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        Assert.InRange(items.Count, 1, 40);
        Assert.Contains("WinTask", host.Root.RootElement.TextContent, StringComparison.Ordinal);
        Assert.Contains("进程表", host.Root.RootElement.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void HeadlessPlatform_creates_window_with_contract_size()
    {
        var platform = new HeadlessPlatform();
        WindowImpl window = platform.CreateWindow(new WindowOptions { Title = "WinTask", Size = new Size(1240, 800), MinWidth = 960, MinHeight = 600 });

        Assert.Equal("Headless", platform.Name);
        Assert.NotNull(window);
        Assert.Single(platform.Windows);
    }
}
