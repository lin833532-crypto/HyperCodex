using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HyperCodex.Core.Tests;

public class LocalLibraryTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("hc-library").FullName;
    readonly string chat = Guid.NewGuid().ToString();
    readonly string project = Guid.NewGuid().ToString();
    public void Dispose() => Directory.Delete(root,true);

    [Fact]
    public void LocalChangesSurviveAccountChangeAndRejectCopiedLayout()
    {
        var a = new LocalLibrary(root,root,"one");
        var data = a.Load();
        data.Groups.Add(new("Archive",new()));
        LocalLibrary.Move(data, chat, "Archive");
        a.Save(data);
        File.WriteAllText(Path.Combine(root,"auth.json"),"unrelated");
        var b = new LocalLibrary(root,root,"one");
        Assert.Equal(chat, Assert.Single(b.Load().Groups.Last().Keys));
        var other = new LocalLibrary(root,root,"two");
        Assert.Single(other.Load().Groups);
        Directory.CreateDirectory(Path.GetDirectoryName(other.Location));
        File.Copy(a.Location,other.Location);
        Assert.Throws<InvalidDataException>(() => other.Load());
        Assert.Throws<InvalidDataException>(() => other.Save(data));
    }

    [Fact]
    public void MovingFromProjectToGroupAndRecentsDoesNotDuplicate()
    {
        var a = new LocalLibrary(root,root,"one");
        var data = a.Load();
        data.Groups.Insert(0,new("Work",new(){project}));
        data.Groups.Add(new("History",new()));
        data.Projects[project]="A";
        data.Assignments[chat]=project;
        var chats = new List<LocalChat>{new(chat,"test")};
        Assert.Equal("A",Assert.Single(LocalLibrary.Rows(data,chats)).Project);
        LocalLibrary.Move(data,chat,"History");
        Assert.Equal("History", Assert.Single(LocalLibrary.Rows(data,chats)).Group);
        LocalLibrary.Move(data,chat,LocalLibrary.Recent);
        Assert.Equal(LocalLibrary.Recent, Assert.Single(LocalLibrary.Rows(data,chats)).Group);
    }

    [Fact]
    public void ThreadIndexIsReadOnlyAndHidesArchivedAndAgentRows()
    {
        var path = Path.Combine(root,"state_5.sqlite");
        using(var conn = new SqliteConnection("Data Source="+path+";Pooling=False"))
        {
            conn.Open();
            using var command = conn.CreateCommand();
            command.CommandText = """
              CREATE TABLE threads(id,title,archived,source,agent_role,rollout_path,updated_at);
              INSERT INTO threads VALUES ($id,'visible',0,'vscode',null,'a',1),($id,'hidden',1,'vscode',null,'b',2),
                ($id,'hidden',0,'{"subagent":{}}',null,'c',3);
              """;
            command.Parameters.AddWithValue("$id",chat);
            command.ExecuteNonQuery();
        }
        var bytes=File.ReadAllBytes(path);
        var row=Assert.Single(new LocalLibrary(root,root,"one").ReadChats());
        Assert.Equal("visible",row.Title);
        Assert.Equal("codex://threads/"+chat,row.Link);
        Assert.Equal(bytes,File.ReadAllBytes(path));
        Assert.Throws<FormatException>(() => new LocalChat("bad","").Link);
    }
}
