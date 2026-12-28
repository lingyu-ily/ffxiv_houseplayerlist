using System;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace HousePlayerList.Services;

/// <summary>透過遊戲內建聊天系統音效播放提示音（SE 1–16）。</summary>
public sealed class SoundNotificationService
{
    public const int MinSoundId = 1;
    public const int MaxSoundId = 16;

    public static readonly string[] SoundEffectLabels =
    [
        "SE 1 (<se.1>)",
        "SE 2 (<se.2>)",
        "SE 3 (<se.3>)",
        "SE 4 (<se.4>)",
        "SE 5 (<se.5>)",
        "SE 6 (<se.6>)",
        "SE 7 (<se.7>)",
        "SE 8 (<se.8>)",
        "SE 9 (<se.9>)",
        "SE 10 (<se.10>)",
        "SE 11 (<se.11>)",
        "SE 12 (<se.12>)",
        "SE 13 (<se.13>)",
        "SE 14 (<se.14>)",
        "SE 15 (<se.15>)",
        "SE 16 (<se.16>)",
    ];

    private readonly IPluginLog log;

    public SoundNotificationService(IPluginLog log)
    {
        this.log = log;
    }

    public void PlayChatSound(int soundId)
    {
        var clamped = (uint)Math.Clamp(soundId, MinSoundId, MaxSoundId);
        try
        {
            UIGlobals.PlayChatSoundEffect(clamped);
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "播放進屋提示音失敗 (SE {SoundId})", clamped);
        }
    }
}
