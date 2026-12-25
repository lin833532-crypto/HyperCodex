using System;
using System.IO;
using System.Linq;
using HyperCodex.Core;
using Xunit;

namespace HyperCodex.Core.Tests;

public sealed class SessionWhitelistTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("hc-whitelist-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch { }
    }

    [Fact]
    public void MissingFileDisablesFeatureWithoutFallback()
    {
        var list = SessionWhitelist.Load(root);
        Assert.False(list.Enabled);
        Assert.Empty(list.Accounts);
        Assert.Null(list.Error);
        Assert.False(list.Contains("any-account"));
    }

    [Fact]
    public void OnlyCapturedAccountsAreEnabled()
    {
        File.WriteAllText(Path.Combine(root, SessionWhitelist.FileName), """
        {"version":1,"accounts":[
          {"accountId":"fire","name":"fire","capture":true},
          {"accountId":"jack","name":"jack","capture":false}
        ]}
        """);
        var list = SessionWhitelist.Load(root);
        Assert.True(list.Enabled);
        Assert.True(list.Contains("fire"));
        Assert.False(list.Contains("jack"));
        Assert.Equal("fire", Assert.Single(list.Accounts).AccountId);
    }

    [Fact]
    public void InvalidFileDisablesFeatureAndNeverSelectsAllAccounts()
    {
        File.WriteAllText(Path.Combine(root, SessionWhitelist.FileName), "{\"accounts\":[{\"name\":\"missing id\"}]}");
        var list = SessionWhitelist.Load(root);
        Assert.False(list.Enabled);
        Assert.NotNull(list.Error);
        Assert.False(list.Contains("fire"));
    }

    [Fact]
    public void DuplicateAccountIdsDisableFeature()
    {
        File.WriteAllText(Path.Combine(root, SessionWhitelist.FileName), "{\"accounts\":[\"fire\",\"fire\"]}");
        var list = SessionWhitelist.Load(root);
        Assert.False(list.Enabled);
        Assert.Contains("重复", list.Error);
    }

    [Theory]
    [InlineData("""{"version":2,"accounts":["valid"]}""")]
    [InlineData("""{"version":1,"accounts":["valid"," valid "]}""")]
    [InlineData("""{"accounts":[{"accountId":"valid","capture":"false"}]}""")]
    public void InvalidValuesNeverEnableCapture(string json)
    {
        File.WriteAllText(Path.Combine(root,SessionWhitelist.FileName),json);
        Assert.False(SessionWhitelist.Load(root).Enabled);
    }

    [Theory]
    [InlineData("Debug/net10.0")]
    [InlineData("Release/net10.0")]
    [InlineData("Debug/net10.0/win-x64")]
    public void SourceBuildUsesProjectWhitelist(string relative)
    {
        var project = Directory.CreateDirectory(Path.Combine(root,"src","HyperCodex"));
        var output = Directory.CreateDirectory(Path.Combine(project.FullName,"bin",relative));
        Assert.Equal(output.FullName, Manager.ResolveDataRoot(output.FullName));
        File.WriteAllText(Path.Combine(project.FullName,"HyperCodex.csproj"),"<Project />");
        File.WriteAllText(Path.Combine(root,SessionWhitelist.FileName),"""{"version":1,"accounts":["mine"]}""");
        var data = Manager.ResolveDataRoot(output.FullName + Path.DirectorySeparatorChar);
        Assert.Equal(root, data);
        Assert.True(SessionWhitelist.Load(data).Contains("mine"));
        var standalone = Directory.CreateDirectory(Path.Combine(output.FullName,"win-x64","publish"));
        Assert.Equal(standalone.FullName, Manager.ResolveDataRoot(standalone.FullName));
    }
}
