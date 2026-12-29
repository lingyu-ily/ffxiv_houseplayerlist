using System;
using System.Collections.Generic;
using HousePlayerList.Core;
using HousePlayerList.Models;

namespace HousePlayerList.Services;

/// <summary>管理自訂預先封鎖名單 CRUD、純文字匯入／匯出，並整合遊戲內建黑名單比對。</summary>
public sealed class PreBlockListService
{
    private readonly Configuration config;
    private readonly GameBlacklistService gameBlacklist;

    public PreBlockListService(Configuration config, GameBlacklistService gameBlacklist)
    {
        this.config = config;
        this.gameBlacklist = gameBlacklist;
        this.config.PreBlockEntries ??= [];
    }

    public IReadOnlyList<PreBlockEntry> Entries => this.config.PreBlockEntries;

    public int EnabledCount
    {
        get
        {
            var count = 0;
            foreach (var e in this.config.PreBlockEntries)
            {
                if (e != null && e.Enabled && !string.IsNullOrWhiteSpace(e.Name))
                    count++;
            }

            return count;
        }
    }

    /// <summary>評估指定玩家是否命中自訂預先封鎖名單或遊戲內建黑名單。</summary>
    public BlockMatchInfo EvaluatePlayer(string playerName, string homeWorld, ulong accountId, ulong contentId)
    {
        var gameSource = this.config.MergeGameBlacklist
            ? this.gameBlacklist.CheckPlayer(accountId, contentId)
            : BlockMatchSource.None;

        return PreBlockMatcher.Match(playerName, homeWorld, this.config.PreBlockEntries, gameSource);
    }

    /// <summary>新增或更新一筆預先封鎖名單（若已存在相同名稱與伺服器則更新備註並啟用）。</summary>
    public (bool Added, bool Updated, PreBlockEntry? Entry) AddOrUpdate(string rawName, string? rawWorld, string? note)
    {
        var parsed = string.IsNullOrWhiteSpace(rawWorld)
            ? PreBlockMatcher.ParseTarget(rawName)
            : new ParsedBlockTarget(
                PreBlockMatcher.ParseTarget(rawName).Name,
                PreBlockMatcher.ParseTarget(rawWorld).Name);

        if (!parsed.IsValid)
            return (false, false, null);

        var cleanedNote = (note ?? string.Empty).Trim();
        var existing = this.config.PreBlockEntries.Find(e =>
            e != null && PreBlockMatcher.AreSameKey(e.Name, e.HomeWorld, parsed.Name, parsed.HomeWorld));

        if (existing != null)
        {
            var changed = false;
            if (!existing.Enabled)
            {
                existing.Enabled = true;
                changed = true;
            }

            if (!string.IsNullOrEmpty(cleanedNote) && !string.Equals(existing.Note, cleanedNote, StringComparison.Ordinal))
            {
                existing.Note = cleanedNote;
                changed = true;
            }

            if (changed)
                this.config.Save();

            return (false, changed, existing);
        }

        var entry = new PreBlockEntry
        {
            Name = parsed.Name,
            HomeWorld = parsed.HomeWorld,
            Note = cleanedNote,
            Enabled = true,
            AddedAtUtc = DateTimeOffset.UtcNow,
        };

        this.config.PreBlockEntries.Add(entry);
        this.config.Save();
        return (true, false, entry);
    }

    public bool RemoveAt(int index)
    {
        if (index < 0 || index >= this.config.PreBlockEntries.Count)
            return false;

        this.config.PreBlockEntries.RemoveAt(index);
        this.config.Save();
        return true;
    }

    public bool RemoveEntry(PreBlockEntry entry)
    {
        if (!this.config.PreBlockEntries.Remove(entry))
            return false;

        this.config.Save();
        return true;
    }

    /// <summary>依「名稱[@伺服器]」或 1-based 序號移除項目。</summary>
    public bool RemoveByQuery(string query, out string removedDisplayTarget)
    {
        removedDisplayTarget = string.Empty;
        if (string.IsNullOrWhiteSpace(query))
            return false;

        var trimmed = query.Trim();
        if (int.TryParse(trimmed, out var oneBasedIndex)
            && oneBasedIndex >= 1
            && oneBasedIndex <= this.config.PreBlockEntries.Count)
        {
            removedDisplayTarget = this.config.PreBlockEntries[oneBasedIndex - 1].DisplayTarget;
            this.config.PreBlockEntries.RemoveAt(oneBasedIndex - 1);
            this.config.Save();
            return true;
        }

        var parsed = PreBlockMatcher.ParseTarget(trimmed);
        if (!parsed.IsValid)
            return false;

        // 優先找精準相同鍵值，若未指定伺服器且沒找到完全不限伺服器者，退而刪除第一個同名項目
        var idx = this.config.PreBlockEntries.FindIndex(e =>
            e != null && PreBlockMatcher.AreSameKey(e.Name, e.HomeWorld, parsed.Name, parsed.HomeWorld));

        if (idx < 0 && string.IsNullOrEmpty(parsed.HomeWorld))
        {
            idx = this.config.PreBlockEntries.FindIndex(e =>
                e != null && string.Equals(e.Name, parsed.Name, StringComparison.OrdinalIgnoreCase));
        }

        if (idx < 0)
            return false;

        removedDisplayTarget = this.config.PreBlockEntries[idx].DisplayTarget;
        this.config.PreBlockEntries.RemoveAt(idx);
        this.config.Save();
        return true;
    }

    public int ClearAll()
    {
        var count = this.config.PreBlockEntries.Count;
        if (count == 0)
            return 0;

        this.config.PreBlockEntries.Clear();
        this.config.Save();
        return count;
    }

    public void UpdateEntry(PreBlockEntry entry, string newNote, bool enabled)
    {
        entry.Note = (newNote ?? string.Empty).Trim();
        entry.Enabled = enabled;
        this.config.Save();
    }

    public string ExportPlainText() => PreBlockTextCodec.Export(this.config.PreBlockEntries);

    public PreBlockImportSummary ImportPlainText(string text, bool replaceAll)
    {
        var parsed = PreBlockTextCodec.ParseImport(text);
        var summary = PreBlockTextCodec.MergeInto(this.config.PreBlockEntries, parsed, replaceAll);
        if (replaceAll || summary.AddedCount > 0 || summary.UpdatedCount > 0)
        {
            this.config.Save();
        }

        return summary;
    }

    public GameBlacklistSnapshot GetGameBlacklistSnapshot() => this.gameBlacklist.GetSnapshot();
}
