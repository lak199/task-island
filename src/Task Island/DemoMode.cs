using System;

namespace TaskIsland;

/// <summary>
/// 演示模式配置（V34 新增）
/// · 现场演示时降低唤醒门槛，避免评委陌生口音/环境噪音导致识别失败
/// · 通过启动参数 --demo 启用
/// </summary>
public static class DemoMode
{
    /// <summary>是否启用演示模式（启动时检测 --demo 参数设置）</summary>
    public static bool IsEnabled { get; set; } = false;

    /// <summary>演示模式：唤醒置信度门槛（正常 0.28，演示 0.15）</summary>
    public static double ConfidenceThreshold => IsEnabled ? 0.15 : 0.28;

    /// <summary>演示模式：能量预检门槛（正常 0.010，演示 0.003）</summary>
    public static double EnergyGate => IsEnabled ? 0.003 : 0.010;

    /// <summary>演示模式：冷却时间（正常 3 秒，演示 1 秒）</summary>
    public static int CooldownMs => IsEnabled ? 1000 : 3000;

    /// <summary>打印当前演示模式状态</summary>
    public static void PrintStatus()
    {
        Console.WriteLine($"[DemoMode] 演示模式: {(IsEnabled ? "已启用" : "未启用")}");
        if (IsEnabled)
        {
            Console.WriteLine($"  - 置信度门槛: {ConfidenceThreshold} (正常 0.28)");
            Console.WriteLine($"  - 能量预检:   {EnergyGate} (正常 0.010)");
            Console.WriteLine($"  - 冷却时间:   {CooldownMs}ms (正常 3000ms)");
        }
    }
}
