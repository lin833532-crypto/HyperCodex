using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HyperCodex.Core;

// 与旧版 JavaScriptSerializer 助手同 API：Parse 返回 Dictionary<string,object> / object[] / 基元，
// 让 Manager 移植代码保持原样。底层换 System.Text.Json。
public static class Json
{
    public static object Parse(string s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        var node = JsonNode.Parse(s);
        return FromNode(node);
    }

    static object FromNode(JsonNode n)
    {
        if (n == null) return null;
        if (n is JsonObject obj)
        {
            var d = new Dictionary<string, object>();
            foreach (var kv in obj) d[kv.Key] = FromNode(kv.Value);
            return d;
        }
        if (n is JsonArray arr)
        {
            var list = new object[arr.Count];
            for (int i = 0; i < arr.Count; i++) list[i] = FromNode(arr[i]);
            return list;
        }
        var v = n.AsValue();
        if (v.TryGetValue(out string s)) return s;
        if (v.TryGetValue(out bool b)) return b;
        if (v.TryGetValue(out long l)) return l;
        if (v.TryGetValue(out double dbl)) return dbl;
        if (v.TryGetValue(out decimal dec)) return dec;
        return v.ToString();
    }

    public static string Write(object o)
    {
        return JsonSerializer.Serialize(o, new JsonSerializerOptions { WriteIndented = false });
    }

    public static Dictionary<string, object> Map(object o) => o as Dictionary<string, object>;

    public static string Str(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.TryGetValue(key, out var v) || v == null) return null;
        return Convert.ToString(v);
    }

    public static long Long(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.TryGetValue(key, out var v) || v == null) return 0;
        try { return Convert.ToInt64(v); } catch { return 0; }
    }

    public static decimal Dec(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.TryGetValue(key, out var v) || v == null) return 0;
        try { return Convert.ToDecimal(v); } catch { return 0; }
    }

    public static bool Bool(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.TryGetValue(key, out var v) || v == null) return false;
        try { return Convert.ToBoolean(v); } catch { return false; }
    }
}