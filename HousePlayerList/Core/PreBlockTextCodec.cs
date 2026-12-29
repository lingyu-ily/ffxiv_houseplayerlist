using System;
using System.Collections.Generic;
using System.Text;
using HousePlayerList.Models;

namespace HousePlayerList.Core;

/// <summary>純文字名單解析結果。</summary>
public readonly record struct PreBlockParseResult(
    IReadOnlyList<PreBlockEntry> Entries,
    IReadOnlyList<int> InvalidLineNumbers);

/// <summary>合併匯入結果統計。</summary>
public readonly record struct PreBlockImportSummary(
    int AddedCount,
    int UpdatedCount,
    int SkippedCount,
    int InvalidLineCount);

/// <summary>預先封鎖名單的純文字匯入／匯出編解碼器。</summary>
public static class PreBlockTextCodec
{
    public const string HeaderComment = "# HousePlayerList 預先封鎖名單（每行格式：角色名稱[@伺服器] [| 備註]）";

    public static string Export(IEnumerable<PreBlockEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine(HeaderComment);

        foreach (var entry in entries)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Name))
                continue;

            var target = entry.DisplayTarget;
            var note = (entry.Note ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();

            if (!entry.Enabled)
            {
                sb.Append("# [已停用] ");
            }

            sb.Append(target);
            if (!string.IsNullOrEmpty(note))
            {
                sb.Append(" | ");
                sb.Append(note);
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    public static PreBlockParseResult ParseImport(string? text, DateTimeOffset? nowUtc = null)
    {
        var parsed = new List<PreBlockEntry>();
        var invalidLines = new List<int>();
        if (string.IsNullOrWhiteSpace(text))
            return new PreBlockParseResult(parsed, invalidLines);

        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        var lines = text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);

        for (var i = 0; i < lines.Length; i++)
        {
            var rawLine = lines[i].Trim();
            if (string.IsNullOrEmpty(rawLine))
                continue;

            if (rawLine.StartsWith('#') || rawLine.StartsWith("//", StringComparison.Ordinal))
                continue;

            var (target, note) = PreBlockMatcher.ParseAddCommandArgs(rawLine);
            if (!target.IsValid)
            {
                invalidLines.Add(i + 1);
                continue;
            }

            parsed.Add(new PreBlockEntry
            {
                Name = target.Name,
                HomeWorld = target.HomeWorld,
                Note = note,
                Enabled = true,
                AddedAtUtc = timestamp,
            });
        }

        return new PreBlockParseResult(parsed, invalidLines);
    }

    public static PreBlockImportSummary MergeInto(
        List<PreBlockEntry> destination,
        PreBlockParseResult parseResult,
        bool replaceAll)
    {
        if (replaceAll)
        {
            destination.Clear();
        }

        var added = 0;
        var updated = 0;
        var skipped = 0;

        foreach (var incoming in parseResult.Entries)
        {
            var existingIdx = destination.FindIndex(e =>
                PreBlockMatcher.AreSameKey(e.Name, e.HomeWorld, incoming.Name, incoming.HomeWorld));

            if (existingIdx < 0)
            {
                destination.Add(new PreBlockEntry
                {
                    Name = incoming.Name,
                    HomeWorld = incoming.HomeWorld,
                    Note = incoming.Note,
                    Enabled = incoming.Enabled,
                    AddedAtUtc = incoming.AddedAtUtc,
                });
                added++;
                continue;
            }

            var existing = destination[existingIdx];
            var hasChanged = false;

            if (!string.IsNullOrWhiteSpace(incoming.Note) && !string.Equals(existing.Note, incoming.Note, StringComparison.Ordinal))
            {
                existing.Note = incoming.Note;
                hasChanged = true;
            }

            if (!existing.Enabled && incoming.Enabled)
            {
                existing.Enabled = true;
                hasChanged = true;
            }

            if (hasChanged)
                updated++;
            else
                skipped++;
        }

        return new PreBlockImportSummary(added, updated, skipped, parseResult.InvalidLineNumbers.Count);
    }
}
