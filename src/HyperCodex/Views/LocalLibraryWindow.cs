using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HyperCodex.Core;

namespace HyperCodex.Views;

public sealed class LocalLibraryWindow : Window
{
    readonly LocalLibrary library;
    readonly StackPanel list = new() { Spacing = 5 };
    readonly TextBox search = new() { PlaceholderText = "搜索会话、项目或分组" };
    readonly TextBlock note = new() { TextWrapping = TextWrapping.Wrap };
    readonly HashSet<string> closed = new();
    LocalLayout data;
    List<LocalChat> chats;

    public LocalLibraryWindow(string home)
    {
        library = LocalLibrary.ForDesktop(home);
        Title = "本机会话 · HyperCodex";
        Width = 486; Height = 680; MinWidth = 350; MinHeight = 370;
        Background = Brush.Parse("#111318");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new DockPanel { Margin = new Thickness(16) };
        var bar = new DockPanel { Margin = new Thickness(0,0,0,12) };
        var refresh = new Button { Content="刷新", Width=65, Margin=new Thickness(8,0,0,0) };
        refresh.Click += (_,_) => Reload();
        DockPanel.SetDock(refresh,Dock.Right);
        bar.Children.Add(refresh); bar.Children.Add(search);
        DockPanel.SetDock(bar,Dock.Top); panel.Children.Add(bar);
        note.Margin = new Thickness(0,12,0,0); note.Foreground = Brush.Parse("#ACBACA");
        DockPanel.SetDock(note,Dock.Bottom); panel.Children.Add(note);
        panel.Children.Add(new ScrollViewer { Content = list });
        Content = panel;
        search.TextChanged += (_,_) => Render();
        Activated += (_,_) => Reload();
    }

    void Reload()
    {
        try { data = library.Load(); chats = library.ReadChats(); Render(); }
        catch (Exception ex) { chats = null; list.Children.Clear(); note.Text = "读取失败 · " + ex.Message; }
    }

    void Change(LocalChat chat,string destination,string project = null)
    {
        try
        {
            var next = library.Load();
            LocalLibrary.Move(next,chat.Id,project == null ? destination : LocalLibrary.Recent);
            if (project != null) next.Assignments[chat.Id] = project;
            library.Save(next);
            closed.Remove(destination); Reload();
            note.Text = "仅本机保存 · 已移至 " + (project == null ? destination : next.Projects[project]);
        }
        catch (Exception ex) { note.Text = "分组未保存 · " + ex.Message; }
    }

    void Render()
    {
        if (data == null || chats == null) return;
        var term = search.Text?.Trim() ?? "";
        var rows = LocalLibrary.Rows(data,chats).Where(r =>
            (r.Group+" "+r.Project+" "+r.Chat.Title).Contains(term,StringComparison.OrdinalIgnoreCase)).ToLookup(r=>r.Group);
        list.Children.Clear();
        foreach (var g in data.Groups)
        {
            int count = rows[g.Name].Count();
            if (term.Length>0 && count==0) continue;
            bool hide = closed.Contains(g.Name) && term.Length==0;
            var header = new Button {
                Content = (hide ? "▸  " : "▾  ") + g.Name + "    " + count, Height=36,
                Foreground=Brush.Parse("#75D7AA"), HorizontalAlignment=HorizontalAlignment.Stretch,
                HorizontalContentAlignment=HorizontalAlignment.Left, Padding=new Thickness(10,0)
            };
            header.Click += (_,_) => { if (!closed.Add(g.Name)) closed.Remove(g.Name); Render(); };
            list.Children.Add(header);
            if (hide) continue;
            string prev = null;
            foreach (var row in rows[g.Name])
            {
                var chat = row.Chat;
                if (row.Project != null && row.Project != prev)
                    list.Children.Add(new TextBlock { Text="  ▸  "+row.Project, Foreground=Brush.Parse("#ACC2DE"), Margin=new Thickness(10,7,0,3) });
                prev = row.Project;
                var open = new Button {
                    Content = new TextBlock { Text=chat.Title, TextTrimming=TextTrimming.CharacterEllipsis },
                    Height=32, HorizontalAlignment=HorizontalAlignment.Stretch, HorizontalContentAlignment=HorizontalAlignment.Left,
                    Margin=new Thickness(row.Project==null ? 8 : 23,0,0,0), Padding=new Thickness(9,0),
                    Background = Brushes.Transparent, BorderThickness=new Thickness(0)
                };
                ToolTip.SetTip(open, chat.Title);
                open.Click += (_,_) => {
                    try { Process.Start(new ProcessStartInfo(chat.Link) { UseShellExecute=true }); }
                    catch (Exception ex) { note.Text = "打开失败 · " + ex.Message; }
                };
                var targets = new List<MenuItem>();
                foreach (var group in data.Groups)
                {
                    var entry = new MenuItem { Header = "移至 " + group.Name };
                    entry.Click += (_,_) => Change(chat,group.Name);
                    targets.Add(entry);
                    foreach (var id in group.Keys.Where(data.Projects.ContainsKey))
                    {
                        var child = new MenuItem { Header="    ↳  "+data.Projects[id] };
                        child.Click += (_,_) => Change(chat,group.Name,id);
                        targets.Add(child);
                    }
                }
                open.ContextMenu = new ContextMenu { ItemsSource=targets };
                list.Children.Add(open);
            }
        }
        note.Text = $"本机共 {chats.Count} 条 · 点击打开，右键移动分组\n分组仅在 HyperCodex 保存，所有本机账号共用。";
    }
}
