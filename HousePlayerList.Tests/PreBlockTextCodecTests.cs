using System;
using System.Collections.Generic;
using HousePlayerList.Core;
using HousePlayerList.Models;
using Xunit;

namespace HousePlayerList.Tests;

public sealed class PreBlockTextCodecTests
{
    [Fact]
    public void ExportAndParseImport_RoundTripsEnabledEntriesAndSkipsComments()
    {
        var source = new List<PreBlockEntry>
        {
            new() { Name = "Bad One", HomeWorld = "Bahamut", Note = "騷擾訪客", Enabled = true },
            new() { Name = "Solo Name", HomeWorld = "", Note = "", Enabled = true },
            new() { Name = "Disabled Guy", HomeWorld = "Ifrit", Note = "暫時停用", Enabled = false },
        };

        var text = PreBlockTextCodec.Export(source);
        var parsed = PreBlockTextCodec.ParseImport(text, DateTimeOffset.UnixEpoch);

        Assert.Empty(parsed.InvalidLineNumbers);
        Assert.Equal(2, parsed.Entries.Count);
        Assert.Equal("Bad One", parsed.Entries[0].Name);
        Assert.Equal("Bahamut", parsed.Entries[0].HomeWorld);
        Assert.Equal("騷擾訪客", parsed.Entries[0].Note);
        Assert.Equal("Solo Name", parsed.Entries[1].Name);
        Assert.Equal(string.Empty, parsed.Entries[1].HomeWorld);
    }

    [Fact]
    public void MergeInto_DeduplicatesUpdatesNotesAndReportsInvalidLines()
    {
        var existing = new List<PreBlockEntry>
        {
            new() { Name = "Alice", HomeWorld = "Ifrit", Note = "舊備註", Enabled = true },
            new() { Name = "Bob", HomeWorld = "", Note = "維持原樣", Enabled = true },
        };

        const string importText = """
            # 測試名單
            // 雙斜線註解
            alice@ifrit | 新備註
            Bob
            Charlie@Bahamut | 新加入
            @OnlyWorld
            """;

        var parsed = PreBlockTextCodec.ParseImport(importText);
        Assert.Single(parsed.InvalidLineNumbers);

        var summary = PreBlockTextCodec.MergeInto(existing, parsed, replaceAll: false);
        Assert.Equal(1, summary.AddedCount);
        Assert.Equal(1, summary.UpdatedCount);
        Assert.Equal(1, summary.SkippedCount);
        Assert.Equal(1, summary.InvalidLineCount);

        Assert.Equal(3, existing.Count);
        Assert.Equal("新備註", existing[0].Note);
        Assert.Equal("維持原樣", existing[1].Note);
        Assert.Equal("Charlie", existing[2].Name);
    }

    [Fact]
    public void MergeInto_ReplaceAllClearsExistingEntries()
    {
        var existing = new List<PreBlockEntry>
        {
            new() { Name = "OldPlayer", HomeWorld = "Ifrit", Note = "舊資料", Enabled = true },
        };

        var parsed = PreBlockTextCodec.ParseImport("NewPlayer@Bahamut | 新名單");
        var summary = PreBlockTextCodec.MergeInto(existing, parsed, replaceAll: true);

        Assert.Equal(1, summary.AddedCount);
        Assert.Single(existing);
        Assert.Equal("NewPlayer", existing[0].Name);
    }
}
