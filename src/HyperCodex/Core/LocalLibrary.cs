using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace HyperCodex.Core;

// The library has no account, credentials or network dependency. Only IDs and labels are persisted.
public sealed record LocalGroup(string Name, List<string> Keys);
public sealed record LocalLayout(string Device, List<LocalGroup> Groups, Dictionary<string,string> Assignments,
    Dictionary<string,string> Projects);
public sealed record LocalChat(string Id, string Title)
{
    public string Link => "codex://threads/" + Guid.ParseExact(Id,"D").ToString("D");
}

public sealed class LocalLibrary
{
    readonly string home;
    readonly string device;
    public readonly string Location;
    public const string Recent = "最近";

    public static LocalLibrary ForDesktop(string home)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
        var machine = key?.GetValue("MachineGuid") as string;
        if (string.IsNullOrWhiteSpace(machine)) throw new InvalidOperationException("无法确认本机标识");
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(folder) || folder.StartsWith(@"\\") ||
            new DriveInfo(Path.GetPathRoot(folder)).DriveType != DriveType.Fixed)
            throw new InvalidOperationException("本机存储不可用");
        return new LocalLibrary(home, Path.Combine(folder,"HyperCodex"), machine);
    }

    internal LocalLibrary(string home, string root, string machine)
    {
        this.home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(home));
        var identity = machine + "|" + this.home.ToUpperInvariant();
        device = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        Location = Path.Combine(root, device, "groups.json");
    }

    public LocalLayout Load()
    {
        if (!File.Exists(Location)) return new(device, new(){new(Recent,new())}, new(), new());
        var data = JsonSerializer.Deserialize<LocalLayout>(File.ReadAllBytes(Location));
        Validate(data);
        return data;
    }

    void Validate(LocalLayout data)
    {
        if (data?.Device != device || data.Groups == null || data.Assignments == null || data.Projects == null ||
            data.Groups.Any(g => g == null || string.IsNullOrWhiteSpace(g.Name) || g.Keys == null) ||
            data.Groups.Select(g => g.Name).Distinct().Count() != data.Groups.Count ||
            data.Groups.Count(g => g.Name == Recent && g.Keys.Count == 0) != 1)
            throw new InvalidDataException("分组与本机不匹配或格式不完整");
        var seen = new HashSet<string>();
        foreach (var id in data.Groups.SelectMany(g => g.Keys))
            if (!Guid.TryParseExact(id,"D",out _) || !seen.Add(id))
                throw new InvalidDataException("无效或重复的会话或项目");
    }

    public void Save(LocalLayout data)
    {
        Validate(data);
        Directory.CreateDirectory(Path.GetDirectoryName(Location));
        string temp = Location + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(data));
            File.Move(temp, Location, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void Move(LocalLayout data, string id, string destination)
    {
        if (!Guid.TryParseExact(id,"D",out _) || data.Projects.ContainsKey(id)) throw new ArgumentException();
        var group = data.Groups.Single(g => g.Name == destination);
        foreach (var g in data.Groups) g.Keys.Remove(id);
        data.Assignments.Remove(id);
        if (destination != Recent) group.Keys.Insert(0,id);
    }

    public List<LocalChat> ReadChats()
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = Path.Combine(home, "state_5.sqlite"), Mode = SqliteOpenMode.ReadOnly,
            Pooling = false, DefaultTimeout = 2
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, title FROM threads WHERE archived=0 AND source NOT LIKE '{%'
            AND agent_role IS NULL AND rollout_path<>'' ORDER BY updated_at DESC, id
            """;
        using var rows = command.ExecuteReader();
        var result = new List<LocalChat>();
        while (rows.Read())
        {
            var id = rows.GetString(0);
            if (!Guid.TryParseExact(id,"D",out _)) continue;
            var name = rows.GetString(1).Replace('\n',' ').Replace('\r',' ').Trim();
            result.Add(new(id, name.Length == 0 ? "未命名会话 · " + id[..8] : name));
        }
        return result;
    }

    public static IEnumerable<(string Group,string Project,LocalChat Chat)> Rows(LocalLayout data,List<LocalChat> chats)
    {
        var byId = chats.ToDictionary(c => c.Id);
        var keys = data.Groups.SelectMany(g => g.Keys).ToHashSet();
        var direct = keys.Where(byId.ContainsKey).ToHashSet();
        foreach (var g in data.Groups)
        {
            if (g.Name == Recent)
            {
                foreach (var c in chats.Where(c => !direct.Contains(c.Id) &&
                    !(data.Assignments.TryGetValue(c.Id,out var p) && keys.Contains(p) && data.Projects.ContainsKey(p))))
                    yield return (g.Name, null, c);
                continue;
            }
            foreach (var k in g.Keys)
                if (data.Projects.TryGetValue(k,out var project))
                {
                    foreach (var c in chats.Where(c => !direct.Contains(c.Id) && data.Assignments.GetValueOrDefault(c.Id)==k))
                        yield return (g.Name,project,c);
                }
                else if (byId.TryGetValue(k,out var c)) yield return (g.Name,null,c);
        }
    }
}
