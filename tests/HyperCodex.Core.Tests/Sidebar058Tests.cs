using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using Microsoft.Data.Sqlite;
using Xunit;
using HyperCodex.Core;

namespace HyperCodex.Core.Tests;

public partial class SidebarLayoutV055Tests
{
    void Enable(params string[] accounts) =>
        File.WriteAllText(Path.Combine(root, "session-whitelist.json"),
            System.Text.Json.JsonSerializer.Serialize(new { version=1, accounts }));

    string Sql(string sql, string value="")
    {
        using var db = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText=sql;
        cmd.Parameters.AddWithValue("$v",value);
        return cmd.ExecuteScalar()?.ToString();
    }

    void Profile(string account,string name,string scope=null)
    {
        var id="group-"+account;
        var doc=new JsonObject {
            ["other"]=new JsonObject { ["keep"]=true },
            [account]=new JsonObject {
                ["sections"]=new JsonArray(new JsonObject {
                    ["id"]=id,["name"]=name,["hostSectionIds"]=new JsonObject(),
                    ["itemKeys"]=new JsonArray("codex:thread:local:one")
                }),
                ["collapsedSectionIds"]=new JsonArray(id),
                ["sectionOrder"]=new JsonArray("pinned","custom:"+id,"chats")
            }
        };
        Sql($"insert or replace into settings values ('electron-owner-atoms:{scope??account}','sidebar-custom-sections-v3',$v)",doc.ToJsonString());
    }

    string Raw(string account)=>Sql($"select value from settings where scope='electron-owner-atoms:{account}' and key='sidebar-custom-sections-v3'");
    Manager Prepare()
    {
        var mgr=NewManager(new FakePlatform());
        mgr.SidebarStorageOverride=Path.Combine(root,"private");
        WriteTwoAccountIndex(mgr);
        Enable("acc-a","acc-b");
        File.Delete(dbPath);
        Sql("create table settings(scope text,key text,value text,primary key(scope,key))");
        Profile("acc-a","Home");
        Profile("acc-b","Home");
        Profile("guest","Foreign");
        return mgr;
    }

    [Fact]
    public void AllowedGuestAllowedDoesNotReadOrChangeGuest()
    {
        var m=Prepare();
        var guest=Raw("guest");
        m.WriteAuth(Path.Combine(m.AccDir,"acc-b.json"),FakeAuth("guest@example.com","guest"));
        var index=m.LoadIndex();
        index[1].AccountId="guest";
        m.SaveIndex(index);
        m.Switch("acc-b",null);
        var f=m.SidebarSync.CachePath;
        var initial=File.ReadAllText(f);
        Assert.Contains("Home",initial);
        Assert.False(m.CaptureCurrentWhitelisted());
        Assert.Equal(initial,File.ReadAllText(f));
        Sql("update settings set value=replace(value,'Home','Stale') where scope='electron-owner-atoms:acc-a'");
        m.Switch("acc-a",null);
        Assert.Contains("Home",Raw("acc-a"));
        Assert.Equal(guest,Raw("guest"));
        Assert.DoesNotContain("Foreign",File.ReadAllText(f));
    }

    [Fact]
    public void SwitchPreservesBucketIdentityOrderAndCollapse()
    {
        var m=Prepare();
        Profile("acc-a","Fresh");
        m.Switch("acc-b",null);
        var after=JsonNode.Parse(Raw("acc-b"));
        Assert.True((bool)after["other"]["keep"]);
        Assert.Equal("Fresh",(string)after["acc-b"]["sections"][0]["name"]);
        Assert.Equal("custom:"+(string)after["acc-b"]["sections"][0]["id"],(string)after["acc-b"]["sectionOrder"][1]);
        Assert.Equal((string)after["acc-b"]["sections"][0]["id"],(string)after["acc-b"]["collapsedSectionIds"][0]);
        Assert.True(File.Exists(m.SidebarSync.CachePath+".restore.json"));
    }

    [Fact]
    public void EmptyOrAmbiguousProfileNeverFallsBackToGuest()
    {
        var m=Prepare();
        Sql("update settings set value=$v where scope='electron-owner-atoms:acc-a'", """{"acc-a":{"sections":[],"sectionOrder":[],"collapsedSectionIds":[]}}""");
        Assert.False(m.CaptureCurrentWhitelisted());
        Assert.False(File.Exists(m.SidebarSync.CachePath));
        Profile("acc-a","Home"); Profile("acc-a","Foreign","duplicate");
        Assert.False(m.CaptureCurrentWhitelisted());
        Assert.False(File.Exists(m.SidebarSync.CachePath));
    }

    [Fact]
    public void UnrelatedReplacementCannotSupplantLayout()
    {
        var m=Prepare();
        Assert.True(m.CaptureCurrentWhitelisted());
        var prior=File.ReadAllText(m.SidebarSync.CachePath);
        Sql("update settings set value=replace(replace(replace(value,'Home','Foreign'),'group-acc-a','unrelated'),'local:one','local:foreign') where scope='electron-owner-atoms:acc-a'");
        Assert.False(m.CaptureCurrentWhitelisted());
        Assert.Equal(prior,File.ReadAllText(m.SidebarSync.CachePath));
        Enable("acc-b");
        Assert.Null(m.SidebarSync.LoadCache());
    }

    [Fact]
    public void WatcherPersistsMovesAndNewLocalChatsWithoutGuest()
    {
        var m=Prepare();
        var path=Path.Combine(codexHome,"state_5.sqlite");
        void Insert(string sql)
        {
            using var c=new SqliteConnection($"Data Source={path};Pooling=False");c.Open();
            using var q=c.CreateCommand();q.CommandText=sql;q.ExecuteNonQuery();
        }
        Insert("create table threads(id text,creator_account_id text,archived integer,agent_role text,source text,rollout_path text);insert into threads values ('excluded','guest',0,null,'cli','r')");
        using var watcher=new HyperCodex.Core.SidebarCaptureWatcher(m);
        watcher.Start();
        var f=m.SidebarSync.CachePath;
        Assert.True(SpinWait.SpinUntil(()=>File.Exists(f),5000));
        Insert("insert into threads values ('added','acc-a',0,null,'cli','r')");
        bool Contains(string text)
        {
            try
            {
                using var input = File.Open(f,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(input);
                return reader.ReadToEnd().Contains(text);
            }
            catch(IOException) { return false; } // Windows may lock the path during File.Replace
        }
        Assert.True(SpinWait.SpinUntil(()=>Contains("added"),5000));
        Assert.DoesNotContain("excluded",File.ReadAllText(f));
        Sql("update settings set value=replace(value,'local:one','local:added') where scope='electron-owner-atoms:acc-a'");
        Assert.True(SpinWait.SpinUntil(()=>Contains("local:added"),5000));
        Assert.True(File.Exists(f+".bak"));
        File.Delete(Path.Combine(root,"session-whitelist.json"));
        Assert.False(m.CaptureCurrentWhitelisted());
    }

    [Fact]
    public void AccountModeDoesNotReplaceSnapshotWithItsStaleLocalGroups()
    {
        var m=Prepare();
        var key = """account-section-preferences:{"accountId":"acc-b","userId":"user1"}""";
        Sql("insert into settings values('electron-owner-atoms:acc-b',$v,'{}')",key);
        m.Switch("acc-b",null);
        Assert.Contains("账号分区",m.LastSwitchNote);
        Profile("acc-b","Stale");
        Assert.True(m.CaptureCurrentWhitelisted());
        var cache=m.SidebarSync.LoadCache();
        Assert.Equal("acc-a",cache.SourceAccountId);
        Assert.DoesNotContain("Stale",cache.Layout.ToJsonString());
        m.Switch("acc-a",null);
        Assert.Contains("Home",Raw("acc-a"));
        Assert.Equal("{}",Sql("select value from settings where key=$v",key));
    }

    [Fact]
    public void DenyAccountMismatchAndForeignCache()
    {
        var m=Prepare();
        Assert.True(m.CaptureCurrentWhitelisted());
        var b=Raw("acc-b");
        m.SidebarSync.Apply("acc-b");
        Assert.Equal(b,Raw("acc-b"));
        var path=m.SidebarSync.CachePath;
        var snap=JsonNode.Parse(File.ReadAllText(path));
        snap["Device"]="other-device";
        File.WriteAllText(path,snap.ToJsonString());
        Assert.Null(m.SidebarSync.LoadCache());
        Assert.False(m.CaptureCurrentWhitelisted());
        m.Switch("acc-b",null);
        Assert.Equal(b,Raw("acc-b"));
    }
}
