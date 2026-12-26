using System;
using System.Collections.Generic;
using UnityEngine;

public enum UIPoolMode { Automatic, Pinned, NoCache }
public enum UIPoolState { Observing, Hot, Pinned }

/// <summary>按预制体设置。数量单位为整行或独立控件，时间单位为秒。</summary>
[Serializable]
public struct UITrimPolicy
{
    public UIPoolMode mode;
    public int observeLimit, maxIdle, sampleLimit;
    public float hotWindow, margin, defaultPeriod, minPeriod, maxPeriod, idleTTL;

    public static UITrimPolicy Default => new UITrimPolicy
    {
        observeLimit = 1, maxIdle = 12, sampleLimit = 8,
        hotWindow = 30, margin = 1.2f, defaultPeriod = 45,
        minPeriod = 10, maxPeriod = 120, idleTTL = 300
    };

    public void Validate(string key)
    {
        if (mode == UIPoolMode.NoCache) return;
        if (maxIdle < 1 || sampleLimit < 2 ||
            mode == UIPoolMode.Automatic && (observeLimit < 0 || observeLimit > maxIdle))
            throw new ArgumentException($"{key} 的观察上限须在 0 和空闲上限之间，空闲上限至少 1，样本至少 2。");
        if (!(hotWindow >= 0 && margin >= 1 && minPeriod > 0 && minPeriod <= defaultPeriod &&
              defaultPeriod <= maxPeriod && idleTTL > 0) ||
            float.IsInfinity(hotWindow + margin + maxPeriod + idleTTL))
            throw new ArgumentException($"{key} 的时间参数无效，请核对周期范围、余量和过期时间。");
    }

    // 环形队列保留最近 sampleLimit 段，只有新一轮首次借用时追加。
    internal double EstimatePeriod(Queue<double> gaps)
    {
        if (gaps.Count < 2) return defaultPeriod;
        double low = double.MaxValue, high = 0, previous = 0, last = 0;
        foreach (double gap in gaps)
        {
            low = Math.Min(low, gap);
            high = Math.Max(high, gap);
            previous = last;
            last = gap;
        }
        double predicted = (low + 2 * (previous + last) + high) / 6;
        return Math.Clamp(predicted * margin, minPeriod, maxPeriod);
    }

    internal static int TargetCount(int count) => Math.Max(1, count / 2);
}

[Serializable]
public sealed class UIPoolRule
{
    public string key;
    public UITrimPolicy policy = UITrimPolicy.Default;
}

/// <summary>各 UIFrame 共享配置，各自管理所处场景内的实例。只存键，不让历史记录常驻预制体。</summary>
public sealed class UIPoolSettings : ScriptableObject
{
#if UNITY_EDITOR
    public const string AssetPath = "Assets/UI/Prefab/BaseUI/UIPoolSettings.asset";
#endif
    public int maxPools = 12;
    public int historyLimit = 32;
    public UITrimPolicy defaults = UITrimPolicy.Default;
    public List<UIPoolRule> rules = new();

    public void Validate()
    {
        if (maxPools < 0 || historyLimit < 0) throw new ArgumentException("池名额和历史上限不能为负数。");
        if (defaults.mode == UIPoolMode.Pinned) throw new ArgumentException("预留名额须指定具体控件。");
        defaults.Validate("默认策略");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        int pinned = 0;
        foreach (var rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule.key) || rule.key != rule.key.Trim() || !keys.Add(rule.key))
                throw new ArgumentException($"控件键为空、首尾有空格或重复「{rule.key}」。");
            rule.policy.Validate(rule.key);
            if (rule.policy.mode == UIPoolMode.Pinned) pinned++;
        }
        if (pinned > maxPools) throw new ArgumentException($"已预留 {pinned} 个名额，超过总上限 {maxPools}。");
    }
}
