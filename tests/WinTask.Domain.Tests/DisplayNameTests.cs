using System.Threading.Tasks;

namespace WinTask.Domain.Tests;

public sealed class DisplayNameTests
{
    [Test]
    public async Task File_description_is_preferred_and_falls_back_to_product_name()
    {
        await Assert.That(ProcessFriendlyName.Resolve("explorer.exe", "Windows 资源管理器", "Microsoft Windows Operating System", null, chinese: true))
            .IsEqualTo("Windows 资源管理器");
        await Assert.That(ProcessFriendlyName.Resolve("QQPCTray.exe", null, "腾讯电脑管家", null, chinese: true))
            .IsEqualTo("腾讯电脑管家");
        await Assert.That(ProcessFriendlyName.Resolve("app.exe", "app.exe", "Microsoft® Windows® Operating System", null, chinese: true))
            .IsNull();
        await Assert.That(ProcessFriendlyName.Resolve("dwm.exe", "Desktop Window Manager", null, null, chinese: false))
            .IsEqualTo("Desktop Window Manager");
    }

    [Test]
    public async Task File_description_matching_executable_stem_keeps_main_application_name()
    {
        // ZCode.exe and magpie.exe ship a FileDescription equal to their executable stem (case-insensitive);
        // dropping it made the main process fall back to an arbitrary child role in group headers.
        await Assert.That(ProcessFriendlyName.Resolve("ZCode.exe", "ZCode", "ZCode", @"C:\Apps\ZCode.exe", chinese: true))
            .IsEqualTo("ZCode");
        await Assert.That(ProcessFriendlyName.Resolve("magpie.exe", "magpie", "magpie", @"C:\Apps\magpie.exe", chinese: true))
            .IsEqualTo("magpie");
        await Assert.That(ProcessFriendlyName.Resolve("ZCode.exe", "ZCode", "ZCode", @"C:\Apps\ZCode.exe --type=renderer --renderer-client-id=1", chinese: true))
            .IsEqualTo("页面渲染器");
        await Assert.That(ProcessFriendlyName.Resolve("magpie-bun.exe", "Bun", "Bun", "magpie-bun.exe run --preload app.js", chinese: true))
            .IsEqualTo("Bun");
    }

    [Test]
    public async Task Service_host_uses_hosted_service_display_name()
    {
        await Assert.That(ProcessFriendlyName.Resolve("svchost.exe", "Windows 服务主进程", null, null, "Diagnostic Policy Service", 1, chinese: true))
            .IsEqualTo("服务主机: Diagnostic Policy Service");
        await Assert.That(ProcessFriendlyName.Resolve("svchost.exe", "Windows 服务主进程", null, null, "Event Log", 3, chinese: true))
            .IsEqualTo("服务主机: Event Log 等 3 个服务");
        await Assert.That(ProcessFriendlyName.Resolve("svchost.exe", "Windows Service Host", null, null, "Event Log", 1, chinese: false))
            .IsEqualTo("Service Host: Event Log");
        await Assert.That(ProcessFriendlyName.Resolve("svchost.exe", "Windows 服务主进程", null, null, null, 0, chinese: true))
            .IsEqualTo("Windows 服务主进程");
    }

    [Test]
    public async Task Chromium_and_electron_child_roles_are_localized()
    {
        const string Renderer = @"msedge.exe --type=renderer --renderer-client-id=5 --field-trial-handle=123";
        const string Gpu = @"msedge.exe --type=gpu-process --gpu-preferences=abc --field-trial-handle=123";
        const string Network = @"msedge.exe --type=utility --utility-sub-type=network.mojom.NetworkService --service-sandbox-type=network";
        const string Storage = @"msedge.exe --type=utility --utility-sub-type=storage.mojom.StorageService";
        const string Extension = @"msedge.exe --type=renderer --extension-process --renderer-client-id=9";
        const string Worker = @"msedge.exe --type=renderer --service-worker --field-trial-handle=1";
        const string Crashpad = @"msedge.exe --type=crashpad-handler --user-data-dir=C:\Temp";

        await Assert.That(ProcessFriendlyName.Resolve("msedge.exe", "Microsoft Edge", null, Renderer, chinese: true)).IsEqualTo("页面渲染器");
        await Assert.That(ProcessFriendlyName.Resolve("msedge.exe", "Microsoft Edge", null, Gpu, chinese: true)).IsEqualTo("GPU 进程");
        await Assert.That(ProcessFriendlyName.Resolve("msedge.exe", "Microsoft Edge", null, Network, chinese: true)).IsEqualTo("网络服务");
        await Assert.That(ProcessFriendlyName.Resolve("msedge.exe", "Microsoft Edge", null, Storage, chinese: true)).IsEqualTo("存储服务");
        await Assert.That(ProcessFriendlyName.Resolve("msedge.exe", "Microsoft Edge", null, Extension, chinese: true)).IsEqualTo("扩展进程");
        await Assert.That(ProcessFriendlyName.Resolve("msedge.exe", "Microsoft Edge", null, Worker, chinese: true)).IsEqualTo("服务工作进程");
        await Assert.That(ProcessFriendlyName.Resolve("msedge.exe", "Microsoft Edge", null, Crashpad, chinese: true)).IsEqualTo("崩溃处理程序");
        await Assert.That(ProcessFriendlyName.Resolve("msedge.exe", "Microsoft Edge", null, Gpu, chinese: false)).IsEqualTo("GPU process");
        await Assert.That(ProcessFriendlyName.Resolve("msedge.exe", "Microsoft Edge", null, Network, chinese: false)).IsEqualTo("Network service");

        // Browser main process keeps its localized application name instead of a child role.
        await Assert.That(ProcessFriendlyName.Resolve("msedge.exe", "Microsoft Edge", null, "msedge.exe --type=browser", chinese: true))
            .IsEqualTo("Microsoft Edge");
        // Unrelated processes using --type= are not reclassified as browser children.
        await Assert.That(ProcessFriendlyName.Resolve("tool.exe", "My Tool", null, "tool.exe --type=renderer", chinese: true))
            .IsEqualTo("My Tool");
    }

    [Test]
    public async Task Switch_parser_handles_quoted_and_bare_tokens()
    {
        await Assert.That(ProcessFriendlyName.TryGetSwitchValue(
            "\"C:\\Program Files\\Edge\\msedge.exe\" --type=utility --utility-sub-type=network.mojom.NetworkService --x=1",
            "--utility-sub-type=",
            out string? subtype)).IsTrue();
        await Assert.That(subtype).IsEqualTo("network.mojom.NetworkService");
        await Assert.That(ProcessFriendlyName.TryGetSwitchValue("\"C:\\app.exe\" --type=renderer", "--type=", out string? type)).IsTrue();
        await Assert.That(type).IsEqualTo("renderer");
        await Assert.That(ProcessFriendlyName.TryGetSwitchValue("app.exe --type", "--type=", out _)).IsFalse();
    }
}
