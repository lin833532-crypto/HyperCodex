using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HyperCodex.Core;

/// <summary>
/// Opt-in list for the device-local sidebar. The file is intentionally outside the
/// source tree's tracked configuration. Missing or invalid configuration disables
/// the feature and never falls back to all accounts.
/// </summary>
public sealed class SessionWhitelist
{
    public const string FileName = "session-whitelist.json";

    public sealed class Entry
    {
        public string AccountId { get; set; }
        public string Name { get; set; }
        public bool Capture { get; set; } = true;
    }

    public int Version { get; }
    public IReadOnlyList<Entry> Accounts { get; }
    public string Path { get; }
    public string Error { get; }
    public bool Enabled => Error == null && Accounts.Count > 0;

    SessionWhitelist(string path, int version, List<Entry> accounts, string error)
    {
        Path = path;
        Version = version;
        Accounts = accounts.AsReadOnly();
        Error = error;
    }

    public static SessionWhitelist Load(string root)
    {
        var path = System.IO.Path.Combine(root ?? "", FileName);
        if (!File.Exists(path)) return new(path, 0, new(), null);
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var rootElement = document.RootElement;
            var version = rootElement.TryGetProperty("version", out var v) ? v.GetInt32() : 1;
            if (version != 1) return new(path, version, new(), "不支持此白名单版本");
            if (!rootElement.TryGetProperty("accounts", out var array) || array.ValueKind != JsonValueKind.Array)
                return new(path, version, new(), "accounts 必须是数组");

            var accounts = new List<Entry>();
            foreach (var item in array.EnumerateArray())
            {
                string id = null, name = null;
                var capture = true;
                if (item.ValueKind == JsonValueKind.String) id = item.GetString();
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    if (item.TryGetProperty("accountId", out var idValue)) id = idValue.GetString();
                    if (item.TryGetProperty("name", out var nameValue)) name = nameValue.GetString();
                    if (item.TryGetProperty("capture", out var captureValue))
                        capture = captureValue.GetBoolean();
                }
                if (string.IsNullOrWhiteSpace(id))
                    return new(path, version, new(), "白名单包含没有 accountId 的项目");
                id = id.Trim();
                if (accounts.Any(x => string.Equals(x.AccountId, id, StringComparison.Ordinal)))
                    return new(path, version, new(), "白名单包含重复 accountId");
                accounts.Add(new Entry { AccountId = id.Trim(), Name = name?.Trim(), Capture = capture });
            }
            return new(path, version, accounts.Where(x => x.Capture).ToList(), null);
        }
        catch (Exception ex)
        {
            return new(path, 0, new(), "无法读取白名单：" + ex.Message);
        }
    }

    public bool Contains(string accountId) => Enabled && !string.IsNullOrEmpty(accountId) &&
        Accounts.Any(x => string.Equals(x.AccountId, accountId, StringComparison.Ordinal));
}
