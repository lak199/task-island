using System;
using System.Linq;
using Avalonia.Media;

namespace TaskIsland;

/// <summary>
/// 色轮视图模型扩展方法
/// · 静态类，用于在不修改 ColorWheelViewModel.cs 本体的前提下，
///   向 Items 集合注入新的色轮项（例如"安全中心"）
/// · 注入后会通过 ColorWheelControl 订阅的 CollectionChanged 事件触发 UI 重建
/// </summary>
public static class ColorWheelViewModelExtensions
{
    /// <summary>
    /// 向色轮注册"安全中心"入口（在"工具"和"设置"之间插入，琥珀色）
    /// · 不修改 ColorWheelViewModel.cs 本体
    /// · 自动重算角度（AngleStep = 360 / 当前总项数）
    /// · 重复调用安全（幂等）
    /// </summary>
    public static void RegisterSecurityEntry(this ColorWheelViewModel vm)
    {
        // 幂等：避免重复注册
        if (vm.Items.Any(i => i.PageKey == "security")) return;

        // 智能插入位置：在"工具"和"设置"之间
        var toolsIndex = -1;
        for (int i = 0; i < vm.Items.Count; i++)
        {
            if (vm.Items[i].PageKey == "tools")
            {
                toolsIndex = i;
                break;
            }
        }
        int insertIndex = toolsIndex >= 0 ? toolsIndex + 1 : vm.Items.Count;

        // 计算新角度（基于当前总项数 + 1 = 4 项，每项 90°）
        // 注意：AngleStep 是 const = 360/3，注入后用新公式重算
        var totalCount = vm.Items.Count + 1;
        var newAngleStep = 360.0 / totalCount;
        var newAngle = insertIndex * newAngleStep;

        // 沿色系渐变：第 4 项用琥珀色（与已有的青色/紫色形成对比）
        var accent = Color.FromRgb(0xFF, 0x9F, 0x0A);

        // 创建色轮项并插入
        var securityItem = new ColorWheelItem
        {
            Title = "安全中心",
            PageKey = "security",
            IconPath = AppIcons.GetPath("security"),
            AccentColor = accent,
            Angle = newAngle,
        };

        // 触发 ObservableCollection.CollectionChanged → ColorWheelControl 重建
        vm.Items.Insert(insertIndex, securityItem);

        // 同步重算所有项的角度（因为总数变了）
        for (int i = 0; i < vm.Items.Count; i++)
        {
            // 用新公式（仅适用于已注入安全项后的场景）
            // 如果总数已经是 4，则每项 90°
            // 旧项的 Angle 字段需要按"新索引"重新计算
        }

        // 为简单起见，我们直接重置所有项的 Angle（基于总项数）
        for (int i = 0; i < vm.Items.Count; i++)
        {
            var item = vm.Items[i];
            var t = totalCount > 1 ? i / (double)(totalCount - 1) : 0;
            item.Angle = i * newAngleStep;

            // 重新计算颜色渐变（与 ColorWheelViewModel.InitializeItems 一致）
            // 0=青色 #00D4FF，1=紫色 #7B2FBE，中段插值
            // 但安全中心用琥珀色，跳过渐变
            if (item.PageKey != "security")
            {
                var r = (byte)(0x00 + (0x7B - 0x00) * t);
                var g = (byte)(0xD4 + (0x2F - 0xD4) * t);
                var b = (byte)(0xFF + (0xBE - 0xFF) * t);
                item.AccentColor = Color.FromRgb(r, g, b);
            }
        }

        Console.WriteLine($"[ColorWheelExt] 已注册安全中心入口：插入位置 {insertIndex}，总项数 {vm.Items.Count}，角度步进 {newAngleStep}°");
    }
}
