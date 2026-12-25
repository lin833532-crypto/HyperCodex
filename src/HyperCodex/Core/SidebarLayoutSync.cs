using System;
using System.IO;

namespace HyperCodex.Core;

// v0.5.5：Codex 桌面版 26.1218+ 会把本机 sidebar-custom-sections-v3 以及 app-server
// thread_sections 自动导入账号级云端分区（account-section-import / account-section-host-import，
// 受服务端 gate 控制），当前版本没有受支持的「只存本机、不上传账号」的自定义分区机制。
// 因为无法保证跨设备隔离，HyperCodex 默认停用侧边栏布局继承，不再读写 Codex 的侧边栏数据。
public static class SidebarLayoutSync
{
    public const string SectionKey = "sidebar-custom-sections-v3";
    public const bool InheritanceEnabled = false;
    public const string DisabledNote = "侧边栏布局继承已停用";
    public const string DisabledReason =
        "当前 Codex 会把本机侧边栏分区自动同步到账号云端，无法保证设备隔离；v0.5.5 已停用侧边栏布局继承。";

    public static bool HasCodexStateDatabase(string codexHome) =>
        !string.IsNullOrEmpty(codexHome) && File.Exists(Path.Combine(codexHome, ".codex-global-state.sqlite"));
}